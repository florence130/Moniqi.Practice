#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatSmnPetSettlement
{
    public const string Level80="cn-2026.10.06-smn-pet80-v1";
    public const string Level90="cn-2026.10.06-smn-pet90-v1";
    public const string Level100="cn-2026.10.06-smn-pet100-v1";
    public const string Revision="cn-smn-pet-caster-reference-v1";
    private static readonly Dictionary<string,(uint Action,int Level,int Potency)> actions=new()
    {
        ["WYRMWAVE"]=(7428,80,150),["SCARLET_FLAME"]=(16519,80,150),["LUXWAVE"]=(36993,100,160),
        ["AKH_MORN"]=(7449,80,1300),["REVELATION"]=(16518,80,1300),["EXODUS"]=(36999,100,1500),
        ["INFERNO"]=(25852,80,750),["EARTHEN_FURY"]=(25853,80,750),["AERIAL_BLAST"]=(25854,80,750),
    };

    public static void ValidateProfile(string id,string numericId,CombatNumericProfile p,uint job)
    {
        if(job!=27||id!=(p.Level==80?Level80:p.Level==90?Level90:p.Level==100?Level100:"")||p.TraitMultiplier!=1.3m||p.TenacityApplies)
            throw new InvalidOperationException("SMN pets require an independent matching level contract and caster owner.");
        CombatHitSettlement.ValidateProfile(numericId,p);
    }

    public static void ValidateAction(CombatPetInput input,string key,uint action,uint job)
    {
        if(job!=27||input.Kind!="summoner"||input.ActionId!=action||!actions.TryGetValue(key,out var rule)||rule.Action!=action)
            throw new InvalidOperationException("SMN pet component differs from its source action and owner.");
    }

    public static CombatHitResult Damage(string id,CombatNumericProfile p,CombatAttributeSnapshot attributes,
        CombatHitInput input,CombatHitRolls rolls,CombatMedicineProfile? medicine=null,int primaryPercent=100)
    {
        ValidateProfile(id,input.Profile,p,attributes.JobId);
        CombatHitSettlement.ValidateAttributes(input.Attributes,p);
        var job=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==27);
        var race=CombatAttributeRules.Embedded.Tribes.Single(t=>t.TribeId==attributes.TribeId).MainBonuses[4];
        var owner = new CombatPetOwnerStats(27, p.BaseMain * job.MainModifiers[4] / 100 + race,
            attributes.BaseAndGear[4], attributes.PartyBonuses.GetValueOrDefault(4u));
        if (input.Attributes!=attributes.HitAttributes||p!=(CombatAttributeProfile.WithPrimaryPenalty(attributes,primaryPercent) with{Source=p.Source})||attributes.Medicine!=null||
            medicine!=null&&(id is not (Level80 or Level90)||medicine.AttributeBaseline!=attributes)||
            attributes.FoodBonuses.GetValueOrDefault(4u)!=0)
            throw new InvalidOperationException("SMN pet attribute frame or owner is unavailable.");
        medicine?.Validate(p,input.Attributes,primaryPercent);
        return Calculate(p, owner, input, rolls, primaryPercent);
    }

    internal static CombatHitResult RecordedDamage(CombatNumericProfile p, CombatPetOwnerStats owner,
        CombatHitInput input, CombatHitRolls rolls, int primaryPercent, CombatMedicineProfile? medicine = null)
    {
        ValidateProfile(Level100, input.Profile, p, owner.Job);
        CombatHitSettlement.ValidateAttributes(input.Attributes, p);
        if (!CombatPetSettlement.OwnerMatches(p, owner, primaryPercent))
            throw new InvalidOperationException("SMN pet snapshot differs from the selected owner.");
        int medicineBonus = 0;
        if (input.TinctureRequiresAttributeProfile)
        {
            if (medicine?.MedicineItem100 != 49237) throw new InvalidOperationException("Missing the summoner's original intelligence medicine.");
            medicine.Validate(p, input.Attributes, primaryPercent);
            medicineBonus = medicine.BoostedWithPrimaryPenalty(primaryPercent).MainStat - p.MainStat;
        }
        return Calculate(p, owner, input, rolls, primaryPercent, medicineBonus);
    }

    private static CombatHitResult Calculate(CombatNumericProfile p, CombatPetOwnerStats owner,
        CombatHitInput input, CombatHitRolls rolls, int primaryPercent, int medicineBonus = 0)
    {
        var rule=actions.Values.SingleOrDefault(a=>a.Action==input.Pet?.ActionId);
        var primal=rule.Action is 25852 or 25853 or 25854;
        var auto=rule.Action is 7428 or 16519 or 36993;
        var potency=primal ? p.Level switch { 80 => 600, 100 => 800, _ => rule.Potency } : rule.Potency;
        if(rule.Action==0||rule.Level>p.Level||input.Pet?.Kind!="summoner"||input.Component!="pet"||!input.PetModifier||
            input.AutoAttack!=null||input.Periodic!=null||input.IndependentHitsRequired||input.AdditivePotency!=0||
            input.BasePotency!=potency||input.EffectivePotency!=potency||input.ForceCritical||input.ForceDirect||
            (auto?input.Falloff!=1:input.Falloff is not (1 or .5m))||
            !input.CanCritical||!input.CanDirect||input.Factors.Any(f=>f.Source=="PET")||
            primaryPercent is not (100 or 75 or 50)||input.TinctureRequiresAttributeProfile && medicineBonus <= 0)
            throw new InvalidOperationException("Unsupported SMN pet potency or unresolved medicine/weakness inheritance.");
        var gear=owner.BaseAndGear-owner.OwnerBase;
        if(gear<0)throw new InvalidOperationException("SMN pet gear contribution cannot be negative.");
        var inherited=checked((p.BaseMain+gear)*primaryPercent/100+medicineBonus);
        // Public pet scaling specifies inherited main stat, not a player-relative
        // damage scalar. Caster floors are a versioned reference, not retail certification.
        var scaled=checked((int)decimal.Floor(inherited*.88m));
        var scaling=new CombatPetScaling(scaled,medicineBonus,p.MainStat,owner.OwnerBase,p.BaseMain,gear,owner.PartyBonus);
        var result=CombatHitSettlement.Calculate(p,DirectFormula.CasterDamage,input,rolls,null,primaryPercent,1,false,pet:scaling);
        var steps=new Dictionary<string,decimal>(result.Steps)
        {
            ["petMainStatBeforeScalar"]=inherited,["petMainStatScalar"]=.88m,
            ["smnCasterReference"]=1,
        };
        return result with{Steps=steps};
    }
}
