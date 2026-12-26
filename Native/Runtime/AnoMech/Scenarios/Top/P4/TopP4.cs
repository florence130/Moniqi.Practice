using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P3;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P4;

// Zero is 31610, when the same Final Omega returns with the shorter HP bar.
internal sealed class TopP4(SimWorld world, SimEnemy boss, bool numerical, Action? onPassed = null)
{
    internal const float RebootAt = 7.2f;
    internal const float Opening = 9.3f;
    internal const float BlueScreen = Opening + 37.61f;
    internal const float CheckAt = BlueScreen + 8;
    internal const float FirstProtean = Opening + 5.59f;
    private static readonly float[] Markers = [2.50f, 12.64f, 22.87f];
    private static readonly float[] Baits = [5.05f, 15.19f, 25.41f];
    internal static float BaitAt(int round) => Opening + Baits[round];
    internal static float StackAt(int round) => BaitAt(round) + 5.5f;
    private readonly float startedAt = world.Events.Elapsed;
    internal float Elapsed => world.Events.Elapsed - startedAt;
    internal bool BelowThreshold => 5UL * boss.Health < boss.MaxHealth;
    internal TopP4State State { get; } = new(world.Rng);
    internal AiManager Movement { get; } = new(world);
    internal bool? Passed { get; private set; }
    private readonly List<SimEnemy> helpers = [];

    internal void Schedule(bool moveParty)
    {
        boss.SetRotation(MathF.PI);
        boss.Cast(new EnemyAction(ActionId.FinalReboot) { Cast = new() { ListSelf = true } }, boss);
        boss.WhenSpawned(() => boss.SetModelState(0x0B));
        boss.AddStatus(StatusId.BeyondLimits, 9999);
        boss.SetTargetable(true);
        for (var i = 0; i < 19; ++i)
        {
            if (TopRun.SpawnHelper(world) is not { } helper)
            {
                world.Fail("P4 波动炮判定对象生成失败。", freeze: true);
                return;
            }
            helpers.Add(helper);
        }
        world.Events.Add(8.09f, () => boss.Cast(new EnemyAction(ActionId.RebootVisual)
            { Cast = new() { ListSelf = true } }, CastTarget.GroundMovement(boss, Vector3.Zero)));
        world.Events.Add(Opening, () => boss.Cast(ActionId.P4Opening));
        for (var i = 0; i < 3; ++i)
        {
            var round = i;
            world.Teaching.Explain(Opening + Markers[round] + .05f, 2, "八方波动炮", "引导第一次直线",
                role => State.Marked(round) is var pair && (role == pair.First || role == pair.Second)
                    ? "你带分摊，先引导直线" : "八方引导直线");
            world.Teaching.Explain(BaitAt(round) + .6f, 3, "回射和分摊", "回射沿首发方向",
                _ => "让开原直线，左右分摊");
            world.Events.Add(Opening + Markers[round], () => MarkOrStack(round, mark: true));
            world.Events.Add(BaitAt(round), Aim);
            world.Events.Add(StackAt(round), () => MarkOrStack(round, mark: false));
        }
        world.Events.Add(Opening + 8, Repeater);
        world.Events.Add(Opening + 20.32f, () => boss.Cast(ActionId.WaveCannonP4Second));
        world.Events.Add(Opening + 25.41f, () => boss.Cast(ActionId.WaveCannonP4Third));
        world.Events.Add(Opening + 25.41f, Repeater);
        world.Events.Add(Opening + 30.51f, () => boss.Cast(ActionId.WaveCannonP4End));
        world.Events.Add(BlueScreen, () => boss.Cast(new EnemyAction(ActionId.BlueScreen)
            { Cast = new() { ListSelf = true } }, boss));
        world.Teaching.Explain(BlueScreen, 3, "蓝屏", "体力检查", _ => "蓝屏，压到百分之二十以下");
        world.Events.Add(CheckAt, ResolveBlueScreen);
        if (moveParty) TopP4Ai.Schedule(State, Movement);
    }

    private void Aim()
    {
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive())
            {
                world.Fail("P4 波动炮点名对象缺失。");
                continue;
            }
            var origin = boss.Placement().Face(member.Position);
            var first = helpers[(int)role];
            var repeat = helpers[8 + (int)role];
            first.SetPosition(origin);
            repeat.SetPosition(origin);
            // Give both native models a transform flush before the rectangular
            // omen is attached. Keep its original end and the snapshot on one ray.
            const float settle = .06f;
            world.Events.Add(settle, () =>
            {
                repeat.SetPosition(origin);
                repeat.Cast(TopActions.WaveCannonP4Repeat with
                {
                    Cast = new() { CastSecondsOverride = 5 - settle, FaceTarget = false, KeepCastHeading = true }
                });
            });
            world.Events.Add(.54f, () =>
            {
                first.SetPosition(origin);
                first.Cast(TopActions.WaveCannonP4Protean);
            });
        }
    }

    private void MarkOrStack(int round, bool mark)
    {
        if (mark) TopP4Ai.MarkStacks(world, State, round);
        else world.Party.ClearOwnedMarks(State);
        var pair = State.Marked(round);
        void Beam(PartyRole role, SimEnemy helper)
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive())
            {
                world.Fail("P4 分摊目标缺失。");
                return;
            }
            helper.SetPosition(boss.Placement().Face(member.Position));
            if (mark) helper.Cast(ActionId.WaveCannonP4Marker, member);
            else helper.Cast(TopActions.WaveCannonP4Stack, member);
        }
        Beam(pair.First, helpers[16]);
        Beam(pair.Second, helpers[17]);
    }

    private void Repeater()
    {
        var helper = helpers[18];
        helper.SetPosition(boss.Position);
        helper.Cast(TopActions.WaveRepeater[0], Vector3.Zero);
        world.Events.Add(7.1f, () => helper.Cast(TopActions.WaveRepeater[1]));
        world.Events.Add(9.16f, () => helper.Cast(TopActions.WaveRepeater[2]));
        world.Events.Add(11.21f, () => helper.Cast(TopActions.WaveRepeater[3]));
    }

    private void ResolveBlueScreen()
    {
        Passed = !numerical || BelowThreshold;
        boss.SetTargetable(false);
        TopHelloWorld.ClearStatuses(world);
        if (!Plugin.Config.SuppressBgm) world.PlayBgm(1);
        world.Events.Add(.09f, () => helpers[18].Cast(Passed.Value ? TopActions.BlueScreen : TopActions.BlueScreenWipe));
        world.Events.Add(1.99f, () => world.Map.AddEffect(0x00080004, 0x14));
        world.Events.Add(2.25f, Retire);
        if (Passed.Value && onPassed != null) world.Events.Add(2.5f, onPassed);
    }

    internal void Retire()
    {
        world.Party.ClearOwnedMarks(State);
        boss.RemoveStatus(StatusId.BeyondLimits);
        foreach (var helper in helpers) helper.Despawn();
        helpers.Clear();
    }
}
