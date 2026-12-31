#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongCombatWindows
{
    internal static bool UsesOpening(string? phase, bool sourceOwned, bool selectedNumerical, int level) =>
        phase == "P1" && sourceOwned && selectedNumerical && level == 90;

    internal static bool PrioritizeDragonActions(DragonsongFight? fight) =>
        fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } && DragonBurst(fight.Phase);

    private static bool DragonBurst(string phase) => phase is "P2" or "P3" or "P6";

    internal static DragoonRotationWindow ForDragoon(string phase, double? swordIn, double movementIn) =>
        new(phase == "P7", DragonBurst(phase), phase is "P4.5" or "P5",
            phase == "P7" && swordIn is > 0 ? swordIn : null, phase == "P7" ? movementIn : double.MaxValue);

    internal static bool Supports(string? phase) =>
        phase is "P1" or "P1.5" or "P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7";

    internal static CombatBossModWindow ForActor(DragonsongFight fight, SimWorld world, SimCharacter actor,
        uint job, float raidBuffsLeft, float? castBudget = null) => Apply(new(
        MaxCastTime: castBudget ?? float.MaxValue,
        DowntimeIn: fight.OutputDowntimeIn(world, actor),
        Phase: fight.Phase,
        Now: world.Events.Elapsed,
        PhaseElapsed: castBudget.HasValue ? fight.LogTime(world) : null,
        RaidBuffsLeft: raidBuffsLeft,
        RaidBuffsIn: fight.BurstWindowState(world).UntilNext,
        UntargetableDuration: job == 21 ? fight.ThordanUntargetableDuration(world) : 0));

    internal static CombatBossModWindow Apply(CombatBossModWindow window)
    {
        var phase = window.Phase;
        if (!Supports(phase)) return window with { Impact = default, Plan = default };
        return window with
        {
            Impact = new(SnapshotDirectTargets: true, SimulatedMedicine: true,
                TrackFeint: phase is "P1" or "P1.5" or "P6"),
            Plan = new()
            {
                RecastAware = true,
                SustainedCombat = phase is not ("P1" or "P1.5"),
                RepeatedMovement = phase == "P3",
                LongTravel = phase == "P6",
                FinalUptime = phase == "P7",
                TargetReturns = phase == "P2",
                SafeMeleeWeave = phase is "P2" or "P3",
                StableFinisher = phase is "P3" or "P6",
                MultipleMovesAhead = phase == "P3" && window.PhaseElapsed is >= 25f and < 46.87f,
                ReserveInstant = phase == "P3" && window.PhaseElapsed is >= 36.9f and < 51.31f ||
                    phase == "P7" && window.MaxCastTime < 20,
                TwoUsesBeforeDowntime = phase == "P2" && window.UntargetableDuration > 0 &&
                    window.DowntimeIn is >= 30.7f and <= 37f
            }
        };
    }
}
