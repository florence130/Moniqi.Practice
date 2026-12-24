#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatBarrageSettlement
{
    public const string Level80="cn-2026.10.06-barrage80-v1";
    public const string Level90="cn-2026.10.06-barrage90-v1";
    public const string Level100="cn-2026.10.06-barrage100-v1";
    public const string Revision="cn-barrage-hit-reference-v1";
    // UNVERIFIED as native animation delays; these are versioned log-application offsets.
    public static double Offset(int index)=>index switch{0=>0,1=>.134,2=>.267,_=>throw new ArgumentOutOfRangeException(nameof(index))};

    public static void ValidateProfile(string contract,string numeric,CombatNumericProfile profile,string job)
    {
        CombatHitSettlement.ValidateProfile(numeric,profile);
        if(job!="BRD"||contract!=(profile.Level==80?Level80:profile.Level==90?Level90:Level100))
            throw new InvalidOperationException("Barrage needs an independent matching BRD level contract.");
    }

    public static CombatHitResult[] Calculate(CombatNumericProfile profile,CombatHitInput input,Func<CombatHitRolls> roll,
        CombatMedicineProfile? medicine,int primaryPercent)
    {
        var barrage=input.Factors.Where(f=>f.Source=="barrage").ToArray();
        if(input.Component!="direct"||!input.IndependentHitsRequired||input.PetModifier||input.Pet!=null||input.Periodic!=null||input.AutoAttack!=null||
            input.BasePotency!=(profile.Level==80?260:profile.Level==90?260:280)||input.AdditivePotency!=0||input.EffectivePotency!=input.BasePotency||input.Falloff!=1||
            barrage.Length!=1||barrage[0].Factor!=3)
            throw new InvalidOperationException("Barrage must retain three full-potency arrows and its original source snapshot.");
        return Enumerable.Range(0,3).Select(index=>
        {
            var arrow=input with{Factors=input.Factors.Where(f=>f.Source!="barrage").ToArray(),IndependentHitsRequired=false,
                ApplicationTime=input.ApplicationTime+Offset(index)};
            var hit=CombatHitSettlement.Direct(profile,DirectFormula.PhysicalDamage,arrow,roll(),medicine,primaryPercent);
            return hit with{Steps=new Dictionary<string,decimal>(hit.Steps){{"barrage",1},{"hitIndex",index},{"hitCount",3},
                {"firstApplicationTime",(decimal)input.ApplicationTime}}};
        }).ToArray();
    }
}
