using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice
{
    private readonly List<SimEnemy> chakrams = [];
    private float safeAxis;
    private readonly List<Vector2> mines = [];
    private int iceSeat;
    private int[] counters = [];
    private static readonly EnemyAction PhotonHit = new((uint)TeaSkill.PhotonHit)
    {
        CaptureActorState = true,
        Effects = [new ReduceToOne()]
    };

    private void ScheduleSight()
    {
        var rng = World.Stream("tea.chakrams");
        safeAxis = rng.Next(4) * 45;
        PairAt(22.5f, () =>
        {
            var players = Alive.ToArray();
            foreach (var angle in new[] { -90, 90 })
            {
                var at = Clock(safeAxis + angle, 24);
                var aim = players.Length > 0 ? Flat(players[rng.Next(players.Length)]) : Vector2.Zero;
                if (Spawn(BNpcBaseId.SteamChakram, BNpcNameId.SteamChakram, at, rotation: Heading(at, aim)) is { } wheel)
                    chakrams.Add(wheel);
            }
        });
        At(24.1f, () => { foreach (var wheel in chakrams) wheel.Cast(TeaActions.EyeOfTheChakram); });
        PairAt(27.3f, () => chaser.Cast((uint)TeaSkill.OpticalSight));
        PairAt(29.5f, () =>
        {
            foreach (var member in Alive) Ground(TeaSkill.OpticalBlaster, Flat(member), 6);
        });
        At(32, () => { foreach (var wheel in chakrams) wheel.Despawn(); });
        Photon(36.4f, false);
        PairAt(43.6f, () =>
        {
            if (Tank(chaser) is not { } tank) return;
            chaser.Follow(null);
            chaser.Face(tank);
            chaser.Cast(TeaHits.Cone(TeaSkill.SpinCrusher, 90, Severity.Lethal));
        });
    }

    private void Photon(float at, bool tanksOnly)
    {
        PairAt(at - 3, () => chaser.Cast((uint)TeaSkill.Photon));
        PairAt(at, () =>
        {
            for (var i = 0; i < (tanksOnly ? 2 : 8); i++)
                if (Seat(i) is { } member) Helper(Flat(member))?.Cast(PhotonHit, member);
        });
    }

    private void ScheduleMissiles()
    {
        var rng = World.Stream("tea.missiles");
        iceSeat = rng.Next(2);
        counters = rng.Shuffle(Enumerable.Range(4, 4)).Take(2).Order().ToArray();
        PairAt(55.5f, () => justice.Cast((uint)TeaSkill.MissileCommand));
        PairAt(59.5f, () =>
        {
            foreach (var bait in Alive.OrderByDescending(m => Vector3.DistanceSquared(m.Position, justice.Position)).Take(2))
            {
                var point = Flat(bait);
                Ground(TeaSkill.EarthMissile, point, 4);
                At(63.4f, () => PlaceMissileZone(EObjId.EarthMissileFire, point, 5, 75.1f));
            }
        });
        PairAt(61.4f, () =>
        {
            Seat(iceSeat)?.AttachLockonVfx(67);
            foreach (var index in counters) Seat(index)?.AttachLockonVfx(65);
        });
        PairAt(61.5f, () =>
        {
            foreach (var bait in Alive.OrderByDescending(m => Vector3.DistanceSquared(m.Position, justice.Position)).Take(2))
            {
                var point = Flat(bait);
                Ground(TeaSkill.Minefield, point, 4);
                At(64.5f, () => mines.Add(point));
            }
        });
        PairAt(66.6f, ResolveMissiles);
        At(73.7f, () =>
        {
            foreach (var point in mines) Helper(point)?.Cast(TeaHits.Hit(TeaSkill.MineFailure, Severity.Lethal));
            mines.Clear();
        });
    }

    private void MonitorMissiles()
    {
        MonitorMissileZones();
        for (var index = mines.Count - 1; index >= 0; index--)
        {
            var point = mines[index];
            for (var seat = 0; seat < 8; seat++)
            {
                if (Seat(seat) is not { } actor || !Within(Flat(actor), point, 2)) continue;
                mines.RemoveAt(index);
                Helper(point)?.Cast(TeaHits.Hit(TeaSkill.Mine));
                break;
            }
        }
    }

    private void ResolveMissiles()
    {
        foreach (var index in counters)
            if (Seat(index) is { } carrier) Helper(Flat(carrier))?.Cast(TeaActions.Enumeration, carrier);
        if (Seat(iceSeat) is not { } actor) return;
        Helper(Flat(actor))?.Cast(TeaHits.Hit(TeaSkill.IceMissile) with
        {
            Effects = [OnTarget(Damage()), OnOthers(Damage(Severity.Lethal))]
        }, actor);
        var impact = Flat(actor);
        At(67.4f, () => PlaceMissileZone(EObjId.EarthMissileIceSmall, impact, 6, 74.2f));
        At(71.4f, () => PlaceMissileZone(EObjId.EarthMissileIceLarge, impact, FrozenRadius, 77.2f));
        At(73, () => FreezeTornado(impact));
    }
}
