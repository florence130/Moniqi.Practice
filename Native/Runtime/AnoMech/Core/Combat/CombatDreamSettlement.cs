#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatDreamSettlement
{
    public const string Level80="cn-2026.10.06-dream80-v1";
    public const string Level90="cn-2026.10.06-dream90-v1";
    public const string Level100="cn-2026.10.06-dream100-v1";
    public const string Revision="cn-dream-hit-reference-v1";
    // CN7.5 observed medians; native rendered timing remains unverified.
    public const double FirstDelay=.713;
    public static double Offset(int index)=>index switch{0=>0,1=>.134,2=>.267,_=>throw new ArgumentOutOfRangeException(nameof(index))};

    public static void ValidateProfile(string contract,string numeric,CombatNumericProfile profile,string job)
    {
        CombatHitSettlement.ValidateProfile(numeric,profile);
        if(job!="NIN"||contract!=(profile.Level==80?Level80:profile.Level==90?Level90:Level100))
            throw new InvalidOperationException("Dream Within a Dream requires its matching NIN level contract.");
    }

    public static CombatHitResult[] Calculate(CombatNumericProfile profile,CombatHitInput input,Func<CombatHitRolls> roll,
        CombatMedicineProfile? medicine,int primaryPercent)
    {
        if(input.Component!="direct"||!input.IndependentHitsRequired||input.PetModifier||input.Pet!=null||input.Periodic!=null||input.AutoAttack!=null||
            input.BasePotency!=180||input.AdditivePotency!=0||input.EffectivePotency!=180||input.Falloff!=1||
            input.Factors.Any(f=>f.Source=="barrage")||Math.Abs(input.ApplicationTime-input.SnapshotTime-FirstDelay)>1e-7)
            throw new InvalidOperationException("Dream Within a Dream requires three separate180-potency hits and the original snapshot.");
        return Enumerable.Range(0,3).Select(index=>
        {
            var component=input with{IndependentHitsRequired=false,ApplicationTime=input.ApplicationTime+Offset(index)};
            var hit=CombatHitSettlement.Direct(profile,DirectFormula.PhysicalDamage,component,roll(),medicine,primaryPercent);
            return hit with{Steps=new Dictionary<string,decimal>(hit.Steps){{"dreamWithinADream",1},{"hitIndex",index},{"hitCount",3},
                {"firstApplicationTime",(decimal)input.ApplicationTime},{"firstApplicationDelay",(decimal)FirstDelay}}};
        }).ToArray();
    }
}
