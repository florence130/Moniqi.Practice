using System;
namespace AnoMech.Core.Combat;

public sealed record CombatAutoAttackProfile(int MainStat,int JobModifier,int PhysicalDamage,int DelayMilliseconds,float Range,byte AttackType,uint ActionId=7)
{
    public uint Baseline(decimal potency,CombatNumericProfile profile,int primaryPercent=100)
    {
        if(potency<=0||potency>10000||PhysicalDamage<=0||DelayMilliseconds<=0)throw new InvalidOperationException("Incomplete weapon auto-attack profile.");
        var attack=Math.Max(0,(decimal.Truncate(profile.AttackPowerCoefficient*(decimal)((int)((long)MainStat*primaryPercent/100)-profile.BaseMain)/profile.BaseMain)+100)/100);
        var determination=(1000+decimal.Floor(140m*(profile.Determination-profile.BaseMain)/profile.LevelDiv))/1000;
        var tenacity=profile.TenacityApplies?(1000+decimal.Floor(112m*(profile.Tenacity-profile.BaseSub)/profile.LevelDiv))/1000:1m;
        var weapon=decimal.Floor(decimal.Floor(profile.BaseMain*(decimal)JobModifier/1000+PhysicalDamage)*DelayMilliseconds/3000m)/100;
        var amount=decimal.Floor(decimal.Floor(decimal.Floor(decimal.Floor(potency*attack)*determination)*tenacity)*weapon)+(potency<100?1:0);
        return checked((uint)Math.Max(1,amount));
    }
}
