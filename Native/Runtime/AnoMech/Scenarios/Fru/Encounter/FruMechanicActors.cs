using System;
using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// A mechanic borrows its boss. It owns only its helpers and their scheduled work.
internal sealed class FruMechanicActors(SimWorld world) : IDisposable
{
    private readonly EventScheduler.Scope scope = world.Events.CreateScope();
    private readonly List<SimEnemy> actors = [];

    internal void At(float delay, Action action) => scope.Run(() => world.Events.Add(delay, action));

    internal SimEnemy Spawn(EnemySpawnConfig config)
    {
        if (scope.IsCancelled) throw new ObjectDisposedException(nameof(FruMechanicActors));
        var actor = world.SpawnEnemy(config) ?? throw new InvalidOperationException($"FRU actor {config.BNpcBaseId} could not spawn.");
        actor.DeferCastsUntilSpawned = true;
        actors.Add(actor);
        return actor;
    }

    internal void Release(SimEnemy actor) => actors.Remove(actor);

    internal void Adopt(SimEnemy actor) => actors.Add(actor);

    internal SimEnemy Helper(Placement placement, uint nameId) => Spawn(new(FruConstants.BNpcBaseId.Helper,
        NameId: nameId, Level: 1, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper, Placement: placement));

    public void Dispose()
    {
        scope.Dispose();
        foreach (var actor in actors) actor.Despawn();
        actors.Clear();
    }
}
