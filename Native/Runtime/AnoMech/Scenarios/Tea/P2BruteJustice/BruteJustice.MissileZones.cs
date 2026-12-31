using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice
{
    private const float FrozenRadius = 10;
    private sealed record MissileZone(SimEventObject? Visual, Vector2 Center, float Radius, bool Fire);
    private readonly List<MissileZone> missileZones = [];

    // A missing EObj in a crowded native pool cannot grant immunity to its area.
    internal void PlaceMissileZone(uint id, Vector2 point, float radius, float until)
    {
        var visual = World.SpawnEventObject(new EventObjectSpawnConfig
        {
            EObjId = id, EventId = EObjId.DirectorEventId, TargetableStatus = 5,
            Placement = new Placement(Xz(point), 0), Lifetime = until - Time + 1
        });
        var zone = new MissileZone(visual, point, radius, id == EObjId.EarthMissileFire);
        missileZones.Add(zone);
        At(until, () =>
        {
            missileZones.Remove(zone);
            visual?.DirectorEObjMod(7);
        });
    }

    private void MonitorMissileZones()
    {
        if (missileZones.Count == 0) return;
        foreach (var member in Alive)
            foreach (var zone in missileZones)
            {
                if (!Within(Flat(member), zone.Center, zone.Radius)) continue;
                member.Die(SimCharacterDeathExtensions.Environment,
                    zone.Fire ? "踩入大地导弹留下的火圈。" : "踩入大地导弹留下的冰圈。");
                break;
            }
    }

    private void ClearMissiles()
    {
        foreach (var zone in missileZones) zone.Visual?.Despawn();
        missileZones.Clear();
        mines.Clear();
    }
}
