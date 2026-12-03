#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatBunshinAction(string Key,uint ParentAction,uint PetAction,int Potency,double ApplicationDelaySeconds);

public static class CombatBunshinSettlement
{
    public const string Level90="cn-2026.10.06-bunshin90-v1";
    public const string Level100="cn-2026.10.06-bunshin100-v1";
    public const string Revision="cn-bunshin-damage-reference-v1";
    private sealed record Rules(string GameVersion,Dictionary<string,string> Profiles,double CalculationDelaySeconds,int NinkiOnConfirmedHit,CombatBunshinAction[] Actions);
    private static readonly Rules rules=Load();
    public static double CalculationDelaySeconds=>rules.CalculationDelaySeconds;
    public static CombatBunshinAction? Action(string key)=>rules.Actions.SingleOrDefault(a=>a.Key==key);

    private static Rules Load()
    {
        using var stream=typeof(CombatBunshinSettlement).Assembly.GetManifestResourceStream("Moniqi.Combat.Bunshin.json")!;
        var value=JsonSerializer.Deserialize<Rules>(stream)!;
        if(value.GameVersion!="2026.10.06.0000.0000"||value.Profiles["90"]!=Level90||value.Profiles["100"]!=Level100||
            value.CalculationDelaySeconds!=.089||value.NinkiOnConfirmedHit!=5||value.Actions.Length!=7||
            value.Actions.Select(a=>a.Key).Distinct().Count()!=7||value.Actions.Select(a=>a.PetAction).Distinct().Count()!=7||
            value.Actions.Any(a=>a.Potency!=160||!double.IsFinite(a.ApplicationDelaySeconds)||a.ApplicationDelaySeconds<=0))
            throw new InvalidOperationException("Bunshin rules differ from the reviewed independent contract.");
        return value;
    }

    public static void ValidateProfile(string id,string numericId,CombatNumericProfile p,uint job)
    {
        if(id!=(p.Level==90?Level90:p.Level==100?Level100:"")||job!=30)
            throw new InvalidOperationException("Bunshin requires a matching independent level/version and NIN owner.");
        CombatHitSettlement.ValidateProfile(numericId,p);
    }

    public static CombatHitResult Damage(string id,CombatNumericProfile p,CombatAttributeSnapshot attributes,
        CombatHitInput input,CombatHitRolls rolls,CombatMedicineProfile? medicine=null,int primaryPercent=100)
    {
        ValidateProfile(id,input.Profile,p,attributes.JobId);
        CombatHitSettlement.ValidateAttributes(input.Attributes,p);
        var rule=rules.Actions.SingleOrDefault(a=>a.PetAction==input.Pet?.ActionId);
        if(primaryPercent!=100||attributes.Medicine!=null||input.Attributes!=attributes.HitAttributes||
            p!=(attributes.Numeric with{Source=p.Source})||attributes.FoodBonuses.GetValueOrDefault(2u)!=0||
            rule==null||input.Component!="pet"||input.Pet?.Kind!="bunshin"||!input.PetModifier||
            input.AutoAttack!=null||input.Periodic!=null||input.AdditivePotency!=0||input.BasePotency!=rule.Potency||
            input.EffectivePotency!=rule.Potency||input.Falloff!=1||input.IndependentHitsRequired||
            input.Factors.Any(f=>f.Source is "PET" or "BUNSHIN" or "KAZEMATOI")||
            input.ForceCritical||input.ForceDirect||!input.CanCritical||!input.CanDirect)
            throw new InvalidOperationException("Unsupported Bunshin component or attribute inheritance.");
        medicine?.Validate(p,input.Attributes);
        var bonus=0;
        if(input.TinctureRequiresAttributeProfile)
        {
            if(medicine==null)throw new InvalidOperationException("Bunshin tincture requires its original attribute frame.");
            bonus=medicine.BoostedNumeric.MainStat-p.MainStat;
        }
        var job=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==30);
        var race=CombatAttributeRules.Embedded.Tribes.Single(t=>t.TribeId==attributes.TribeId).MainBonuses[2];
        var ownerBase=p.BaseMain*job.MainModifiers[2]/100+race;
        var petBase=p.BaseMain+race;
        var gear=attributes.BaseAndGear[2]-ownerBase;
        var scaling=new CombatPetScaling(checked(petBase+gear+bonus),bonus,p.MainStat,ownerBase,petBase,gear,attributes.PartyBonuses.GetValueOrDefault(2u));
        return CombatHitSettlement.Calculate(p,DirectFormula.PhysicalDamage,input,rolls,null,100,1,false,pet:scaling);
    }
}
