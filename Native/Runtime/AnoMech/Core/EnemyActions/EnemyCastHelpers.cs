using System;
using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

// Reuse invisible actors for simultaneous ground casts. Damage, release timing and replication
// still go through SimEnemy.Cast. Never move an actor while its previous cast is winding up.
internal sealed class EnemyCastHelpers : IDisposable
{
    private readonly List<SimEnemy> actors = [];
    private readonly SimWorld world;
    private readonly uint helperId;
    private readonly int capacity;
    private int cursor;

    internal EnemyCastHelpers(SimWorld world, uint helperId, int count)
    {
        this.world = world;
        this.helperId = helperId;
        capacity = count;
    }

    internal void PrepareFrame()
    {
        if (actors.Count >= capacity) return;
        for (var i = 0; i < 2 && actors.Count < capacity; ++i)
        {
            if (world.SpawnEnemy(new(helperId, Level: 1, EnemyList: EnemyListMode.Never,
                Visibility: SpawnVisibility.InvisibleHelper, Engaged: false)) is not { } actor) return;
            actors.Add(actor);
        }
    }

    internal void Cast(SimEnemy? owner, uint id, CastTarget target = default, Placement? at = null, float animationLock = .6f) =>
        Cast(owner, new EnemyAction(id) { Cast = new() { AnimationLock = animationLock } }, target, at);

    internal void Cast(SimEnemy? owner, EnemyAction action, CastTarget target = default, Placement? at = null)
    {
        if (!owner.IsAlive()) return;
        var placement = at ?? owner!.Placement();
        for (int i = 0; i < actors.Count; ++i)
        {
            var helper = actors[cursor];
            cursor = (cursor + 1) % actors.Count;
            if (!helper.IsAlive() || helper.AnimationLock || helper.PacketSpawnFailed || helper.PacketSpawnPending) continue;
            helper.SetPosition(placement);
            helper.Cast(action.FromDamageOwner(owner), target);
            return;
        }
        world.Fail($"场地技能 {action.ActionId} 无可用施法者，请重新开始。", freeze: true);
    }

    internal void Reset()
    {
        foreach (var actor in actors)
            if (actor.IsActive && actor.AnimationLock) actor.CancelCast(CastCancelReason.Silent);
        cursor = 0;
    }

    public void Dispose()
    {
        foreach (var actor in actors) actor.Despawn();
        actors.Clear();
    }
}
