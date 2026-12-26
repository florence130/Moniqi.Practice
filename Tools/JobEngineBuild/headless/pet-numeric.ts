const actions:Record<string,Record<string,number>>={
    MCH:{ROLLER_DASH:17206,ARM_PUNCH:16504,PILE_BUNKER:16503,CROWNED_COLLIDER:25787},
    DRK:{ABYSSAL_DRAIN_PET:17904,FLOOD_OF_SHADOW_PET:17907,SHADOWBRINGER_PET:25881,EDGE_OF_SHADOW_PET:17908,
        BLOODSPILLER_PET:17909,CARVE_AND_SPIT_PET:17915,DISESTEEM_PET:36933},
    SMN:{WYRMWAVE:7428,SCARLET_FLAME:16519,LUXWAVE:36993,AKH_MORN:7449,REVELATION:16518,
        EXODUS:36999,INFERNO:25852,EARTHEN_FURY:25853,AERIAL_BLAST:25854},
};

export function validatePetNumeric(profile:unknown,level:number,numeric:string|undefined,job:string):string|undefined {
    if(profile===undefined)return undefined;
    if(job==="SMN"){
        if(![80,90,100].includes(level)||numeric!==`cn-2026.10.06-numeric${level}-v1`||profile!==`cn-2026.10.06-smn-pet${level}-v1`)
            throw Error("SMN pets require an independent matching level and numerical contract");
        return profile as string;
    }
    if(!numeric||![80,90,100].includes(level)||profile!==`cn-2026.10.06-pet${level}-v1`||!(job in actions))
        throw Error("Pet numerical settlement requires its matching level, numerical contract and reviewed job");
    return profile as string;
}

export function petNumeric(session:any,p:any) {
    if(p.nativeBunshin){
        if(!session.bunshinProfile||session.game.job!=="NIN"||p.nativeBunshin.profile!==session.bunshinProfile)
            throw Error("Unexpected Bunshin numerical component");
        return {kind:"bunshin",actionId:p.nativeBunshin.actionId};
    }
    if(!session.petNumericProfile)return undefined;
    const job=session.game.job,actionId=actions[job]?.[p.sourceSkill];
    if(!actionId)return undefined;
    if(job==="SMN"){
        const auto=[7428,16519,36993].includes(actionId);
        if(p.nativePeriodic||p.base<=0||(auto?p.nativeOverTime!=="DEMI_AUTO":p.nativeOverTime!==undefined))
            throw Error("SMN pet numerical input differs from its direct pet event");
        return {kind:"summoner",actionId};
    }
    if(p.nativeOverTime!==(job==="MCH"?"QUEEN":"ESTEEM_TRACKER")||p.nativePeriodic||p.base<=0)
        throw Error("Pet numerical metadata requires its source summon sequence and one direct hit");
    return {kind:job==="MCH"?"automaton-queen":"living-shadow",actionId};
}

export function initializePetNumeric(session:any) {
    if(!session.petNumericProfile||session.game.job!=="MCH")return;
    session.game.calculateQueenPotency=(min:number,max:number)=>{
        const bonus=session.game.resources.get("BATTERY_BONUS").availableAmount();
        if(!Number.isInteger(bonus)||bonus<0||bonus>50)throw Error("Invalid original Queen battery snapshot");
        return min+(max-min)*bonus/50;
    };
}
