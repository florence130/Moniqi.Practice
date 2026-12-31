#nullable enable
using System;

namespace AnoMech.Core.Combat;

public sealed record CombatBossModWindow(float? Countdown = null, float MaxCastTime = float.MaxValue,
    float DowntimeIn = float.MaxValue, bool Dummy = false, string? Phase = null, float Now = 0f,
    float RaidBuffsLeft = 0f, float RaidBuffsIn = float.MaxValue, float UntargetableDuration = 0f, float? PhaseElapsed = null,
    bool HasMovementPlan = false, float CastWindowAfterArrival = 0, bool TargetWillChange = false,
    float SlideSeconds = CombatCastMovement.MaximumSlideSeconds, float? SecondTargetIn = null,
    float? ProjectedKillMargin = null)
{
    // Phase is diagnostic text. Only the encounter owner can supply mechanics and scheduling facts.
    internal CombatImpactPlan Impact { get; init; }
    internal CombatRotationPlan Plan { get; init; }
    internal bool CastFits(double seconds) => Math.Max(0, seconds - SlideSeconds) <= MaxCastTime;
}

internal readonly record struct CombatImpactPlan(bool SnapshotDirectTargets, bool SimulatedMedicine, bool TrackFeint);

internal readonly record struct CombatRotationPlan
{
    internal bool RecastAware { get; init; }
    internal bool SustainedCombat { get; init; }
    internal bool RepeatedMovement { get; init; }
    internal bool LongTravel { get; init; }
    internal bool FinalUptime { get; init; }
    internal bool TargetReturns { get; init; }
    internal bool SafeMeleeWeave { get; init; }
    internal bool StableFinisher { get; init; }
    internal bool MultipleMovesAhead { get; init; }
    internal bool ReserveInstant { get; init; }
    internal bool TwoUsesBeforeDowntime { get; init; }
}
