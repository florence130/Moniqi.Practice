using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardState;

namespace AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

public sealed class DragonsongP2StrengthOfTheWardMoguAi : IScenarioAi<DragonsongP2StrengthOfTheWardState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private static readonly PartyRole[] MtGroup = [PartyRole.MainTank, PartyRole.RegenHealer, PartyRole.MeleeDpsA, PartyRole.PhysRangedDps];
    private static readonly PartyRole[] StGroup = [PartyRole.OffTank, PartyRole.ShieldHealer, PartyRole.MeleeDpsB, PartyRole.CasterDps];
    private static readonly string[] LeapHints = ["蓝点去左侧，跳跃后进左塔。", "蓝点去后方，跳跃后进正下塔。", "蓝点去右侧，跳跃后进右塔。"];
    private static readonly float[] LeapOffsets = [-100f, 180f, 100f];
    private static readonly string[] StackHints = ["在托尔丹脚下靠左分摊，随后进左上塔。", "在托尔丹脚下居中分摊，随后进正上塔。", "在托尔丹脚下靠右分摊，随后进右上塔。"];

    private DragonsongP2StrengthOfTheWardState state = null!;
    private PartyRole[] leapOrder = [];
    private PartyRole[] stackOrder = [];
    private const float StackSpacing = 1.1f;
    private const float ObserveLeapAt = ThordanEdgeAt + .02f;
    private const float LeapSpreadAt = 42.8f;
    private const float TakeLineAt = BashTethersAt + .55f;
    private const float CarryLineAt = BashTethersAt + 1.35f;

    public void Run(DragonsongP2StrengthOfTheWardState stateParam, SimWorld world)
    {
        state = stateParam;
        leapOrder = [];
        stackOrder = Enum.GetValues<PartyRole>().Where(r => !r.IsTank() && !state.Leapers.Contains(r)).ToArray();
        var ai = new AiManager(world);
        var spreadAt = world.Events.Elapsed + LeapSpreadAt;
        var mercyLockedAt = world.Events.Elapsed + MercyConesAt;
        var secondHalfTowerAt = world.Events.Elapsed + DragonsRageAt + .07f;
        var takeLinesUntil = world.Events.Elapsed + CarryLineAt;
        world.Teaching.Explain(KnightsLandAt, SpiralThrustAt - KnightsLandAt, "雷枪 · 百雷", "MT 组找 4、D、3、C 半场，ST 组找 A、1、B、2 半场。",
            role => "在安全区面向场中，" + (GroupOf(role).Index switch
            {
                0 => "坦克贴外侧居中。", 1 => "治疗站内侧居中。",
                2 => "D1、D2 站左侧。", _ => "D3、D4 站右侧。"
            }), GapSpot);
        var start = world.Events.Elapsed;
        world.Teaching.Explain(SpiralThrustAt, 39.4f - SpiralThrustAt, "大地震 · 阿斯卡隆之仁·隐秘", "看骑士脚下的震源，跟着震波进圈，诱导扇形。",
            role => world.Events.Elapsed >= mercyLockedAt ? "隐秘扇形方向已锁定，立刻横向走出扇形。" :
                world.Events.Elapsed < start + EnterAt(role) ? "在安全区等震波经过，再向场中移动。" : "沿安全区中线集合，集中诱导隐秘扇形。",
            role => world.Events.Elapsed >= mercyLockedAt ? MercyDodgeSpot(role) :
                world.Events.Elapsed < start + EnterAt(role) ? ImpactWaitSpot(role) : MercyBaitSpot(role));
        world.Teaching.Explain(ObserveLeapAt, TowersAt - ObserveLeapAt, "苍穹骑士团 · 跳跃与冲锋", "以托尔丹为正北，双坦各接一条冲锋线。",
            role => role.IsTank() ? role == PartyRole.MainTank ? "截左骑士的线，带到人群右侧贴边分摊。" : "截右骑士的线，带到人群左侧贴边分摊。" :
                !state.Leapers.Contains(role) ? StackHints[StackIndex(role)] :
                world.Events.Elapsed < spreadAt || leapOrder.Length == 0 ? "蓝标先往下走，左、下、右各站一人，先到先得。" : LeapHints[LeaperIndex(role)],
            role => world.Events.Elapsed >= secondHalfTowerAt ? TowerSpot(role)
                : world.Events.Elapsed < spreadAt && state.Leapers.Contains(role) ? LeapApproach(role)
                : world.Events.Elapsed < takeLinesUntil ? InterceptSpot(role) : SecondHalfSpot(role));

        PartyRole Holder()
        {
            var boss = world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordan);
            return boss != null && DragonsongFight.Of(world)?.ResolveHolder(world, boss, world.Party.Get(PartyRole.MainTank))
                is ISimPartyMember seat ? seat.Role : PartyRole.MainTank;
        }
        Vector3? OpeningMercyBaitSpot(PartyRole role) => OpeningSpot(role, Holder());
        Vector3? OpeningMercyDodgeSpot(PartyRole role)
            => role == Holder() ? new Vector3(5, 0, -3) : new Vector3((int)role % 2 == 0 ? -6 : 6, 0, 4);
        ai.Move(0f, () => ByRole(OpeningMercyBaitSpot), arrivalTime: 2.8f);
        ai.Move(3.1f, () => ByRole(OpeningMercyDodgeSpot), jitter: 0.2f, arrivalTime: 4.4f);
        ai.Move(4.7f, () => ByRole(role => role == Holder() ? OpeningMercyBaitSpot(role) :
            DragonsongFight.Of(world) is { SourceOwnsActions: true } && world.Party.Get(role) is { } actor &&
            MeleeApproach.CloseRange(actor) ? OpeningMercyBaitSpot(role) : null), arrivalTime: 6.0f);

        ai.Move(KnightsLandAt, () => ByRole(GapSpot), jitter: 0, sprint: true, precise: true, casterArrivalTime: SpiralThrustAt - .6f);
        ai.Move(SpiralThrustAt + .05f, () => ByRole(ImpactWaitSpot), jitter: 0, precise: true);
        foreach (var wave in new[] { 1, 2 })
            ai.Move(HeavyImpactAt(wave) + .05f, () => ByRole(role => EntryWave(role) == wave ? MercyBaitSpot(role) : null),
                jitter: 0, precise: true);
        ai.Move(MercyConesAt + .05f, () => ByRole(MercyDodgeSpot), jitter: 0, precise: true);

        ScheduleLeapPositions(world, ai);
        ScheduleStackLine(world, ai);
        world.Events.Add(TakeLineAt, () =>
        {
            foreach (var beam in world.Children.OfType<SimTether>().Where(t =>
                t.IsActive && t.TetherId == TetherId.HolyShieldBash && t.A is SimEnemy))
            {
                var knight = ((SimEnemy)beam.A!).BNpcBaseId;
                if (knight is not (BNpcBaseId.SerJanlenoux or BNpcBaseId.SerAdelphel)) continue;
                var role = knight == BNpcBaseId.SerJanlenoux ? PartyRole.MainTank : PartyRole.OffTank;
                if (world.Party.Get(role) is { } tank && tank.IsAlive() && world.Party.IsBotDriven(tank) && beam.B != tank)
                    tank.Intercept(beam);
            }
        });
        ai.Move(CarryLineAt, () => ByRole(role => role.IsTank() ? SecondHalfSpot(role) : null),
            jitter: 0, sprint: true, precise: true);
        ai.Move(DragonsRageAt + .07f, () => ByRole(TowerSpot), jitter: 0, precise: true);

        static Vector3 TankSpot(PartyRole role) => role == PartyRole.MainTank ? new(0, 0, -3) : new(-4, 0, -1);
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true })
        {
            ai.Move(TowersAt + .2f, () => ByRole(role => role.IsTank() ? null : Behind(role)), casterArrivalTime: 61f);
            world.Events.Add(BashAt, () => ai.Move(DragonsongP2StrengthOfTheWardScenario.LastBladedanceHitAfterBash + .15f,
                () => ByRole(role => role.IsTank() ? TankSpot(role) : null), sprint: true));
        }
        else
            ai.Move(55f, () => ByRole(role => role.IsTank() ? TankSpot(role) : Behind(role)), casterArrivalTime: 61f);
        foreach (var at in new[] { 71.4f, 73.3f })
            ai.Move(at, () => ByRole(role => role.IsTank() ? role == (DragonsongFight.Of(world)?.HeelMightHolder ?? PartyRole.OffTank)
                ? new Vector3(0, 0, -3) : new Vector3(4, 0, -1) : null), arrivalTime: 74.0f);
    }

    internal static Vector3 OpeningSpot(PartyRole role, PartyRole holder)
        => new(0, 0, role == holder ? -3 : 3);

    private static (bool Mt, int Index) GroupOf(PartyRole role)
        => Array.IndexOf(MtGroup, role) is var i and >= 0 ? (true, i) : (false, Array.IndexOf(StGroup, role));

    private float GapBearing(PartyRole role) => GroupOf(role).Mt ? state.MtGapBearing : state.StGapBearing;

    private Vector3? GapSpot(PartyRole role)
    {
        var g = GapBearing(role);
        return GroupOf(role).Index switch
        {
            0 => Bearing(g, 19.5f),
            1 => Bearing(g, 13.75f),
            2 => Bearing(g + 17f, 19.5f),
            _ => Bearing(g - 17f, 19.5f),
        };
    }

    private float ImpactProjection(PartyRole role) => Vector3.Dot(state.ImpactOrigin, Bearing(GapBearing(role), 1));

    private int EntryWave(PartyRole role) => ImpactProjection(role) switch { > 6 => 0, < -1 => 2, _ => 1 };

    private float EnterAt(PartyRole role) => HeavyImpactAt(EntryWave(role)) + .05f;

    private Vector3? ImpactWaitSpot(PartyRole role) => ImpactProjection(role) switch
    {
        > 6 => MercyBaitSpot(role),
        > 1 => Bearing(GapBearing(role), 18.6f),
        _ => Bearing(GapBearing(role), 14.5f),
    };

    private Vector3? MercyBaitSpot(PartyRole role)
        => Bearing(GapBearing(role), MathF.Abs(ImpactProjection(role)) < 1 ? 8.75f : 10.5f);

    private Vector3? MercyDodgeSpot(PartyRole role)
        => Bearing(GapBearing(role) + (GroupOf(role).Index % 2 == 0 ? -26f : 26f), 9.5f);

    private void ScheduleLeapPositions(SimWorld world, AiManager ai)
    {
        var claimed = new HashSet<PartyRole>();
        PartyRole[] LeftToRight() => state.Leapers
            .OrderBy(role => Vector3.Dot(world.Party.Get(role)?.Position ?? Vector3.Zero, Bearing(state.ThordanBearing + 90f, 1)))
            .ThenBy(role => role).ToArray();
        PartyRole[] original = [];
        world.Events.Add(ObserveLeapAt, () =>
        {
            original = LeftToRight();
            leapOrder = original.ToArray();
        });
        ai.Move(ThordanEdgeAt + .05f, () => ByRole(role =>
            state.Leapers.Contains(role) ? LeapApproach(role) : InterceptSpot(role)), jitter: 0, sprint: true, precise: true);

        for (var at = ThordanEdgeAt + .2f; at < BashTethersAt; at += .15f)
        {
            var redirect = at >= LeapSpreadAt;
            world.Events.Add(at, () =>
            {
                if (claimed.Count == 3 || leapOrder.Length != 3) return;
                var changed = false;
                for (var lane = 0; lane < 3; lane++)
                {
                    if (claimed.Contains(leapOrder[lane])) continue;
                    var spot = LeapSpot(lane);
                    var first = state.Leapers.Where(role => !claimed.Contains(role) && world.Party.Get(role) is { } actor &&
                            actor.IsAlive() && !world.Party.IsBotDriven(actor) && Vector3.DistanceSquared(actor.Position, spot) < 9f * 9f)
                        .OrderBy(role => Vector3.DistanceSquared(world.Party.Get(role)!.Position, spot)).ThenBy(role => role)
                        .Select(role => (PartyRole?)role).FirstOrDefault();
                    if (first is not { } owner) continue;
                    var oldLane = LeaperIndex(owner);
                    changed |= oldLane != lane;
                    (leapOrder[lane], leapOrder[oldLane]) = (owner, leapOrder[lane]);
                    claimed.Add(owner);
                }
                if (!changed) return;
                var free = new Queue<PartyRole>(original.Where(r => !claimed.Contains(r)));
                for (var i = 0; i < leapOrder.Length; i++)
                    if (!claimed.Contains(leapOrder[i])) leapOrder[i] = free.Dequeue();
                if (redirect) ai.Move(0, () => ByRole(role => state.Leapers.Contains(role) ? SecondHalfSpot(role) : null),
                    jitter: 0, sprint: true, precise: true);
            });
        }
        ai.Move(LeapSpreadAt, () => ByRole(role => state.Leapers.Contains(role) ? SecondHalfSpot(role) : null),
            jitter: 0, sprint: true, precise: true);
    }

    private Vector3? LeapApproach(PartyRole role) => leapOrder.Length == 0 ? null :
        Bearing(state.ThordanBearing + 180f, 5f) + Bearing(state.ThordanBearing + 90f, (LeaperIndex(role) - 1) * 5f);

    private Vector3 LeapSpot(int lane) => Bearing(state.ThordanBearing + LeapOffsets[lane], 19.5f);

    private void ScheduleStackLine(SimWorld world, AiManager ai)
    {
        var defaults = stackOrder;
        var north = Bearing(state.ThordanBearing, 1);
        var right = Bearing(state.ThordanBearing + 90f, 1);
        var lineup = new Dictionary<PartyRole, float>();
        void Observe()
        {
            var changed = false;
            foreach (var role in defaults)
            {
                if (world.Party.Get(role) is not { } actor || !actor.IsAlive() || world.Party.IsBotDriven(actor)) continue;
                var lateral = Vector3.Dot(actor.Position, right);
                if (Vector3.Dot(actor.Position, north) < 17.5f || MathF.Abs(lateral) > 4f) continue;
                // The group closes ranks for Rage. Keep the side shown before everyone stacked.
                if (lineup.TryGetValue(role, out var previous) &&
                    (MathF.Abs(lateral) < StackSpacing / 2 || MathF.Abs(lateral - previous) < .1f)) continue;
                lineup[role] = lateral;
                changed = true;
            }
            if (!changed) return;
            var free = new List<int> { 0, 1, 2 };
            var next = new PartyRole[3];
            foreach (var (role, offset) in lineup.OrderByDescending(p => MathF.Abs(p.Value)))
            {
                var lane = free.MinBy(i => MathF.Abs((i - 1) * StackSpacing - offset));
                next[lane] = role;
                free.Remove(lane);
            }
            var remaining = defaults.Where(r => !lineup.ContainsKey(r)).ToArray();
            for (var i = 0; i < free.Count; i++) next[free[i]] = remaining[i];
            if (next.SequenceEqual(stackOrder)) return;
            stackOrder = next;
            ai.Move(0, () => ByRole(role => stackOrder.Contains(role) ? SecondHalfSpot(role) : null),
                jitter: 0, precise: true);
        }
        for (var at = BashTethersAt + .8f; at < LeapAt - 1f; at += .15f)
            world.Events.Add(at, Observe);
    }

    private Vector3? InterceptSpot(PartyRole role)
    {
        if (!role.IsTank()) return SecondHalfSpot(role);
        var left = role == PartyRole.MainTank;
        var onLine = Vector3.Lerp(state.KnightSpot(left), Bearing(state.ThordanBearing, 19f), .35f);
        return onLine + Bearing(state.ThordanBearing + (left ? -90f : 90f), 2f);
    }

    private Vector3? SecondHalfSpot(PartyRole role)
    {
        if (leapOrder.Length == 0) return null;
        var t = state.ThordanBearing;
        if (role == PartyRole.MainTank) return Bearing(t + 18f, 20.5f);
        if (role == PartyRole.OffTank) return Bearing(t - 18f, 20.5f);
        var leap = LeaperIndex(role);
        // Fan toward the three northern towers while still inside every possible
        // Rage circle and outside the two 8y-wide crossing charges.
        return leap >= 0 ? LeapSpot(leap)
            : Bearing(t, 19.25f) + Bearing(t + 90f, (StackIndex(role) - 1) * StackSpacing);
    }

    private Vector3? TowerSpot(PartyRole role)
    {
        if (role.IsTank() || leapOrder.Length == 0) return null;
        var t = state.ThordanBearing;
        var leap = LeaperIndex(role);
        if (leap >= 0) return Bearing(t + new[] { 270f, 180f, 90f }[leap], DragonsongP2StrengthOfTheWardScenario.TowerRadius);
        return Bearing(t + new[] { 315f, 0f, 45f }[StackIndex(role)], DragonsongP2StrengthOfTheWardScenario.TowerRadius);
    }

    private int LeaperIndex(PartyRole role) => Array.IndexOf(leapOrder, role);
    private int StackIndex(PartyRole role) => Array.IndexOf(stackOrder, role);

    private static Vector3 Behind(PartyRole role) => new((int)role % 2 == 0 ? -2 : 2, 0, 4);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();

    private static IAiMove Single(PartyRole role, Vector3 at) => AiMove.Single(role, new Vector2(at.X, at.Z));
}
