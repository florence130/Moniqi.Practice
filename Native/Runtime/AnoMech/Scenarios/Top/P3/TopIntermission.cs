using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P2PartySynergy;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P3;

internal enum SniperTarget { Partner, Spread, Stack }

internal sealed class TopIntermissionState(Rng rng)
{
    private readonly IReadOnlyList<PartyRole> order = rng.Shuffle(Enum.GetValues<PartyRole>());
    internal SniperTarget Assignment(PartyRole seat) =>
        order.Take(4).Contains(seat) ? SniperTarget.Spread :
        order.Skip(4).Take(2).Contains(seat) ? SniperTarget.Stack : SniperTarget.Partner;
}

// All times use the last twin's HP floor as zero. Each emitter owns a real
// area query. A party sign never enters the damage calculation.
internal sealed class TopIntermission(SimWorld world, TopTwinDeparture departure)
{
    private readonly float startedAt = world.Events.Elapsed;
    internal float Elapsed => world.Events.Elapsed - startedAt;
    internal const float AssignAt = 9.34f;
    internal const float MusicAt = 12.38f;
    internal const float AppearanceAt = 15.51f;
    internal const float SnipersAt = 28.47f;
    internal const float PoolEndsAt = 31.5f;
    internal const float ReturnAt = 33.1f;
    internal TopIntermissionState State { get; } = new(world.Rng);
    private readonly SimEnemy?[] arms = new SimEnemy?[6];
    private readonly Dictionary<PartyRole, SimEnemy> shots = [];
    private readonly List<SimEnemy> actors = [];
    internal bool Owns(SimEnemy actor) => actors.Contains(actor);
    private SimEventObject? pool;
    private bool marked;

    internal void Schedule(bool moveParty)
    {
        world.Teaching.Explain(AssignAt + .15f, 3, "狙击式波动炮", "看个人点名",
            role => State.Assignment(role) switch
            {
                SniperTarget.Spread => "你是分散，单独站位",
                SniperTarget.Stack => "你带分摊，找搭档",
                _ => "你没点名，找分摊"
            });
        world.Teaching.Explain(21.3f, 3, "机械臂", "注意冲拳顺序", _ => "躲第一拳，跟进安全区");
        world.Events.Add(6.16f, Spawn);
        world.Events.Add(AssignAt, Assign);
        world.Events.Add(9.43f, Repeater);
        world.Events.Add(12.96f, () => ShowArms(0));
        world.Events.Add(15.41f, () =>
        {
            pool = world.SpawnEventObject(new() { EObjId = EObjId.IntermissionPool,
                Placement = new(Vector3.Zero, 0) });
            if (pool == null) world.Fail("转场中央危险区域生成失败。", freeze: true);
        });
        world.Events.Add(15.5f, () => ShowArms(3));
        world.Events.Add(17.57f, Repeater);
        world.Events.Add(18.46f, () =>
        {
            world.Map.SetPhaseWeather(TopZone.AppearanceWeather, false);
            ApplyFloorEffects(world);
        });
        world.Events.Add(20.47f, () => world.Map.AddEffect(0x04000004, 0x01));
        world.Events.Add(24.49f, () => Blows(0));
        world.Events.Add(27.04f, () => Blows(3));
        world.Events.Add(SnipersAt, () =>
        {
            foreach (var role in shots.Keys.ToArray()) Fire(role, world.Party.Get(role));
        });
        world.Events.Add(30.1f, ClearMarks);
        world.Events.Add(PoolEndsAt, Retire);
        if (moveParty)
        {
            marked = true;
            new TopIntermissionAi().Run(State, world);
        }
    }

    // The low flags return both slots to state four. A snapshot of that
    // resting state alone omits the surrounding effects from the high flags.
    internal static void ApplyFloorEffects(SimWorld world)
    {
        world.Map.AddEffect(0x00020004, 0x0B);
        world.Map.AddEffect(0x00080004, 0x0A);
    }

    private SimEnemy? Add(EnemySpawnConfig config)
    {
        var actor = world.SpawnEnemy(config);
        if (actor == null) world.Fail("转场判定对象生成失败。", freeze: true);
        else actors.Add(actor);
        return actor;
    }

