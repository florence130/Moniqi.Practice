#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record CombatPetScaling(int MainStat,int MedicineBonus,int OwnerMainStat,int OwnerBaseMainStat,
    int PetBaseMainStat,int GearMainStat,int PartyBonus);

public sealed record CombatPetOwnerStats(uint Job, int OwnerBase, int BaseAndGear, int PartyBonus)
{
    // Recorded owners store the integer bonus, not its percentage.
    internal int? PartyPercent
    {
        get
        {
            for (var tier = 0; tier <= 5; tier++)
                if ((long)BaseAndGear * tier / 100 == PartyBonus) return tier;
            return null;
        }
    }

    internal int? PrimaryAt(int percent)
    {
        if (BaseAndGear < OwnerBase || PartyBonus < 0) return null;
        if (percent == 100) return checked(BaseAndGear + PartyBonus);
        if (percent is not (75 or 50) || PartyPercent is not { } tier) return null;
        // Weakness applies before the party bonus. Both steps round down independently.
        return checked((int)((long)BaseAndGear * percent / 100 * (100 + tier) / 100));
    }
}

public static class CombatPetSettlement
{
    public const string Level80="cn-2026.10.06-pet80-v1";
    public const string Level90="cn-2026.10.06-pet90-v1";
    public const string Level100="cn-2026.10.06-pet100-v1";
    public const string Revision="cn-queen-shadow-damage-reference-v1";
    private static readonly Dictionary<string,(uint Job,uint Action)> actions=new()
    {
        ["ROLLER_DASH"]=(31,17206),["ARM_PUNCH"]=(31,16504),["PILE_BUNKER"]=(31,16503),["CROWNED_COLLIDER"]=(31,25787),
        ["ABYSSAL_DRAIN_PET"]=(32,17904),["FLOOD_OF_SHADOW_PET"]=(32,17907),["SHADOWBRINGER_PET"]=(32,25881),["EDGE_OF_SHADOW_PET"]=(32,17908),
        ["BLOODSPILLER_PET"]=(32,17909),["CARVE_AND_SPIT_PET"]=(32,17915),["DISESTEEM_PET"]=(32,36933),
    };

    public static void ValidateProfile(string id,string numericId,CombatNumericProfile p,uint job)
    {
        if(id is CombatSmnPetSettlement.Level80 or CombatSmnPetSettlement.Level90 or CombatSmnPetSettlement.Level100)
        {CombatSmnPetSettlement.ValidateProfile(id,numericId,p,job);return;}
        if(id!=(p.Level==80?Level80:p.Level==90?Level90:p.Level==100?Level100:"")||job is not(31 or 32))
            throw new InvalidOperationException("Pet settlement requires a matching independent level/version and reviewed job.");
        CombatHitSettlement.ValidateProfile(numericId,p);
    }

    public static void ValidateAction(CombatPetInput input,string key,uint action,uint job)
    {
        if(input.Kind=="summoner"){CombatSmnPetSettlement.ValidateAction(input,key,action,job);return;}
        if(!actions.TryGetValue(key,out var rule)||rule!=(job,action)||input.ActionId!=action||
            input.Kind!=(job==31?"automaton-queen":"living-shadow"))
            throw new InvalidOperationException("Pet numerical input differs from its source action and owner.");
    }

