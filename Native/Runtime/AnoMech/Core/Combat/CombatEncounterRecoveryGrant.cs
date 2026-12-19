using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed class CombatEncounterRecoveryGrant
{
    private readonly SimWorld world;
    private readonly DamageEventContext context;
    internal ActionActorSnapshot Source { get; }
    internal ActionActorSnapshot Target { get; }
    internal SimStatus Status { get; }
    private readonly long revision;

    internal bool Matches(SimCharacter source, SimCharacter target, SimStatus status) =>
        world.DamageContext == context && Source.IsCurrent && Target.IsCurrent &&
        ReferenceEquals(Source.Actor, source) && ReferenceEquals(Target.Actor, target) &&
        ReferenceEquals(Status, status) && status.IsActive && status.Revision == revision;

    internal CombatEncounterRecoveryGrant(SimWorld world, ActionActorSnapshot source, ActionActorSnapshot target, SimStatus status)
    {
        this.world = world;
        context = world.DamageContext;
        Source = source; Target = target; Status = status; revision = status.Revision;
        if (!CombatDsrRescueRules.Embedded.ReceivedHealing.Any(r => r.StatusId == status.StatusId) ||
            target.Actor is not SimEnemy { BNpcBaseId: 13117, MaxHealth: 103800, SpawnConfig.IsHostile: false } || !TryRead(out _))
            throw new InvalidOperationException("Recovery-down lacks its original confirmed rescue recipient.");
    }

    internal bool TryRead(out float remaining)
    {
        remaining = 0;
        if (world.DamageContext != context || !Target.IsCurrent || !Source.IsCurrent) return false;
        Target.Actor.FlushPendingStatuses();
        if (Target.Proxy is not ICombatStatusReadback read || read.ReadCombatStatuses() is not { } native)
            throw new InvalidOperationException("Recovery-down native status readback is unavailable.");
        var rows = native.Where(s => s.StatusId == Status.StatusId).ToArray();
        if (!Status.IsActive)
        {
            if (rows.Length != 0) throw new InvalidOperationException("Expired recovery-down remains in native state.");
            return false;
        }
        if (Status.Revision != revision || Status.Hidden || rows.Length != 1 || rows[0].Param != Status.Stacks ||
            rows[0].SourceEntityId != (Status.ShownSource ?? Status.SourceObject).ObjectId ||
            !ReferenceEquals(Target.Actor.FindStatus(Status.StatusId, Status.SourceObject), Status))
            throw new InvalidOperationException("Recovery-down no longer matches its exact logical/native grant.");
        remaining = Math.Min(Status.RemainingTime, rows[0].RemainingTime);
        if (!float.IsFinite(remaining) || remaining <= 0 || remaining > 60.01f)
            throw new InvalidOperationException("Recovery-down duration is outside its original window.");
        return true;
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal Func<SimCharacter, CombatEncounterRecoveryGrant?>? EncounterRecoveryPolicy { get; set; }

    private IEnumerable<CombatPartyBuffObservation> ReadEncounterRecovery(CombatActorToken target)
    {
        if (EncounterRecoveryPolicy?.Invoke(Get(target).Actor) is not { } grant ||
            !ReferenceEquals(Get(target).Actor, grant.Target.Actor) || !ReferenceEquals(Get(target).Proxy, grant.Target.Proxy) ||
            !grant.TryRead(out var remaining)) yield break;
        if (!TryBind(grant.Source.Actor, out var source)) throw new InvalidOperationException("Original recovery-down caster retired.");
        yield return new(source!, target, grant.Status.StatusId, grant.Status.Stacks, remaining, grant.Status.Revision, false);
    }
}
