#nullable enable
using System;
using System.Collections.Immutable;

namespace AnoMech.Core.Combat;

public sealed record CombatDsrTankStatusRule(string ActionKey,string Resource,ushort StatusId);

// These are native IDs for three existing original resources, not new grants or timers.
// Factories must explicitly select this contract for owned numerical DSR90 actors.
public static class CombatDsrTankStatusRules
{
    public const string Profile90="cn-2026.10.06-dsr-tank-status90-v1";
    private static readonly ImmutableArray<CombatDsrTankStatusRule> Paladin=[new("HOLY_SHELTRON","HOLY_SHELTRON",2674)];
    internal const ushort StemTheFlow = 2679;
    private static readonly ImmutableArray<CombatDsrTankStatusRule> Warrior=[new("VENGEANCE","VENGEANCE",89),new("BLOODWHETTING","STEM_THE_FLOW",StemTheFlow)];

    public static bool Supports(string job,int level)=>level==90&&job is "PLD" or "WAR";
    public static ImmutableArray<CombatDsrTankStatusRule> For(string job,int level)
        =>!Supports(job,level)?[]:job=="PLD"?Paladin:Warrior;
    public static void Validate(string profile,string job,int level)
    {
        if(profile!=Profile90||!Supports(job,level))
            throw new InvalidOperationException("DSR tank statuses require their independent PLD/WAR90 contract.");
    }
}