    public static CombatHitResult Damage(string id,CombatNumericProfile p,CombatAttributeSnapshot attributes,
        CombatHitInput input,CombatHitRolls rolls,CombatMedicineProfile? medicine=null,int primaryPercent=100)
    {
        if(id is CombatSmnPetSettlement.Level80 or CombatSmnPetSettlement.Level90 or CombatSmnPetSettlement.Level100)
            return CombatSmnPetSettlement.Damage(id,p,attributes,input,rolls,medicine,primaryPercent);
        ValidateProfile(id,input.Profile,p,attributes.JobId);
        CombatHitSettlement.ValidateAttributes(input.Attributes,p);
        if(attributes.Medicine!=null||input.Attributes!=attributes.HitAttributes||
            p!=(CombatAttributeProfile.WithPrimaryPenalty(attributes,primaryPercent) with{Source=p.Source}))
            throw new InvalidOperationException("Pet inheritance requires its matching owner attribute snapshot.");
        var job=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==attributes.JobId);
        var tribe=CombatAttributeRules.Embedded.Tribes.Single(t=>t.TribeId==attributes.TribeId);
        var stat=job.PrimaryStat;
        if (attributes.FoodBonuses.GetValueOrDefault(stat) != 0) throw new InvalidOperationException("Pet main stat cannot include food.");
        var ownerBase = p.BaseMain * job.MainModifiers[stat] / 100 + tribe.MainBonuses[stat];
        return Damage(id, p, new CombatPetOwnerStats(job.JobId, ownerBase, attributes.BaseAndGear[stat], attributes.PartyBonuses.GetValueOrDefault(stat)),
            input, rolls, medicine, primaryPercent);
    }

    internal static CombatHitResult Damage(string id, CombatNumericProfile p, CombatPetOwnerStats owner,
        CombatHitInput input, CombatHitRolls rolls, CombatMedicineProfile? medicine, int primaryPercent)
    {
        ValidateProfile(id, input.Profile, p, owner.Job);
        CombatHitSettlement.ValidateAttributes(input.Attributes, p);
        if (!OwnerMatches(p, owner, primaryPercent))
            throw new InvalidOperationException("Pet inheritance differs from its owner's main stat.");
        if(input.Component!="pet"||input.Pet is not{} pet||!input.PetModifier||input.AutoAttack!=null||input.Periodic!=null||
            input.AdditivePotency!=0||input.EffectivePotency!=input.BasePotency||
            !actions.Values.Contains((owner.Job,pet.ActionId))||pet.Kind!=(owner.Job==31?"automaton-queen":"living-shadow")||
            input.Factors.Any(f=>f.Source=="PET"||f.Source=="DARKSIDE")||input.ForceCritical||input.ForceDirect||
            !input.CanCritical||!input.CanDirect)
            throw new InvalidOperationException("Unsupported pet component, source factor or attribute inheritance.");
        var minimum=pet.ActionId switch{17206=>240m,16504=>120m,16503=>340m,25787=>390m,_=>0};
        if(owner.Job==31)
        {
            var battery=(input.BasePotency/minimum-1)*50;
            if(battery is <0 or >50||Math.Abs(battery-decimal.Round(battery))>.0000001m)
                throw new InvalidOperationException("Queen potency differs from an original integer battery snapshot.");
        }
        else if(input.BasePotency!=(pet.ActionId==25881?570:pet.ActionId==36933?620:p.Level==80?340:420)||
            pet.ActionId==17907&&p.Level!=80||pet.ActionId==25881&&p.Level<90||
            pet.ActionId==36933&&p.Level!=100||pet.ActionId==17915&&p.Level is not (80 or 90))
            throw new InvalidOperationException("Living Shadow potency differs from the selected level/action contract.");
        medicine?.Validate(p,input.Attributes,primaryPercent);
        var bonus=0;
        if(input.TinctureRequiresAttributeProfile)
        {
            if(medicine==null)throw new InvalidOperationException("Pet tincture requires its original attribute frame.");
            bonus=medicine.BoostedWithPrimaryPenalty(primaryPercent).MainStat-p.MainStat;
        }
        var petBase = p.BaseMain + (owner.Job == 32 ? 2 : 0);
        var gear = owner.BaseAndGear - owner.OwnerBase;
        var scaling = new CombatPetScaling(checked((petBase + gear) * primaryPercent / 100 + bonus), bonus, p.MainStat, owner.OwnerBase, petBase, gear, owner.PartyBonus);
        return CombatHitSettlement.Calculate(p,DirectFormula.PhysicalDamage,input,rolls,null,primaryPercent,1,false,pet:scaling);
    }

    internal static bool OwnerMatches(CombatNumericProfile p, CombatPetOwnerStats owner, int percent) =>
        owner.PrimaryAt(percent) == p.MainStat;
}
