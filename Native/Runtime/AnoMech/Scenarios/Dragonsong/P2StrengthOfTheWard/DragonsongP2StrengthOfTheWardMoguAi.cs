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
    private static readonly string[] StackHints = ["在托尔丹脚下靠左分摊，随后进左上塔。", "在托尔丹脚下居中分摊，随后进正上塔。", "在托尔丹脚下靠右分摊，随后进右上塔。"];

    private DragonsongP2StrengthOfTheWardState state = null!;

    public void Run(DragonsongP2StrengthOfTheWardState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        var mercyLockedAt = world.Events.Elapsed + MercyConesAt;
        var secondHalfTowerAt = world.Events.Elapsed + DragonsRageAt + .07f;
        var takeLinesUntil = world.Events.Elapsed + BashTethersAt + .75f;
        world.Teaching.Explain(35f, 4.4f, "大地震 · 阿斯卡隆之仁·隐秘", "穿进内圈集合诱导扇形，读条结束立刻横向穿出。",
            _ => world.Events.Elapsed < mercyLockedAt ? "随大地震穿进安全点内圈集合，集中诱导隐秘扇形。" : "隐秘扇形方向已锁定，立刻横向走出扇形。",
            role => world.Events.Elapsed < mercyLockedAt ? MercyBaitSpot(role) : MercyDodgeSpot(role));
        world.Teaching.Explain(ThordanEdgeAt, TowersAt - ThordanEdgeAt, "苍穹骑士团 · 跳跃与冲锋", "以托尔丹为正北，双坦各接一条冲锋线。",
            role => role.IsTank() ? role == PartyRole.MainTank ? "截左骑士的线，带到人群右侧贴边分摊。" : "截右骑士的线，带到人群左侧贴边分摊。" :
                LeaperIndex(role) is var leap and >= 0 ? LeapHints[leap] : StackHints[StackIndex(role)],
            role => world.Events.Elapsed >= secondHalfTowerAt ? TowerSpot(role)
                : world.Events.Elapsed < takeLinesUntil ? InterceptSpot(role) : SecondHalfSpot(role));

        ai.Move(0f, () => ByRole(OpeningMercyBaitSpot), arrivalTime: 2.8f);
        ai.Move(3.1f, () => ByRole(OpeningMercyDodgeSpot), jitter: 0.2f, arrivalTime: 4.4f);
        ai.Move(4.7f, () => Single(PartyRole.MainTank, new Vector3(0, 0, -3)), arrivalTime: 6.0f);

        ai.Move(KnightsLandAt, () => ByRole(GapSpot), jitter: 0, sprint: true, casterArrivalTime: SpiralThrustAt - .6f);
        ai.Move(SpiralThrustAt + .25f, () => ByRole(OuterMercyBaitWaitingSpot), jitter: 0, precise: true);
        ai.Move(35.0f, () => ByRole(HealerMercyBaitSpot), jitter: 0, precise: true);
        ai.Move(36.85f, () => ByRole(MercyBaitSpot), jitter: 0, precise: true);
        ai.Move(MercyConesAt + .05f, () => ByRole(MercyDodgeSpot), jitter: 0, precise: true);

        ai.Move(ThordanEdgeAt + .05f, () => ByRole(InterceptSpot), jitter: 0, sprint: true, precise: true);
        world.Events.Add(BashTethersAt + .05f, () =>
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
        ai.Move(BashTethersAt + .75f, () => ByRole(role => role.IsTank() ? SecondHalfSpot(role) : null),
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

    private static Vector3? OpeningMercyBaitSpot(PartyRole role)
        => role == PartyRole.MainTank ? new Vector3(0, 0, -3) : new Vector3(0, 0, 3);

    private static Vector3? OpeningMercyDodgeSpot(PartyRole role)
        => role == PartyRole.MainTank ? new Vector3(5, 0, -3) : new Vector3((int)role % 2 == 0 ? -6 : 6, 0, 4);

    private static (bool Mt, int Index) GroupOf(PartyRole role)
        => Array.IndexOf(MtGroup, role) is var i and >= 0 ? (true, i) : (false, Array.IndexOf(StGroup, role));

    private float GapBearing(PartyRole role) => GroupOf(role).Mt ? state.MtGapBearing : state.StGapBearing;

    private Vector3? GapSpot(PartyRole role)
    {
        var g = GapBearing(role);
        return GroupOf(role).Index switch
        {
            0 => Bearing(g, 19.5f),
            1 => Bearing(g, 13f),
            2 => Bearing(g - 17f, 19.5f),
            _ => Bearing(g + 17f, 19.5f),
        };
    }

    private Vector3? OuterMercyBaitWaitingSpot(PartyRole role)
        => GroupOf(role).Index != 1 ? Bearing(GapBearing(role), 18.6f) : null;

    private Vector3? HealerMercyBaitSpot(PartyRole role)
        => GroupOf(role).Index == 1 ? MercyBaitSpot(role) : null;

    private Vector3? MercyBaitSpot(PartyRole role)
        => Bearing(GapBearing(role), 10.5f);

    private Vector3? MercyDodgeSpot(PartyRole role)
        => Bearing(GapBearing(role) + (GroupOf(role).Index % 2 == 0 ? -26f : 26f), 9.5f);

    private Vector3? InterceptSpot(PartyRole role)
        => role.IsTank() ? Vector3.Lerp(state.KnightSpot(role == PartyRole.MainTank), Bearing(state.ThordanBearing, 19f), .25f)
            : SecondHalfSpot(role);

    private Vector3? SecondHalfSpot(PartyRole role)
    {
        var t = state.ThordanBearing;
        if (role == PartyRole.MainTank) return Bearing(t + 18f, 20.5f);
        if (role == PartyRole.OffTank) return Bearing(t - 18f, 20.5f);
        var leap = LeaperIndex(role);
        // Fan toward the three northern towers while still inside every possible
        // Rage circle and outside the two 8y-wide crossing charges.
        return leap >= 0 ? Bearing(t + new[] { -100f, 180f, 100f }[leap], 19.5f)
            : Bearing(t, 19.25f) + Bearing(t + 90f, (StackIndex(role) - 1) * 1.1f);
    }

    private Vector3? TowerSpot(PartyRole role)
    {
        if (role is PartyRole.MainTank or PartyRole.OffTank) return null;
        var t = state.ThordanBearing;
        var leap = LeaperIndex(role);
        if (leap >= 0) return Bearing(t + new[] { 270f, 180f, 90f }[leap], DragonsongP2StrengthOfTheWardScenario.TowerRadius);
        return Bearing(t + new[] { 315f, 0f, 45f }[StackIndex(role)], DragonsongP2StrengthOfTheWardScenario.TowerRadius);
    }

    private int LeaperIndex(PartyRole role) => state.Leapers.OrderBy(r => r).ToList().IndexOf(role);
    private int StackIndex(PartyRole role) => Enum.GetValues<PartyRole>().Count(r => r < role && !r.IsTank() && !state.Leapers.Contains(r));

    private static Vector3 Behind(PartyRole role) => new((int)role % 2 == 0 ? -2 : 2, 0, 4);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();

    private static IAiMove Single(PartyRole role, Vector3 at) => AiMove.Single(role, new Vector2(at.X, at.Z));
}
