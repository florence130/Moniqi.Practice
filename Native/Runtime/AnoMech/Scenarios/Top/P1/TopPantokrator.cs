using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P1;

// Relative to the start of 31499. The ground locations are captured at cast start.
internal sealed class TopPantokrator(SimWorld world, SimEnemy boss, TopP1State state)
{
    private readonly float startedAt = world.Events.Elapsed;
    internal float Elapsed => world.Events.Elapsed - startedAt;

    internal const float Start = 64.3f;
    internal const float FirstFlame = 7.1f;
    internal const float FirstPuddle = 14.6f;
    internal const float Interval = 2f;
    internal const int FlameCount = 14;
    internal const int PuddleCount = 10;
    internal const float FirstCannon = 43.8f;
    internal const float LastCannon = 52.8f;
    internal const float Enrage = 58.7f;

    // Three alternating pairs cover overlapping 4s cones. Two sets of eight
    // cover overlapping 3s ground casts. Targeted hits have their own emitters.
    private readonly SimEnemy?[] fans = new SimEnemy?[6];
    private readonly SimEnemy?[] puddles = new SimEnemy?[16];
    private readonly SimEnemy?[] shots = new SimEnemy?[5];

    internal void Schedule(bool numerical)
    {
        boss.Cast(ActionId.Pantokrator);
        world.Teaching.Explain(5.1f, 3, "全能之主", "按组移动", role => $"全能之主，你是{state.Missiles.Number(role)}号");
        world.Teaching.Explain(FirstCannon - 4.8f, 3, "波动炮", "坦克引导，其余人分散",
            role => role.IsTank() ? "引导扇形，准备无敌" : "八方分散，避开坦克");
        world.Events.Add(5, Assign);
        for (var i = 0; i < FlameCount; ++i)
        {
            var tick = i;
            world.Events.Add(FirstFlame + tick * Interval, () => Flame(tick));
        }
        for (var i = 0; i < PuddleCount; ++i)
        {
            var tick = i;
            world.Events.Add(FirstPuddle + tick * Interval, () => Drop(tick));
        }
        for (var i = 0; i < 4; ++i)
        {
            var wave = new TopMissileWave(i);
            var markAt = i == 0 ? 5.05f : new TopMissileWave(i - 1).HitAt + .05f;
            world.Events.Add(markAt, () => TopP1Ai.MarkWave(world, this, state.Missiles.Pair(wave.CannonNumber),
                state.Missiles.Pair(wave.MissileNumber)));
            world.Teaching.Explain(wave.HitAt - 3.4f, 2.5f, "导弹和波动炮", "按序号出组",
                role => state.Missiles.Number(role) == wave.MissileNumber ? "出去放导弹" :
                    state.Missiles.Number(role) == wave.CannonNumber ? "引导分摊炮" : "跟队分摊");
            world.Events.Add(wave.HitAt, () => Resolve(wave));
        }
        world.Events.Add(new TopMissileWave(3).HitAt + .05f, () => world.Party.ClearOwnedMarks(this));
        world.Events.Add(38.5f, () => { Despawn(fans); Despawn(puddles); });
        world.Events.Add(FirstCannon - 5.1f, () => Mark(0));
        world.Events.Add(LastCannon - 5.1f, () => Mark(3));
        for (var i = 0; i < 5; ++i)
            world.Events.Add(FirstCannon + i * 2.075f, Diffuse);
        world.Events.Add(FirstCannon, () => Spread(0));
        world.Events.Add(LastCannon, () => Spread(3));
        world.Events.Add(LastCannon + 1.5f, Retire);
        if (numerical)
            world.Events.Add(Enrage, () => boss.Cast(TopActions.AtomicRay));
        else
            world.Events.Add(LastCannon + 1.5f, () => boss.SetTargetable(false));
    }

