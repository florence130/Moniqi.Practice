#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatAutoSettlement
{
    public const string Level80="cn-2026.10.06-auto80-v1";
    public const string Level90="cn-2026.10.06-auto90-v1";
    public const string Level100="cn-2026.10.06-auto100-v1";
    public const string Revision="cn-auto-damage-reference-v1";

    public static void ValidateProfile(string id,string numericId,CombatNumericProfile p)
    {
        if(id!=(p.Level==80?Level80:p.Level==90?Level90:p.Level==100?Level100:""))
            throw new InvalidOperationException("Auto settlement requires an independent matching level/version contract.");
        CombatHitSettlement.ValidateProfile(numericId,p);
    }

    internal static decimal SkillSpeedFactor(CombatNumericProfile profile, int skillSpeed) =>
        (1000 + decimal.Floor(130m * (skillSpeed - profile.BaseSub) / profile.LevelDiv)) / 1000;

    private static decimal SwingSpeed(CombatNumericProfile p, CombatHitInput input, int raw, int delay)
    {
        var speed = SkillSpeedFactor(p, input.Attributes.SkillSpeed);
        if(input.Component!="auto"||input.AutoAttack is not{} auto||auto.BasePotency!=raw||input.Periodic!=null||
            auto.WeaponDelayMilliseconds!=delay||auto.WeaponDelayMilliseconds is <1000 or >10000||
            input.AdditivePotency!=0||input.EffectivePotency!=input.BasePotency||Math.Abs(input.BasePotency-raw*speed)>.0000001m)
            throw new InvalidOperationException("Auto raw potency, speed or intrinsic weapon delay differs from its snapshot.");
        return speed;
    }

    internal static CombatHitResult Damage100(CombatNumericProfile p, uint jobId, CombatAutoAttackProfile weapon,
        CombatHitInput input, CombatHitRolls rolls, CombatMedicineProfile? medicine, int primaryPercent)
    {
        ValidateProfile(Level100, input.Profile, p);
        var job = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == jobId);
        var raw = jobId is 23 or 31 ? 80 : 90;
        var speed = SwingSpeed(p, input, raw, weapon.DelayMilliseconds);
        var bonus = 0;
        if (input.TinctureRequiresAttributeProfile)
        {
            if (medicine?.MedicineItem100 == null) throw new InvalidOperationException("Missing level 100 medicine for weapon swing.");
            medicine.Validate(p, input.Attributes, primaryPercent);
            if (job.PrimaryStat is 1 or 2) bonus = medicine.BoostedWithPrimaryPenalty(primaryPercent).MainStat - p.MainStat;
        }
        // Physical swings use the same weakened primary as weaponskills. A caster swings with STR.
        var main = primaryPercent != 100 && job.PrimaryStat is 1 or 2
            ? p.MainStat : checked((int)((long)weapon.MainStat * primaryPercent / 100));
        var actual = weapon with { MainStat = checked(main + bonus) };
        return CombatHitSettlement.Calculate(p, DirectFormula.PhysicalDamage, input with { BasePotency = raw, EffectivePotency = raw },
            rolls, null, primaryPercent, speed, false, actual, bonus);
    }

    public static CombatHitResult Damage(string id,CombatNumericProfile p,CombatAttributeSnapshot attributes,
        CombatHitInput input,CombatHitRolls rolls,CombatMedicineProfile? medicine=null,int primaryPercent=100)
    {
        return Damage(id, p, attributes, attributes.HitAttributes, input, rolls, medicine, primaryPercent);
    }

    internal static CombatHitResult Damage(string id, CombatNumericProfile p, CombatAttributeSnapshot attributes,
        CombatHitAttributes confirmedHitStats, CombatHitInput input, CombatHitRolls rolls, CombatMedicineProfile? medicine, int primaryPercent)
    {
        ValidateProfile(id,input.Profile,p);
        CombatHitSettlement.ValidateAttributes(input.Attributes,p);
        if(attributes.Medicine!=null||input.Attributes!=confirmedHitStats||
            p!=(CombatAttributeProfile.WithPrimaryPenalty(attributes,primaryPercent) with{Source=p.Source}))
            throw new InvalidOperationException("Auto settlement lost its original attribute snapshot.");
        var job=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==attributes.JobId);
        var stat=job.PrimaryStat is 4 or 5?1u:job.PrimaryStat;
        var raw=job.JobId is 23 or 31?80:90;
        var speed = SwingSpeed(p, input, raw, attributes.Weapon.DelayMilliseconds);
        var main=attributes.Attributes[stat];
        if(primaryPercent!=100)
        {
            if(primaryPercent is not(75 or 50)||attributes.FoodBonuses.GetValueOrDefault(stat)!=0)
                throw new InvalidOperationException("Unsupported auto primary-attribute penalty/food ordering.");
            main=checked((int)((long)attributes.BaseAndGear[stat]*primaryPercent/100*(100+attributes.PartyBonusPercent)/100));
        }
        medicine?.Validate(p,input.Attributes,primaryPercent);
        var medicineBonus=0;
        if(input.TinctureRequiresAttributeProfile)
        {
            if(medicine==null)throw new InvalidOperationException("Auto tincture requires an explicit attribute profile.");
            if(stat==job.PrimaryStat)medicineBonus=medicine.BoostedWithPrimaryPenalty(primaryPercent).MainStat-p.MainStat;
        }
        var weapon=new CombatAutoAttackProfile(checked(main+medicineBonus),job.MainModifiers[stat],attributes.Weapon.PhysicalDamage,
            attributes.Weapon.DelayMilliseconds,0,0);
        return CombatHitSettlement.Calculate(p,DirectFormula.PhysicalDamage,input with{BasePotency=raw,EffectivePotency=raw},
            rolls,null,primaryPercent,speed,false,weapon,medicineBonus);
    }
}
