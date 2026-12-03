using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

internal sealed class EnemyDamageSourceAuthority(SimWorld world, Func<SimCharacter?> originalSource, uint actionId)
{
    private readonly DamageEventContext context = world.DamageContext;
    private bool retired;

    internal bool Current(SimWorld owner, SimCharacter source) => !retired && ReferenceEquals(world, owner)
        && world.Map.IsInInstance && world.DamageContext == context && ReferenceEquals(originalSource(), source)
        && source is SimEnemy { IsActive: true, Dead: false, SpawnConfig.IsHostile: false }
        && world.Children.Any(actor => ReferenceEquals(actor, source));

    internal EnemyDamageSourcePermit? Authorize(SimWorld owner, EnemyAction action, Guid execution, uint sequence,
        DamageActorIdentity? source, long sourceLife, IReadOnlyList<ActionActorSnapshot>? snapshots,
        IReadOnlyList<(SimCharacter Target, byte Index)> targets)
    {
        if (execution == Guid.Empty || sequence == 0 || source is null || action.ActionId != actionId
            || !ReferenceEquals(action.SourceAuthority, this) || !Current(owner, source.Actor)
            || source.Actor.LifeRevision != sourceLife || source.Actor.Casting.ActionExecutionId != execution
            || ActionActorSnapshot.Capture(source.Actor) is not { } original
            || original.EntityId != source.EntityId || original.GameObjectId != source.GameObjectId
            || snapshots is null || targets.Count is < 1 or > 32) return null;
        var admitted = new Dictionary<SimCharacter, (ActionActorSnapshot Snapshot, byte Index)>();
        foreach (var (target, index) in targets)
        {
            var snapshot = snapshots.SingleOrDefault(candidate => ReferenceEquals(candidate.Actor, target));
            if (index >= 32 || snapshot is null || !snapshot.IsCurrent
                || !world.Party.AllMembers().Any(member => ReferenceEquals(member, target))
                || !admitted.TryAdd(target, (snapshot, index))) return null;
        }
        return new(this, context, original, actionId, execution, sequence, admitted);
    }

    internal void Retire() => retired = true;
}

internal sealed class EnemyDamageSourcePermit(EnemyDamageSourceAuthority authority, DamageEventContext context,
    ActionActorSnapshot source, uint actionId, Guid execution, uint sequence,
    IReadOnlyDictionary<SimCharacter, (ActionActorSnapshot Snapshot, byte Index)> targets)
{
    internal bool Permits(SimWorld world, EnemyDamageConfirmation confirmation)
    {
        if (!authority.Current(world, source.Actor) || !source.IsCurrent || world.DamageContext != context
            || confirmation.Context != context || confirmation.ExecutionId != execution
            || confirmation.GlobalSequence != sequence || confirmation.ActionId != actionId
            || confirmation.WorldTime != world.Events.Elapsed
            || !ReferenceEquals(confirmation.Source.Actor, source.Actor)
            || !ReferenceEquals(confirmation.SourceProxy, source.Proxy)
            || confirmation.Source.EntityId != source.EntityId || confirmation.Source.GameObjectId != source.GameObjectId
            || confirmation.SourceLifeRevision != source.LifeRevision
            || !targets.TryGetValue(confirmation.Target.Actor, out var target)
            || confirmation.TargetIndex != target.Index || !ReferenceEquals(confirmation.TargetProxy, target.Snapshot.Proxy)
            || confirmation.Target.EntityId != target.Snapshot.EntityId
            || confirmation.Target.GameObjectId != target.Snapshot.GameObjectId
            || !world.Party.AllMembers().Any(member => ReferenceEquals(member, target.Snapshot.Actor))) return false;
        var actor = target.Snapshot.Actor;
        return actor.IsActive && actor.LifeRevision == target.Snapshot.LifeRevision + (actor.Dead ? 1 : 0)
            && confirmation.TargetLifeRevision == actor.LifeRevision
            && (!actor.Dead || confirmation.HealthBefore > 0 && confirmation.HealthAfter == 0);
    }
}
