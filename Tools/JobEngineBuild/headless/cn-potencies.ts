import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/numerical-potencies.json";

export function validateCnPotencies(profile:unknown,level:number,numericProfile:string|undefined):string|undefined {
    if(profile===undefined)return undefined;
    if(!numericProfile||![90,100].includes(level)||profile!==`cn-2026.10.06-potencies${level}-v1`)
        throw Error("CN potency corrections require an independent matching numeric/level contract");
    return profile as string;
}

export function initializeCnPotencies(session:any){
    if(!session.cnPotencyProfile)return;
    const level=String(session.game.config.level) as "90"|"100";
    session.game.nativeCnPotency=(key:string,kind:string,original:number)=>{
        const rule=rules.Rules.find(r=>r.Key===key&&r.Kind===kind&&r.Jobs.includes(session.game.job)&&r.Levels[level]);
        if(!rule)return original;
        const branch=rule.Levels[level]!;
        if(original!==branch.SourcePotency)throw Error(`Pinned potency changed for ${session.game.job}/${key}/${level}`);
        return branch.CnPotency;
    };
}
