using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

internal sealed class DragonsongPhaseActors(SimWorld world, DragonsongFight fight,
    IReadOnlyDictionary<uint, float>? entryHealth = null)
{
    private readonly SimWorld ownerWorld = world;
    private readonly IReadOnlyDictionary<uint, float>? entryHealth = entryHealth;
    private readonly int generation = fight.PhaseGeneration;
    private sealed record Entry(SimEnemy Actor, long Life);
    private readonly Dictionary<uint, Entry> actors = [];

    private bool Current => ReferenceEquals(ownerWorld.Numbers, fight) && fight.PhaseGeneration == generation
        && ReferenceEquals(fight.PhaseActors, this);

    private bool Primary(uint npc) => fight.Phase switch
    {
        "P2" => npc == BNpcBaseId.KingThordan,
        "P3" => npc == BNpcBaseId.Nidhogg,
        "P4" => npc is BNpcBaseId.LeftEye or BNpcBaseId.RightEye,
        "P5" => npc == BNpcBaseId.KingThordanP5,
        // Only the Mortal Vow caster is registered here. The other helpers use
        // the block-local pool and retire when their own mechanics finish.
        "P6" => npc is BNpcBaseId.NidhoggP6 or BNpcBaseId.HraesvelgrP6 or BNpcBaseId.Helper,
        "P7" => npc == BNpcBaseId.DragonKingThordan,
        _ => false,
    };

    internal static bool Owns(SimWorld world, SimEnemy actor)
        => DragonsongFight.Of(world)?.PhaseActors is { Current: true } owner
            && ReferenceEquals(owner.ownerWorld, world)
            && owner.actors.Values.Any(entry => ReferenceEquals(entry.Actor, actor) && entry.Life == actor.LifeRevision);

    internal static SimEnemy? Spawn(SimWorld world, EnemySpawnConfig config, bool placeExisting = true)
    {
        if (DragonsongFight.Of(world)?.PhaseActors is not { Current: true } owner
            || !ReferenceEquals(owner.ownerWorld, world) || !owner.Primary(config.BNpcBaseId))
            return world.SpawnEnemy(config);

        if (owner.actors.TryGetValue(config.BNpcBaseId, out var entry))
        {
            var actor = entry.Actor;
            // A missing or dead phase actor cannot be replaced by a new full-health life.
            if (!actor.IsActive || actor.LifeRevision != entry.Life
                || !actor.PacketSpawnPending && !actor.IsAlive() || !world.Children.Contains(actor)) return null;
            if (placeExisting)
            {
                actor.SetPosition(config.Placement);
                actor.SetTargetable(config.Targetable);
                actor.SetEnemyListMode(config.EnemyList);
            }
            return actor;
        }

        // A run started inside the phase: the boss enters with its logged HP there (DragonsongRun.EntryHealth).
        if (owner.entryHealth?.TryGetValue(config.BNpcBaseId, out var fraction) == true && fraction is > 0f and < 1f
            && config.MaxHealth == null && world.Numbers?.MaxHealth(config.BNpcBaseId) is { } max)
            config = config with { MaxHealth = max, InitialHealth = Math.Max(1u, (uint)(max * fraction)) };
        var spawned = world.SpawnEnemy(config);
        if (spawned is not null) owner.actors.Add(config.BNpcBaseId, new(spawned, spawned.LifeRevision));
        return spawned;
    }

    internal bool Contains(SimEnemy actor)
        => actors.Values.Any(entry => ReferenceEquals(entry.Actor, actor));

    internal bool DefeatedBy(DamageApplied damage)
        => Current && damage.Target.Actor is SimEnemy actor
            && actors.TryGetValue(actor.BNpcBaseId, out var entry)
            && ReferenceEquals(entry.Actor, actor) && actor.IsActive && actor.Dead && actor.Health == 0
            && actor.LifeRevision == entry.Life + 1
            && actor.Proxy is { Exists: true } proxy
            && proxy.EntityId == damage.Target.EntityId && proxy.GameObjectId.Id == damage.Target.GameObjectId
            && damage.HealthBefore > 0 && damage.HealthAfter == 0 && damage.ActualDelta == damage.HealthBefore;

    internal bool RemainsDefeated(DamageApplied damage)
        => Current && damage.Target.Actor is SimEnemy actor
            && actors.TryGetValue(actor.BNpcBaseId, out var entry)
            && ReferenceEquals(entry.Actor, actor) && actor.Dead && actor.LifeRevision == entry.Life + 1
            && (actor.Proxy is not { Exists: true } proxy || proxy.Health == 0
                && proxy.EntityId == damage.Target.EntityId && proxy.GameObjectId.Id == damage.Target.GameObjectId);

    internal void Clear()
    {
        if (ReferenceEquals(fight.PhaseActors, this)) fight.PhaseActors = null;
        foreach (var entry in actors.Values) entry.Actor.Despawn();
        actors.Clear();
    }
}

public sealed partial class DragonsongFight
{
    internal DragonsongPhaseActors? PhaseActors { get; set; }
}