    private SimEnemy? Helper() => Add(new(BNpcBaseId.OmegaHelper, BNpcNameId.OmegaFinal, 1,
        EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper));

    private void Spawn()
    {
        for (var i = 0; i < arms.Length; ++i)
        {
            var right = i is 0 or 3 or 4;
            arms[i] = Add(new(right ? BNpcBaseId.RightArmUnit : BNpcBaseId.LeftArmUnit,
                right ? BNpcNameId.RightArmUnit : BNpcNameId.LeftArmUnit, Level,
                LayoutId: right ? BNpcLayoutId.RightArmUnit : BNpcLayoutId.LeftArmUnit,
                EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilShown));
        }
        foreach (var role in Enum.GetValues<PartyRole>())
            if (State.Assignment(role) != SniperTarget.Partner && Helper() is { } helper)
                shots.Add(role, helper);
    }

    private void Assign()
    {
        world.Map.AddEffect(0x00200010, 0x01);
        foreach (var role in shots.Keys.ToArray())
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive())
            {
                Fire(role, null);
                continue;
            }
            member.AddStatus(State.Assignment(role) == SniperTarget.Spread
                ? StatusId.SniperCannon : StatusId.HighPoweredSniperCannon, 19);
        }
    }

    private void Fire(PartyRole role, SimCharacter? target)
    {
        if (!shots.Remove(role, out var helper)) return;
        if (target == null || !target.IsAlive()) target = world.Party.Find.RandomMember(world.Rng);
        if (target == null) return;
        helper.Cast(State.Assignment(role) == SniperTarget.Spread
            ? TopActions.SniperCannon : TopActions.HighPoweredSniperCannon, target);
    }

    internal void OnStatusLost(StatusLost lost)
    {
        if (lost is { Reason: StatusLossReason.Died, StatusId: StatusId.SniperCannon or StatusId.HighPoweredSniperCannon,
                Holder: ISimPartyMember seat } && ReferenceEquals(world.Party.Get(seat.Role), lost.Holder))
            Fire(seat.Role, null);
    }

    private void Repeater()
    {
        if (Helper() is not { } emitter) return;
        emitter.Cast(TopActions.WaveRepeater[0], Vector3.Zero);
        world.Events.Add(7.1f, () => emitter.Cast(TopActions.WaveRepeater[1]));
        world.Events.Add(9.17f, () => emitter.Cast(TopActions.WaveRepeater[2]));
        world.Events.Add(11.23f, () => emitter.Cast(TopActions.WaveRepeater[3]));
    }

    private void ShowArms(int first)
    {
        // Observed two alternating triples. The first has a single southern fist.
        for (var i = first; i < first + 3; ++i)
        {
            if (arms[i] is not { } arm) continue;
            var angle = (i < 3 ? 1 + i * 2 : (i - 3) * 2) * MathF.PI / 3;
            var point = new Vector3(14 * MathF.Sin(angle), 0, -14 * MathF.Cos(angle));
            arm.SetPosition(new Placement(point, -angle));
            arm.PlayActionTimeline(arm.BNpcBaseId == BNpcBaseId.RightArmUnit
                ? TimelineId.IntermissionArmA : TimelineId.IntermissionArmB);
        }
    }

    private void Blows(int first)
    {
        for (var i = first; i < first + 3; ++i) arms[i]?.Cast(TopActions.ColossalBlow);
    }

    internal void Tick()
    {
        if (pool is not { IsAlive: true }) return;
        foreach (var seat in world.Party.ActiveMembers().ToArray())
            if (seat.Placement().Position2.LengthSquared() <= 36)
                seat.Die(0, "进入了转场中央的持续危险区域。");
    }

    private void ClearMarks()
    {
        if (marked) world.Party.ClearMarks();
        marked = false;
    }

    internal void Retire()
    {
        departure.Retire();
        ClearMarks();
        shots.Clear();
        pool?.Despawn();
        pool = null;
        foreach (var actor in actors) actor.Despawn();
        actors.Clear();
        foreach (var member in world.Party.AllMembers())
        {
            member.RemoveStatus(StatusId.SniperCannon);
            member.RemoveStatus(StatusId.HighPoweredSniperCannon);
        }
    }
}
