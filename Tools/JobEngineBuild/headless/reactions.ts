import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { Potency } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { controller } from "./controller";
import { Event, OverTimeBuff } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { skillNode } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Record";
import { tagGroundHealing } from "./ground-effects";
import { captureGrants } from "./native-grants";
import { captureReceivedHealing } from "./received-healing";

const foresight = "TENGENTSUS_FORESIGHT";

export function samuraiRecoveryGroups(session:any, game:any) {
    return session.ownedSamurai90 && game.job === "SAM"
        ? [{isHealing:true, groupedEffects:[{effectName:foresight, appliedBy:["TENGENTSU"]}]}] : [];
}

export function initializeSamuraiRecovery(session:any) {
    if (session.ownedSamurai90) session.game.resources.set(new OverTimeBuff(foresight, 1, 0));
}

// The pinned SAM reaction already grants the nine-second status and Kenki.
// Bind its missing regeneration to that same status and the normal party HoT ticks.
function foresightHealing(session:any, node:any) {
    const game = session.game;
    const buff = game.resources.get(foresight);
    if (!buff.available(1)) return;
    const action:any = getAllSkills("SAM").get("TENGENTSU");
    node.setHealTargetCount(1);
    game.addHoTPotencies({node, skillName:"TENGENTSU", effectName:foresight, speedStat:"sks",
        tickPotency:200, modifiers:action.jobHealingPotencyModifiers(game)}, 9);
    for (const potency of node.getHotPotencies(foresight)) {
        potency.nativeOrigin = node.nativeSequence;
        potency.nativeReceivedOwnerOnly = true;
        captureReceivedHealing(session, potency);
    }
    buff.node = node;
    buff.tickCount = 0;
}

export function confirmedDamage(session:any,request:any) {
    const game=session.game;
    if(typeof request.sequence!=="string" || !request.sequence || request.sequence.length>128 ||
        !Number.isInteger(request.healthDamage) || request.healthDamage<0 || request.healthDamage>4294967295 ||
        !Number.isFinite(request.time) || typeof request.protected!=="boolean")throw new Error("A current confirmed damage event is required");
    const fingerprint=JSON.stringify([request.time,request.healthDamage,request.protected,request.groundInstance??null,request.healTargetCount??null,request.incomingAction??null,request.eyeSnapshot??null]);
    const retained=session.reactions.get(request.sequence);
    if(retained){
        if(retained.fingerprint!==fingerprint)throw new Error("Damage sequence has a different frozen payload");
        return {...retained.result,duplicate:true};
    }
    if(request.time<game.getDisplayTime()||request.time>game.getDisplayTime()+30)throw new Error("Confirmed damage time is outside this model scheduler window");
    if(session.ownedGround&&(!Number.isInteger(request.healTargetCount)||request.healTargetCount<0||request.healTargetCount>8))throw Error("Invalid confirmed ground healing recipients");
    if(session.reactions.size>=16384)throw new Error("Reaction sequence capacity reached");
    const result:any={triggered:false,healthDamage:request.healthDamage};
    session.reactions.set(request.sequence,{fingerprint,result});
    const apply=()=>{
    delete result.queued;
    if(game.job==="SAM" && !request.protected && request.healthDamage>0){
        const eye=session.nativeGrants?.get("TENGENTSU:self");
        const delayed=eye && Number.isFinite(request.eyeSnapshot) && request.eyeSnapshot>=eye.eyeStart &&
            request.eyeSnapshot<eye.eyeEnd && game.getDisplayTime()>=eye.eyeEnd && !eye.eyeConsumed;
        const popKey=game.hasResourceAvailable("TENGENTSU")||delayed?"TENGENTSU_POP":game.hasResourceAvailable("THIRD_EYE")?"THIRD_EYE_POP":null;
        if(!popKey)return result;
        const sourceKey=popKey==="TENGENTSU_POP"?"TENGENTSU":"THIRD_EYE";
        const trigger:any=getAllSkills("SAM").get(popKey);
        const originSeq=session.nativeGrants?.get(sourceKey+":self")?.sequence??request.sequence;
        const node:any=skillNode(sourceKey);node.nativeSequence=originSeq;
        captureGrants(session,game,node,()=>trigger.onConfirm(game,node));
        if (sourceKey==="TENGENTSU" && eye) eye.eyeConsumed=true;
        if (session.ownedSamurai90 && sourceKey === "TENGENTSU") foresightHealing(session, node);
        result.triggered=true;
        return result;
    }
    if(game.job!=="WHM" || request.protected || request.healthDamage===0 ||
        !game.hasResourceAvailable("LITURGY_OF_THE_BELL"))return result;
    const ground=session.groundEffects?.get("LITURGY_OF_THE_BELL");
    if(session.ownedGround&&(!ground?.confirmed||ground.instance!==request.groundInstance||ground.expires<game.getDisplayTime()))return result;
    const trigger:any=getAllSkills("WHM").get("LITURGY_TRIGGER");
    const cooldown=game.cooldowns.get(trigger.cdName);
    if(cooldown.stacksAvailable()===0)return result;
    const now=game.getDisplayTime();
    const node:any=skillNode("LITURGY_TRIGGER");node.nativeGroundInstance=request.groundInstance;node.nativeGroundCount=request.healTargetCount;
    const potency=new Potency({config:game.config,sourceTime:now,sourceSkill:"LITURGY_TRIGGER",aspect:Aspect.Other,
        basePotency:trigger.healingPotencyFn(game),snapshotTime:now,description:"confirmed incoming damage",
        healTargetCount:session.ownedGround?request.healTargetCount:session.bellTargets??1,falloff:0});
    potency.addModifiers(...trigger.jobHealingPotencyModifiers(game));
    result.uncertain=true;
    // This shares the existing helper cooldown, without rolling the player's action locks.
    try{
        cooldown.useStack();
        trigger.onConfirm(game,node);
        if(!session.ownedGround||request.healTargetCount>0&&tagGroundHealing(session,potency,"LITURGY_OF_THE_BELL",node,request.sequence)) {
            // TH9 fight 12: the second Slash snapshots at 52.004, the Bell pulse snapshots at
            // 52.671 and its first HP application follows at 53.384. Keep the snapshotted
            // potency and original recipients while the other Slash impacts finish landing.
            const slashPulse = session.encounterTargetProfile && game.config.level === 90 &&
                (request.incomingAction === 25303 || request.incomingAction === 25582);
            if (slashPulse) game.addEvent(new Event("Dragonsong Slash Bell application", .71,
                () => controller.resolveHealingPotency(potency)));
            else controller.resolveHealingPotency(potency);
        }
        result.triggered=true;delete result.uncertain;
    }catch(error){session.faulted=true;throw error;}
    return result;
    };
    if(request.time>game.getDisplayTime()){
        result.queued=true;
        game.addEvent(new Event("confirmed native incoming damage",request.time-game.getDisplayTime(),apply));
        return result;
    }
    return apply();
}
