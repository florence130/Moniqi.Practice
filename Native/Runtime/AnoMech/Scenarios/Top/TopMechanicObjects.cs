using System.Collections.Generic;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top;

// Only objects created by this mechanic belong to it. The live boss, party,
// summons and other systems can all be using the same world between casts.
internal sealed class TopMechanicObjects(SimWorld world)
{
    private readonly List<ISimObject> owned = [];
    internal SimParty Party => world.Party;
    internal bool Owns(ISimObject actor) => owned.Contains(actor);

    internal SimEnemy? SpawnEnemy(EnemySpawnConfig config) => Track(world.SpawnEnemy(config));

    internal T? Track<T>(T? actor) where T : class, ISimObject
    {
        if (actor != null) owned.Add(actor);
        else world.Fail("绝欧机制对象生成失败。", freeze: true);
        return actor;
    }

    internal void Retire() => owned.Despawn();
}
