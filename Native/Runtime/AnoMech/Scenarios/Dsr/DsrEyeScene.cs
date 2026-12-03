using System.Collections.Generic;
using System.Numerics;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrEyeScene
{
    private SimEnemy? estinien;
    private bool spawned, linked, appeared;
    private readonly List<SimTether> chains = new();

    public SimEnemy? Source(uint oid) => oid == 0x333F && estinien is { IsActive: true, Dead: false } ? estinien : null;

    public object Capture() => new
    {
        Estinien = estinien == null ? null : new { estinien.EntityId, estinien.BNpcBaseId,
            NameId = DsrActorSources.NameId(estinien.BNpcBaseId), Active = estinien.IsActive, estinien.Targetable,
            NativeExists = estinien.Proxy?.Exists },
        Chains = chains.Select(chain => new { chain.TetherId, Active = chain.IsActive,
            SourceEntityId = chain.A?.EntityId, TargetEntityId = chain.B?.EntityId,
            NativeTetherId = chain.A?.Proxy is { Exists: true } proxy ? (ushort?)proxy.GetTetherId(0) : null }).ToArray(),
        Scope = "Native slot0 tether ID readback; endpoint IDs describe the owned logical chain, not independently read native endpoints or rendered pixels."
    };

    public void Update(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        if (encounter.Phase != Rules.Phase.P4Eyes) return;
        if (!spawned && encounter.Time >= 4.85f)
        {
            spawned = true;
            estinien = world.SpawnEnemy(new EnemySpawnConfig(0x333F, NameId: DsrActorSources.NameId(0x333F), Level: 90,
                Targetable: false, IsHostile: false, EnemyList: EnemyListMode.Never,
                Placement: new Placement(Vector3.Zero, 0)));
            if (estinien == null) world.Fail("DSR Estinien allocation failed", true);
        }
        if (!linked && encounter.Time >= 5.10f && estinien is { IsActive: true, Dead: false })
        {
            linked = true;
            if (actors.TryGetValue("LeftEyeP4", out var left)) chains.Add(world.Tether(left, estinien, 0xB2));
            if (actors.TryGetValue("RightEyeP4", out var right)) chains.Add(world.Tether(right, estinien, 0xB3));
        }
        if (!appeared && encounter.Time >= 5.17f)
        {
            appeared = true;
            foreach (var actor in new[] { actors.GetValueOrDefault("LeftEyeP4"), actors.GetValueOrDefault("RightEyeP4"), estinien })
                if (actor is { IsActive: true, Dead: false, Health: > 0 }) actor.PlayActionTimeline(0x1E46);
        }
    }

    public void Clear()
    {
        foreach (var chain in chains) chain.Despawn();
        chains.Clear();
        estinien?.CancelCast(CastCancelReason.Silent);
        estinien?.Despawn();
        estinien = null;
        spawned = linked = appeared = false;
    }
}
