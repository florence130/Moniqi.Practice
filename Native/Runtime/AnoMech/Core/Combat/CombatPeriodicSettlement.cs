#nullable enable
using System;

namespace AnoMech.Core.Combat;

public static class CombatPeriodicSettlement
{
    public const string Level80 = "cn-2026.10.06-periodic80-v1";
    public const string Level90 = "cn-2026.10.06-periodic90-v1";
    public const string Level100 = "cn-2026.10.06-periodic100-v1";
    public const string DamageRevision = "cn-periodic-damage-reference-v1";
    public const string HealingRevision = "cn-periodic-healing-reference-v1";

    public static void ValidateProfile(string id, string numericId, CombatNumericProfile p)
    {
        if(id != (p.Level==80 ? Level80 : p.Level==90 ? Level90 : p.Level==100 ? Level100 : ""))
            throw new InvalidOperationException("Periodic settlement requires an independent matching level/version contract.");
        CombatHitSettlement.ValidateProfile(numericId,p);
    }

    private static (CombatHitInput Input, decimal Speed) Prepare(string id, CombatNumericProfile p, CombatHitInput input)
    {
        ValidateProfile(id,input.Profile,p);
        CombatHitSettlement.ValidateAttributes(input.Attributes,p);
        if(input.Component!="periodic"||input.Periodic is not{} tick||tick.BasePotency is <=0 or >100000||
            input.EffectivePotency!=input.BasePotency+input.AdditivePotency)
            throw new InvalidOperationException("Periodic settlement requires the original unscaled tick potency.");
        var stat=tick.SpeedStat switch {"sks"=>input.Attributes.SkillSpeed,"sps"=>input.Attributes.SpellSpeed,
            "unscaled"=>p.BaseSub,_=>throw new InvalidOperationException("Unknown periodic speed attribute.")};
        var speed=(1000+decimal.Floor(130m*(stat-p.BaseSub)/p.LevelDiv))/1000;
        if(Math.Abs(input.BasePotency-tick.BasePotency*speed)>.0000001m)
            throw new InvalidOperationException("Periodic raw potency, speed and retained source snapshot disagree.");
        return (input with{BasePotency=tick.BasePotency,EffectivePotency=tick.BasePotency+input.AdditivePotency},speed);
    }

    public static CombatHitResult Damage(string id, CombatNumericProfile p, DirectFormula formula, CombatHitInput input,
        CombatHitRolls rolls, CombatMedicineProfile? medicine=null, int primaryPercent=100)
    {
        var prepared=Prepare(id,p,input);
        return CombatHitSettlement.Calculate(p,formula,prepared.Input,rolls,medicine,primaryPercent,prepared.Speed,true);
    }

    public static CombatHitResult Healing(string id, string healingId, CombatNumericProfile p, CombatHitInput input,
        CombatHealingRolls rolls, CombatMedicineProfile? medicine=null, int primaryPercent=100)
    {
        var prepared=Prepare(id,p,input);
        return CombatHealingSettlement.Calculate(healingId,p,prepared.Input,rolls,null,medicine,primaryPercent,prepared.Speed,true);
    }
}
