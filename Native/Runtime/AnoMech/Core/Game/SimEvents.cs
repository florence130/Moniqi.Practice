using System;
using System.Collections.Generic;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using System.Linq;

namespace AnoMech.Core.Game;

// One resolve of an action, at its snapshot. Hits are the party members its area caught at their
// center, nearest Origin first; NpcHits the NPCs it caught anywhere on their hitbox, its caster aside.
// ReleaseDelay runs from the snapshot to the ActionEffect: CastSpec.ActionEffectOffset for a cast,
// 0 for an instant action.
public sealed record ActionResolved(
    EnemyAction Action,
    SimCharacter Caster,
    Placement Origin,
    IReadOnlyList<SimCharacter> Hits,
    IReadOnlyList<SimEnemy> NpcHits,
    IReadOnlyList<SimCharacter> Killed,
    float ReleaseDelay,
    Guid? ExecutionId = null,
    IReadOnlyList<ActionActorSnapshot>? TargetSnapshots = null,
    ActionActorSnapshot? CasterSnapshot = null,
    long? CasterRevision = null);

public sealed record ActionActorSnapshot(SimCharacter Actor, IBattleCharaProxy Proxy, uint EntityId,
    ulong GameObjectId, long LifeRevision, IReadOnlyList<ushort> Statuses)
{
    internal static ActionActorSnapshot? Capture(SimCharacter actor)
        => actor.IsActive && !actor.Dead && actor.Proxy is { Exists: true } proxy
            ? new(actor, proxy, proxy.EntityId, proxy.GameObjectId.Id, actor.LifeRevision,
                Array.AsReadOnly(actor.ActiveStatusSnapshot.Select(s => s.StatusId).ToArray()))
            : null;

    internal bool IsCurrent => Actor.IsActive && !Actor.Dead && Actor.LifeRevision == LifeRevision
        && ReferenceEquals(Actor.Proxy, Proxy) && Proxy.Exists && Proxy.EntityId == EntityId
        && Proxy.GameObjectId.Id == GameObjectId;
}

// A nonzero native ActionEffect receipt proves handoff, not rendered playback.
public sealed record ActionReleased(EnemyAction Action, SimCharacter Caster, Guid ExecutionId, uint Sequence, float WorldTime);

// A status gained, stacked or refreshed. PreviousStacks is 0 for a new status and equals Stacks for
// a refresh at its cap. Action and Caster are set when an action's effect applied it.
public sealed record StatusAdded(SimCharacter Holder, ushort StatusId, ushort Stacks, ushort PreviousStacks, EnemyAction? Action, SimCharacter? Caster);

public sealed record DamageEventContext(Guid RunEpoch, long Generation, string Phase);
public sealed record DamageActorIdentity(SimCharacter Actor, uint EntityId, ulong GameObjectId);
public sealed record DamageApplied(Guid? ExecutionId, uint ActionId, DamageActorIdentity? Source,
    DamageActorIdentity Target, uint HealthBefore, uint HealthAfter, uint ActualDelta,
    IReadOnlyList<ushort> TargetStatuses, DamageEventContext Context);

public enum StatusLossReason
{
    Expired,
    Removed,
    Died,
}

public sealed record StatusLost(SimCharacter Holder, ushort StatusId, ushort Stacks, StatusLossReason Reason);

public enum TetherEndReason
{
    Expired,
    // Its BreaksWhen condition held.
    Stretched,
    EndDied,
}

public sealed record TetherEnded(SimTether Tether, TetherEndReason Reason);

// What a scenario reacts to as retail does when it happens: a debuff that detonates as it runs
// out, a tether that snaps. Only for that: the fight's timeline stays in Events, and what an action
// does to its own targets in its EnemyAction effects. A scenario forwards to a shared helper
// (HelloWorldFailures) from its own hooks.
public interface IWorldEventListener
{
    void OnActionResolved(ActionResolved resolved) { }
    void OnActionReleased(ActionReleased released) { }
    void OnDamageApplied(DamageApplied damage) { }
    void OnStatusAdded(StatusAdded added) { }
    // A death godmode spares loses nothing.
    void OnStatusLost(StatusLost lost) { }
    void OnTetherEnded(TetherEnded ended) { }
}

// Queued where they happen and delivered at the end of SimWorld.Tick, so a hook can spawn, cast and
// kill without mutating a collection mid-iteration.
public sealed class SimEvents
{
    private readonly Queue<Action<IWorldEventListener>> pending = new();
    public DamageEventContext DamageContext { get; private set; } = new(Guid.NewGuid(), 0, "");
    internal RaidbossLog? Raidboss { get; set; }
    internal PracticeDamageMeter Meter { get; } = new();
    internal PartyThreat Threat { get; } = new();
    internal void SetDamageContext(string phase, string? meterPhase = null)
        => SetDamageContext(DamageContext.Generation + 1, phase, meterPhase);

    internal void SetDamageContext(long generation, string phase, string? meterPhase = null)
    {
        DamageContext = new(DamageContext.RunEpoch, generation, phase);
        Threat.BeginPhase(meterPhase ?? phase);
        if (phase.Length > 0) Meter.BeginPhase(meterPhase ?? phase);
    }
    internal void Raise(DamageApplied e) => Enqueue(l => l.OnDamageApplied(e));

    // The running scenario, host side; none on a peer, which runs no sim.
    internal IWorldEventListener? Listener { get; set; }

    internal void Raise(ActionResolved e) => Enqueue(l => l.OnActionResolved(e));
    internal void Raise(ActionReleased e) => Enqueue(l => l.OnActionReleased(e));
    internal void Raise(StatusAdded e) => Enqueue(l => l.OnStatusAdded(e));
    internal void Raise(StatusLost e) => Enqueue(l => l.OnStatusLost(e));
    internal void Raise(TetherEnded e) => Enqueue(l => l.OnTetherEnded(e));

    // Events a hook raises are delivered in the same pass.
    internal void Dispatch()
    {
        while (Listener is { } listener && pending.TryDequeue(out var deliver))
        {
            try
            {
                deliver(listener);
            }
            catch (Exception e)
            {
                DiagnosticLog.Warn($"[SimEvents] A hook threw and was skipped: {e}");
            }
        }
    }

    internal void Clear()
    {
        Listener = null;
        Threat.Clear();
        pending.Clear();
        DamageContext = new(Guid.NewGuid(), 0, "");
    }

    private void Enqueue(Action<IWorldEventListener> deliver)
    {
        if (Listener is not null) pending.Enqueue(deliver);
    }
}
