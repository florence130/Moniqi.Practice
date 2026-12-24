using System;

namespace AnoMech.Core.Combat;

public static class CombatSourceHealingCalculator
{
    public const string Revision="source-level90-and-level100-healing-reference-v2";
    public static HealingCandidateResult Calculate(int potency,CombatNumericProfile profile)
    {
        if(profile.Level==80)return CombatHealingSettlement.Source80(potency,profile);
        if(profile.Level==100)return Level100HealingReference.Calculate(potency,profile);
        if(!profile.TenacityApplies)return Level90HealingCandidate.Calculate(potency,profile);
        var baseline=Level90HealingCandidate.Calculate(potency,profile with {TenacityApplies=false});
        if(!baseline.Supported)return baseline;
        var tenacity=(1000+decimal.Floor(112m*(profile.Tenacity-profile.BaseSub)/profile.LevelDiv))/1000;
        var amount=decimal.Floor(baseline.Baseline*tenacity);
        if(amount<=0||amount*1.03m>uint.MaxValue)return new(false,0,0,0,0,"Source healing candidate is outside the native amount range.");
        return new(true,(uint)amount,(uint)decimal.Floor(amount*.97m),(uint)decimal.Floor(amount*1.03m),baseline.HealingMultiplier,
            "Explicit main-stat and tenacity healing reference; physical-job native scaling is not calibrated.");
    }
}
