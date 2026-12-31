using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    private const ushort Sludge = 287;
    private const float WaterRadius = 7.6f;
    private readonly TeaDotPuddles water = new();
    private readonly List<TeaDotPuddles.Puddle> pools = [];
    private float nextUpdate;
    internal override void Tick(float delta)
    {
        water.Tick(clearOnExit: Sludge);
        AdvanceOrbs();
        if (Time < nextUpdate) return;
        nextUpdate = Time + .2f;
        FollowDolls();
        GuideDolls();
        if (Numerical && Routing && Time is >= 20 and < 30.6f && hand != null)
            foreach (var member in Alive) MeleeApproach.Recover(World, member, liquid, hand);
    }

    private void SpawnTornadoes()
    {
        for (var angle = 90; angle <= 270; angle += 90)
        {
            var at = Relative(angle, 15.5f);
            if (Spawn(BNpcBaseId.LiquidRage, BNpcNameId.LiquidRage, at) is not { } rage) return;
            tornadoes.Add(rage);
            var zone = World.SpawnEventObject(new EventObjectSpawnConfig
            {
                EObjId = EObjId.VoidzoneLiquidRage, EventId = EObjId.DirectorEventId, TargetableStatus = 5,
                Placement = new Placement(Xz(at), 0), Lifetime = EnrageAt + 1 - Time
            });
            pools.Add(water.Add(zone, Xz(at), WaterRadius, Sludge, "在水龙卷范围内受到了污泥伤害。"));
        }
    }

    private void ReplaceTornadoes()
    {
        ClearTornadoes();
        north = World.Stream("tea.liquid").Next(8) * 45;
        SpawnTornadoes();
    }

    private void ClearTornadoes()
    {
        foreach (var zone in pools) zone.Despawn();
        pools.Clear();
        foreach (var rage in tornadoes) rage.Despawn();
        tornadoes.Clear();
        ClearStatuses(Sludge);
    }

    private void Drainage()
    {
        var sources = World.Stream("tea.drainage").Shuffle(tornadoes).Take(2)
            .OrderBy(rage => Rotate(Flat(rage), -north).X).ToArray();
        SimCharacter? previous = null;
        foreach (var tornado in sources)
        {
            var bait = tornado == sources[0] && hand != null ? Tank(hand) : Tank(liquid);
            if (bait == null || bait == previous)
                bait = Alive.Where(m => m != previous).MinBy(m => Vector3.DistanceSquared(tornado.Position, m.Position));
            previous = bait;
            var tether = World.Tether(tornado, AnoMech.Core.SimObjects.End.Passable(bait), TetherId.Drainage, 8.5f);
            At(86.6f, () =>
            {
                if (tether.B is { } target) tornado.Cast(TeaHits.Hit(TeaSkill.Drainage), target);
                tether.Despawn();
            });
        }
    }

    private void Throttles()
    {
        foreach (var rage in tornadoes) rage.Cast((uint)TeaSkill.Gaol);
        foreach (var actor in World.Stream("tea.throttle").Shuffle(Alive).Take(6)) actor.AddStatus(Throttle, 12);
        if (Numerical || !Routing) return;
        for (var i = 0; i < 3; i++)
            At(97 + i * 2.5f, () =>
            {
                foreach (var seat in new[] { 2, 3 })
                    if (Seat(seat) is { } healer && Party.IsBotDriven(healer)) Patient(healer)?.RemoveStatus(Throttle);
            });
    }

    internal override void StatusLost(StatusLost lost)
    {
        if (lost is { StatusId: Throttle, Reason: StatusLossReason.Expired } && lost.Holder.IsAlive())
            Strike(TeaSkill.Gaol, lost.Holder, "窒息未在倒计时结束前驱散。");
    }
}
