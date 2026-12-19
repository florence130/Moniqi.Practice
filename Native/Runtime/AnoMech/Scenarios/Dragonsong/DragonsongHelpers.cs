using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

// Invisible helpers that cast a phase's ground AoEs, reused round-robin: size the pool so no cast
// outlives `count` later ones.
public sealed class DragonsongHelpers
{
    internal static bool CanRefreshFacing(SimCharacter member)
        => member is SimPartyNpc { NavigationEnabled: true } || member is SimPlayer && DebugBotControl.Enabled;

    private readonly List<SimEnemy> pool = [];
    private int next;

    public void Spawn(SimWorld world, int count)
    {
        pool.Clear();
        next = 0;
        for (var i = 0; i < count; i++)
            if (world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, Level: Level, EnemyList: EnemyListMode.Never,
                    Visibility: SpawnVisibility.InvisibleHelper)) is { } helper)
                pool.Add(helper);
    }

    public SimEnemy? At(Vector3 position, float rotation = 0f)
    {
        if (pool.Count == 0) return null;
        var helper = pool[next++ % pool.Count];
        helper.SetPosition(new Placement(position, rotation));
        return helper;
    }

    public void Clear() => pool.Clear();

    public static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
}
