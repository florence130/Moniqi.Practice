using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport : ICombatPeriodicTransport
{
    private readonly Dictionary<(CombatActorToken Source, CombatActorToken Target, ushort Status), SimStatus> periodicStatuses = new();
    public bool AddPeriodicStatus(CombatActorToken source, CombatActorToken target, ushort status, float duration)
    {
        var from = Get(source); var to = Get(target);
        var added = to.Actor.AddStatus(status, duration, 1, overrideStacks: true, sourceObject: from.Actor.GameObjectId, broadcastAddEvent: false);
        if (added is not { IsActive: true }) return false;
        periodicStatuses[(source, target, status)] = added;
        return ReferenceEquals(to.Actor.FindStatus(status, from.Actor.GameObjectId), added);
    }
    public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source, CombatActorToken target, ushort status)
    {
        if (!TryRead(source, out _, out _) || !TryRead(target, out _, out _)) return CombatPeriodicStatusState.Missing;
        if (!periodicStatuses.TryGetValue((source, target, status), out var tracked)) return CombatPeriodicStatusState.Missing;
        if (tracked.IsActive)
            return ReferenceEquals(Get(target).Actor.FindStatus(status, Get(source).Actor.GameObjectId), tracked)
                ? CombatPeriodicStatusState.Active : CombatPeriodicStatusState.Removed;
        return tracked.LastLossReason == StatusLossReason.Expired ? CombatPeriodicStatusState.Expired : CombatPeriodicStatusState.Removed;
    }
    public void RemovePeriodicStatus(CombatActorToken source, CombatActorToken target, ushort status)
    {
        if (periodicStatuses.Remove((source, target, status), out var tracked) && TryRead(target, out _, out _)) tracked.Despawn();
    }
    public void PresentDirectDamage(CombatActorToken source, CombatActorToken target, uint action, uint amount, byte flags)
        => Get(source).Proxy.ShowDirectDamage(Get(target).Proxy, action, amount, flags);
    internal void PresentWildfireImpact(CombatActorToken target)
    {
        // CN 11588 is the target-only Wildfire timeline from 29410. Reuse its
        // visual without issuing the PvP action or replaying the caster's 2878.
        if (TryRead(target, out var actor, out _) && actor is { Hostile: true })
            Get(target).Actor.PlayActionTimeline(11588);
    }
    public void PresentPeriodicTick(CombatActorToken target, uint amount, bool healing)
        => Get(target).Actor.ActorControl.PeriodicHealthTick(amount, healing);
}
