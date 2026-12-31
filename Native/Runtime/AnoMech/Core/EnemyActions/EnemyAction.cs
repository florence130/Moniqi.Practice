using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

// Everything one enemy action does; a purely visual cast needs none, use SimEnemy.Cast(actionId).
// Most defaults (cast time, area shape) come from the game's Action Excel sheet.
// Lives as a static readonly field in a scenario's <Scenario>Actions.cs.
public sealed record EnemyAction(uint ActionId)
{
    public Action<EnemyActionContext>? PrepareExternalResponse { get; init; }
    // The original player source owns application timing; completing its displayed cast must not add the enemy release gap.
    internal bool CompleteSourceCastAtBarEnd { get; init; }
    internal Action<AnoMech.Core.Game.ActionReleased>? OnNativeRelease { get; init; }
    internal Action<SimWorld, SimCharacter, SimCharacter, SimStatus>? OnImpactStatusConfirmed { get; init; }
    internal ushort PlayerSourceSequence { get; init; }
    internal Func<bool>? CanRelease { get; init; }
    // A delayed player hit may depend on a particular targetable window.
    // The area is frozen at release. Only the original recipient is rechecked.
    internal Func<SimEnemy, bool>? CanReceiveDelayedHit { get; init; }
    internal bool AllowCasterWalk { get; init; }
    internal Action? OnCastMoved { get; init; }
    internal AnoMech.Core.Game.ActionActorSnapshot? AlliedStatusRecipient { get; init; }
    internal AnoMech.Core.Game.ActionActorSnapshot? DamageOwner { get; init; }
    internal EnemyAction FromDamageOwner(SimEnemy? owner) => owner == null ? this
        : this with { DamageOwner = AnoMech.Core.Game.ActionActorSnapshot.Capture(owner) };
    public CastSpec Cast { get; init; } = new();
    public AreaSpec Area { get; init; } = new();
    public IReadOnlyList<IEnemyActionEffect> Effects { get; init; } = [];
    public TimingSpec Timing { get; init; } = new();
    internal bool PiercesTankProtection { get; init; }
    internal bool PiercesShields { get; init; }
    internal bool KeepPracticeKnockback { get; init; }
    public bool CaptureActorState { get; init; }
    internal EnemyDamageSourceAuthority? SourceAuthority { get; init; }
    public EnemyActionCadence? Cadence { get; init; }

    // Extra explanation for deaths caused by this action
    public string? DeathExplanation { get; init; }
}

public enum EnemyActionResponseDisposition { Fallback, Owned, Uncertain }
public enum KnockbackResistance { Unreviewed, Resistible, Piercing }

// Cast bar and animation settings the Action sheet lacks, plus overrides of the ones it has.
public sealed record CastSpec
{
    // Delay from cast bar end to action effect. The in-game bar is this much shorter than the
    // sheet's cast time. Instant actions have neither.
    public const float ActionEffectOffset = 0.3f;

    // How long after release the caster stays rooted while the animation plays. Read it from an
    // in-game replay. Default is just a placeholder.
    public float AnimationLock { get; init; } = 0.6f;
    // How long after the bar starts the omen appears. Read it from an in-game replay.
    public float OmenDelay { get; init; }
    // An invisible damage helper may share a boss's tell. Keep its snapshot and release
    // clock without sending a second bar, ground omen or cast announcement.
    internal bool SilentWindup { get; init; }
    public bool Interruptible { get; init; }

    // Only for the rare case where the in-game cast time differs from the sheet's: the bar retail
    // shows. The ActionEffect still follows it by ActionEffectOffset.
    public float? CastSecondsOverride { get; init; }

    // Turns the omen, the animation and the area from the caster's facing, in radians.
    public float Rotation { get; init; }
    // Some back cleaves use a rear-facing area but the release animation keeps the actor's heading.
    internal float? EffectRotation { get; init; }

    // False for an action retail fires at a target without turning the caster to it.
    public bool FaceTarget { get; init; } = true;

    // A fixed-facing actor can designate a cast target without aiming its cast bar at that player.
    public bool KeepCastHeading { get; init; }

    // Lists the caster as its own target in the ActionEffect when cast at itself, as retail logs a
    // show cast whose target-side VFX need it (DSR Final Chorus). Off by default: a self-cast is
    // otherwise sent with no target.
    public bool ListSelf { get; init; }
}

// The sheet's area is enough for most actions; customize it here when it isn't.
public sealed record AreaSpec
{
    // The one dimension the sheet lacks.
    // Cone: half-angle in radians (default 30°).
    // Donut: inner safe radius (default 0).
    // Ignored for other shapes.
    public float? Size { get; init; }

    // Turns only the area from the caster's facing, in radians, for an action that hits away from
    // where it faces and leaves the packet's rotation alone (FRU Twin Stillness' rear half).
    public float Rotation { get; init; }

    // Signed lateral distance from the emitter to the centreline of the damage area.
    public float RightOffset { get; init; }

    // Changes the area's shape; required when the sheet's CastType is Custom.
    public CastType? CastTypeOverride { get; init; }

    // The reach that lands where the sheet's EffectRange differs (DSR's Dimensional Collapse grows
    // from 3y to 9y before it goes off).
    public float? Range { get; init; }
    public int CircleOmenSteps { get; init; }
    internal (float Radius, int Steps)? CircleGrowth =>
        CircleOmenSteps > 0 && Range is { } radius ? (radius, CircleOmenSteps) : null;

    // Spares the one character on caster's spot.
    public bool ExcludeCaster { get; init; }

    // Filters or orders the characters caught in the area before effects are applied.
    public Func<EnemyActionContext, IReadOnlyList<SimCharacter>, IReadOnlyList<SimCharacter>>? AdjustTargets { get; init; }
}

// When the action's effects land.
// Offsets count from cast bar end, not from the ActionEffect (vfx, always plays CastSpec.ActionEffectOffset later).
public sealed record TimingSpec
{
    // Snapshot: who is hit, when statuses land and who dies are decided here.
    // Hard to measure; keep 0 (bar end) unless the game clearly snapshots later. Past
    // CastSpec.ActionEffectOffset the ActionEffect goes out before the hits are known and shows no damage.
    public float ResolveSnapshotOffset { get; init; }
    // Visual only: when flytext shows and killed characters die, counted from the snapshot.
    // Also starts knockbacks that have no delay of their own.
    // The default is a placeholder; measure each action's from a replay.
    public float DamageDelay { get; init; } = 1f;
    // Some periodic statuses appear in the original release, before the HP impact.
    internal bool ConfirmStatusesOnRelease { get; init; }
}
