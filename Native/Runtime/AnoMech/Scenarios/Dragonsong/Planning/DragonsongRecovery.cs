#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

internal enum RoutineRecoveryTiming
{
    BeforePlan,
    AfterPlan,
    ManagedByPlan
}

internal static class DragonsongRecovery
{
    internal static readonly uint[] ScholarGroupHeals = [186];
    private static readonly uint[] WhiteMageGroupHeals = [133, 124];
    private static readonly uint[] NidhoggGroupHeals = [16534, 124];

    internal static ReadOnlySpan<uint> GroupHeals(uint job, bool nidhogg) =>
        job == 28 ? ScholarGroupHeals : nidhogg ? NidhoggGroupHeals : WhiteMageGroupHeals;

    internal static ReadOnlySpan<uint> ImpactGroupHeals(uint job, bool split) => job switch
    {
        24 when split => [16534, 131, 124],
        24 => [16534, 131],
        _ => [3583, 186]
    };

    internal static ReadOnlySpan<uint> ImpactDirectHeals(uint job) => job == 28 ? [189, 185, 190] : [3570, 16531, 135];

    internal static bool ProtectedByInvulnerability(SimCharacter member, float minRemaining)
        => member.ActiveStatusSnapshot.Any(s => s.RemainingTime > minRemaining &&
            (s.StatusId is 82 or 1836 || Core.EnemyActions.IncomingDamage.GivesHpFloor(s.StatusId)));

    // A tank at the Holmgang floor can still look like the most urgent patient
    // on every hit. Check the remaining train, including its last short interval.
    internal static bool TowerRecoveryCanWait(SimCharacter member, float windowRemaining)
        => windowRemaining > 1f && Core.EnemyActions.DamageCheck.IsTank(member) &&
            ProtectedByInvulnerability(member, Math.Min(windowRemaining, 2.8f));

    internal static bool IsEyeDirectHeal(uint id) => id is 135 or 185 or 190 or 189 or 3570 or 16531;

    // The five-second tank forecast can include two swings. During the opener
    // re-evaluate after the first one if the tank can take it. This is independent
    // of which healer the scheduler visits first. Never credit an unconfirmed heal.
    internal static bool AllowKnightPhysick(float? time, uint health, uint maximum, long shield, double nextDamage)
    {
        if (health <= .35m * maximum) return true;
        if (time > 31.5f) return false;
        return time is not (>= 4f and < 18f) || health + (double)shield <= nextDamage;
    }
}

public sealed partial class DragonsongFight
{
    internal bool SanctityGroupRecovery(SimWorld world) =>
        SourceOwnsActions && SourceOwnsP1Support && Phase == "P2" && LogTime(world) is >= 112f and <= 147.8f;

    // Only routine injuries compete with the phase plan. A lethal forecast or a
    // transition is always considered first, even when the plan owns the GCD.
    internal RoutineRecoveryTiming RoutineRecovery(SimWorld world, SimPartyNpc source, ICombatPlanningSource model)
    {
        if (!SourceOwnsActions || model.Level != 90 || source.ClassJob is not (24 or 28))
            return RoutineRecoveryTiming.BeforePlan;
        if (HasFinalRaidPlan90 || Phase == "P6" && SourceOwnsP6Healing || UsesP1ReferenceHealer(world, source, model))
            return RoutineRecoveryTiming.ManagedByPlan;
        if (SanctityGroupRecovery(world) || source.ClassJob == 24 && Phase == "P2" &&
            LogTime(world) is { } time && UltimateEndMedicaWindow(124, time))
            return RoutineRecoveryTiming.AfterPlan;
        return RoutineRecoveryTiming.BeforePlan;
    }
}
