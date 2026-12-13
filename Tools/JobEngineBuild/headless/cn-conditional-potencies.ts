import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/conditional-potencies.json";

export function validateCnConditionalPotencies(profile:unknown,level:number,numericProfile:string|undefined,cnPotencyProfile:string|undefined):string|undefined {
    if(profile===undefined)return undefined;
    if(![90,100].includes(level)||numericProfile!==`cn-2026.10.06-numeric${level}-v1`||
        cnPotencyProfile!==`cn-2026.10.06-potencies${level}-v1`||profile!==`cn-2026.10.06-conditional${level}-v1`)
        throw Error("CN conditional potencies require matching independent numeric, base-potency and level contracts");
    return profile as string;
}

export function initializeCnConditionalPotencies(session:any){
    if(!session.cnConditionalProfile)return;
    session.game.nativeCnConditionalPotency=(key:string,kind:string,original:number)=>{
        const rule=rules.Rules.find(r=>r.Key===key&&r.Kind===kind&&r.Job===session.game.job&&r.Level===session.game.config.level);
        if(!rule)return original;
        if(original!==rule.SourcePotency)throw Error(`Pinned conditional potency changed for ${session.game.job}/${key}/${kind}/${rule.Level}`);
        return rule.CnPotency;
    };
}