    private void Assign()
    {
        foreach (var pool in new[] { fans, puddles, shots })
        {
            for (var i = 0; i < pool.Length; ++i)
            {
                if ((pool[i] = TopRun.SpawnHelper(world)) != null) continue;
                world.Fail("全能之主判定对象生成失败。", freeze: true);
                return;
            }
        }
        foreach (var member in world.Party.ActiveMembers())
        {
            var number = state.Missiles.Number(((ISimPartyMember)member).Role);
            var missile = new TopMissileWave(number - 1);
            var cannon = new TopMissileWave((number + 1) % 4);
            member.AddStatus(missile.MissileStatus, missile.Duration);
            member.AddStatus(TopOrdinals.Status(number), 9999);
            member.AddStatus(cannon.CannonStatus, cannon.Duration);
        }
    }

    private void Flame(int tick)
    {
        for (var side = 0; side < 2; ++side)
        {
            var helper = fans[tick % 3 * 2 + side]!;
            var heading = MathF.PI - state.Flames.Angle(tick) + side * MathF.PI;
            helper.SetPosition(new Placement(boss.Position, MathF.IEEERemainder(heading, MathF.Tau)));
            helper.Cast(tick == 0 ? TopActions.FirstFlame : TopActions.RotatingFlame);
        }
    }

    private void Drop(int tick)
    {
        foreach (var member in world.Party.ActiveMembers())
        {
            var slot = (int)((ISimPartyMember)member).Role;
            puddles[tick % 2 * 8 + slot]!.Cast(TopActions.BallisticImpact, member.Position);
        }
    }

    private void Resolve(TopMissileWave wave)
    {
        var missiles = state.Missiles.Pair(wave.MissileNumber);
        var cannons = state.Missiles.Pair(wave.CannonNumber);
        for (var side = 0; side < 2; ++side)
        {
            var missile = world.Party.Get(side == 0 ? missiles.First : missiles.Second);
            var stack = world.Party.Get(side == 0 ? cannons.First : cannons.Second);
            if (missile == null || !missile.IsAlive() || stack == null || !stack.IsAlive())
            {
                world.Fail($"全能之主第 {wave.Index + 1} 轮点名对象缺失。");
                continue;
            }
            missile.RemoveStatus(TopOrdinals.Status(wave.MissileNumber));
            shots[side]!.Cast(TopActions.GuidedMissile, missile);
            shots[2 + side]!.SetPosition(boss.Position);
            shots[2 + side]!.Cast(TopActions.CondensedCannon, stack);
        }
    }

    private void Mark(int first)
    {
        foreach (var role in state.CannonTargets.Skip(first).Take(3))
            if (world.Party.Get(role) is { } member && member.IsAlive())
                member.AttachLockonVfx(LockonId.WaveCannonKyrios);
    }

    private void Spread(int first)
    {
        for (var i = 0; i < 3; ++i)
        {
            var target = world.Party.Get(state.CannonTargets[first + i]);
            if (target == null || !target.IsAlive())
            {
                world.Fail("波动炮P点名对象缺失。");
                continue;
            }
            shots[2 + i]!.SetPosition(boss.Position);
            shots[2 + i]!.Cast(TopActions.CannonSpread, target);
        }
    }

    private void Diffuse()
    {
        var farthest = world.Party.Find.FarestN(boss.Position, 2);
        var action = world.Numbers is TopEncounterNumbers { ConfirmsIncomingDamage: true }
            ? TopActions.NumericalDiffuseCannon : TopActions.DiffuseCannon;
        for (var i = 0; i < farthest.Count; ++i)
        {
            shots[i]!.SetPosition(boss.Position);
            shots[i]!.Cast(action, farthest[i]);
        }
    }

    private static void Despawn(SimEnemy?[] pool)
    {
        for (var i = 0; i < pool.Length; ++i)
        {
            pool[i]?.Despawn();
            pool[i] = null;
        }
    }

    internal void Retire()
    {
        world.Party.ClearOwnedMarks(this);
        Despawn(puddles);
        Despawn(fans);
        Despawn(shots);
    }
}
