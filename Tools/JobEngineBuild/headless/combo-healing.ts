import { captureReceivedHealing } from "./received-healing";
import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/combo-barriers.json";
import { Potency,Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";

export function confirmComboHealing(session:any,skill:any,node:any,confirm:()=>void){
    const game=session.game;
    const rule=session.ownedCombo?rules.Rules.find(r=>r.JobKey===game.job&&r.ActionKey===skill.name&&game.config.level>=r.HealingMinimumLevel):undefined;
    const combo=rule&&((rule as any).Trigger==="source-confirm"?
        (!(rule as any).HealingTrait||game.hasTraitUnlocked((rule as any).HealingTrait)):
        game.hasResourceExactly((rule as any).ComboResource,(rule as any).ComboValue));
    let healing:any;
    if(combo){
        const damage=node.getInitialPotency();
        if(!damage)throw Error("A combo recovery input needs its original source damage potency");
        healing=new Potency({config:game.config,sourceTime:game.getDisplayTime(),sourceSkill:skill.name,aspect:Aspect.Other,
            basePotency:rule!.HealingPotency,snapshotTime:game.getDisplayTime(),healTargetCount:1});
        healing.addModifiers(...skill.jobHealingPotencyModifiers(game));
        if(game.hasResourceAvailable("TINCTURE"))healing.addModifiers(Modifiers.Tincture);
        healing.nativeOrigin=node.nativeSequence;healing.nativeReceivedOwnerOnly=true;captureReceivedHealing(session,healing);
        const critical=game.triggersEffect(game.config.critRate);
        damage.nativeComboHealing={profile:rules.Profile,trigger:(rule as any).Trigger??"combo",base:rule!.HealingPotency,critical,
            healingPotency:healing.getNativeBarrierTargetAmounts([critical])[0].potency,
            shield:rule!.Status>0&&game.config.level>=rule!.MinimumLevel&&!!(rule as any).Trait&&game.hasTraitUnlocked((rule as any).Trait)};
        session.comboHealingInputs??=new Set();session.comboHealingInputs.add(node.nativeSequence);
    }
    confirm();
}
