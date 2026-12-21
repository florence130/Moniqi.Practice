using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P4DarklitDragonsong.FruP4DarklitDragonsongState;

namespace AnoMech.Scenarios.Fru.P4DarklitDragonsong;

public sealed class FruP4DarklitDragonsongAi(bool playerBaitsSomberDance) : IScenarioAi<FruP4DarklitDragonsongState>
{
    public string Name => playerBaitsSomberDance ? "国服 · 翻花绳（玩家坦克引导真夜舞踏）" : "国服 · 翻花绳";
    public string Group => "CN";

    private const float S = 1f / 2.358f;

    private FruP4DarklitDragonsongState state = null!;
    private SimWorld world = null!;
    private PartyRole[] swapped = [];
    private PartyRole somberTank;
    private bool baitEast;

    public void Run(FruP4DarklitDragonsongState stateParam, SimWorld worldParam)
        => Run(stateParam, worldParam, encounterOpening: false);

    internal void Run(FruP4DarklitDragonsongState stateParam, SimWorld worldParam, bool encounterOpening)
    {
        state = stateParam;
        world = worldParam;
        var initial = Rectangles(state);
        swapped = FlipChainsAndWater(state, initial);
        somberTank = ChooseSomberTank();
        var ai = new AiManager(world);
        world.Teaching.Explain(14.5f, ChainsAt - 14.5f, "光与暗的龙诗 · 双横排", "北排 MT ST H1 H2，南排 D1 D2 D3 D4。", role =>
            $"你在{(role.IsDps() ? "南" : "北")}排从西数第 {(int)role % 4 + 1} 位。");
        world.Teaching.Explain(ChainsAt, 11.2f, "光与暗的龙诗 · 翻花绳", "蝴蝶结不换，矩形左列换，沙漏右上和左下换。", role =>
        {
            var index = Index(role);
            var half = North(role) ? "北" : "南";
            var side = index % 4 is 0 or 3 ? "左" : "右";
            if (index < 4)
            {
                string shape = initial[0] != swapped[0] ? "矩形，左列上下换" :
                    initial[1] != swapped[1] ? "沙漏，右上左下换" : "蝴蝶结，有线位不换";
                string swap = initial[index] == role ? "你留原位" : $"你与 {SeatName(initial[index])} 换位";
                return $"有线是{shape}。{swap}，踩{half}塔{side}侧。";
            }
            string balance = initial[index] != role ? $"两水同侧，你与同列的 {SeatName(initial[index])} 换位，让南北各一水" :
                Array.IndexOf(initial, state.FreeWater) != Index(state.FreeWater) ? "两水同侧，由带水的无线列换位，你留原位" : "南北各一水，无需换位";
            return $"无线，{balance}。在{half}半场{side}侧靠中引扇形。";
        });
        world.Teaching.Explain(33.1f, 2.55f, "光与暗的龙诗 · 碎灵一击", "两塔散开，无线向外。", role =>
            $"向{(North(role) ? "北" : "南")}{(Index(role) % 4 is 0 or 3 ? "偏西" : "偏东")}散开，避开北侧水晶。");
        world.Teaching.Explain(35.65f, 4.5f, "光与暗的龙诗 · 黑暗之水", "两组各一人带水。", role =>
            (state.Waters.Contains(role) ? "你带水，" : "你参加分摊，") +
            $"{(state.EastWing ? "东" : "西")}侧有翼击，随{(North(role) ? "北" : "南")}组去{(state.EastWing ? "西" : "东")}侧四人分摊。");
        world.Teaching.Explain(40.55f, 6.5f, "光与暗的龙诗 · 真夜舞踏", "先点最远，再点最近，两跳都有范围伤害。", role =>
            role == somberTank
                ? $"去{(baitEast ? "东" : "西")}侧场边引最远，第一跳后贴到首领外侧引最近，提前安排无敌。"
                : $"随{(North(role) ? "北" : "南")}组靠中线，避开 {SeatName(somberTank)} 的两次范围死刑。");
        world.Teaching.Explain(50.15f, 10.9f, "死亡轮回 · 四四分摊", "本轮两边各四人，时间结晶后再用一七分摊。", role =>
            FruPositioning.AkhMornLightParty(role).X < 0 ? "西侧与 MT、H1、D1、D3 一组。" : "东侧与 ST、H2、D2、D4 一组。");
        if (encounterOpening)
            ai.Move(6.65f, () => ByRole(_ => Vector3.Zero), jitter: 0f);
        else
        {
            ai.Move(2f, () => ByRole(Middle), arrivalTime: 6.6f);
            ai.Move(6.65f, () => ByRole(OpeningSpread), arrivalTime: 8.8f);
        }
        ai.Move(14.5f, () => ByRole(Lineup), arrivalTime: ChainsAt, jitter: 0, precise: true,
            castWindowEnd: member => encounterOpening && FruPositioning.CanTimeRecordedCast(world, member) ? ChainsAt : null);
        ai.Move(ChainsAt + .05f, () => ByRole(role => Bowtie(role, initial)), jitter: 0, precise: true);
        ai.Move(24.2f, () => ByRole(role => Bowtie(role, swapped)), jitter: 0, precise: true);
        ai.Move(33.1f, () => ByRole(SpiritTakerSpread), arrivalTime: 35.6f, jitter: 0, precise: true);
        ai.Move(35.65f, () => ByRole(WaterStack), arrivalTime: 40f);
        world.Events.Add(40.5f, BaitSomberDanceAwayFromOracle);
        ai.Move(40.6f, () => ByRole(role => role == somberTank ? FromSim(0, baitEast ? 43 : -43) : null), arrivalTime: 43.8f);
        ai.Move(42.4f, () => ByRole(role => role == somberTank ? null : DanceParty(role)), arrivalTime: 43.8f);
        ai.Move(45f, () => ByRole(role => role == somberTank ? JustPastOracleFromCenter() : null), jitter: 0f, arrivalTime: 47f);
        ai.Move(50.15f, () => ByRole(AkhMorn), arrivalTime: 57.7f);
    }

    internal void RegroupScholarAfterSomberDance(Vector3 oraclePosition)
    {
        if (world.Party.Get(PartyRole.ShieldHealer)?.Proxy?.ClassJob != 28) return;
        // 6MaK1w4hXbt3cZvQ/6, packets 49004 and 49025: Art of War II hit both originals
        // from 1.1 to 1.5y off center on the Oracle's side after the nearest-tank snapshot.
        const float offset = 1.25f;
        var spot = oraclePosition.LengthSquared() > offset * offset ? Vector3.Normalize(oraclePosition) * offset : oraclePosition;
        new FruPositioning(world).Move(_ => spot, role => role == PartyRole.ShieldHealer);
    }

    internal static PartyRole[] Rectangles(FruP4DarklitDragonsongState state)
    {
        var chained = Enumerable.Range(0, 4).Select(i => state.ChainLink(i).Item1).Order().ToArray();
        var free = Enum.GetValues<PartyRole>().Except(chained).ToArray();
        return [chained[0], chained[1], chained[3], chained[2], free[0], free[1], free[3], free[2]];
    }

    internal static PartyRole[] FlipChainsAndWater(FruP4DarklitDragonsongState state, PartyRole[] initial)
    {
        var after = initial.ToArray();
        bool Linked(PartyRole a, PartyRole b) => Enumerable.Range(0, 4).Any(i =>
            state.ChainLink(i) == (a, b) || state.ChainLink(i) == (b, a));
        if (Linked(initial[0], initial[1]))
        {
            int upper = Linked(initial[0], initial[3]) ? 0 : 1;
            (after[upper], after[3]) = (after[3], after[upper]);
        }
        var water = Array.IndexOf(after, state.FreeWater);
        if ((Array.IndexOf(after, state.TetherWater) < 2) == (water < 6))
            (after[water], after[11 - water]) = (after[11 - water], after[water]);
        return after;
    }

    private PartyRole ChooseSomberTank()
    {
        var player = world.Party.PlayerRole;
        if (playerBaitsSomberDance && player.IsTank()) return player;
        return PartyRole.MainTank;
    }

    private Vector3 OraclePosition()
        => world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.OracleP4)?.Position ?? Vector3.Zero;

    private Vector3 JustPastOracleFromCenter()
    {
        var oracle = OraclePosition();
        return oracle.LengthSquared() > 0.01f ? oracle + Vector3.Normalize(oracle) * 2f : oracle;
    }

    private void BaitSomberDanceAwayFromOracle()
    {
        var x = OraclePosition().X;
        baitEast = x < -4f * S || MathF.Abs(x) < 4f * S && state.EastWing;
    }

    private static Vector3 FromSim(float north, float east) => new(east * S, 0, -north * S);

    private static Vector3 Quadrant(int index, float north, float east)
        => FromSim(index % 4 < 2 ? north : -north, index % 4 is 1 or 2 ? east : -east);

    private int Index(PartyRole role) => Array.IndexOf(swapped, role);
    private bool North(PartyRole role) => Index(role) % 4 < 2;

    private static Vector3? Middle(PartyRole role) => FromSim((int)role % 2 * 0.3f, (int)role * 0.08f);

    private static Vector3? OpeningSpread(PartyRole role) => role switch
    {
        PartyRole.MainTank => FromSim(16.4f, 10.1f),
        PartyRole.OffTank => FromSim(10.1f, 16.4f),
        PartyRole.RegenHealer => FromSim(10.1f, -16.4f),
        PartyRole.ShieldHealer => FromSim(16.4f, -10.1f),
        PartyRole.MeleeDpsA => FromSim(-16.4f, 10.1f),
        PartyRole.MeleeDpsB => FromSim(-10.1f, 16.4f),
        PartyRole.PhysRangedDps => FromSim(-10.1f, -16.4f),
        _ => FromSim(-16.4f, -10.1f),
    };

    private static Vector3? Lineup(PartyRole role) => new(((int)role % 4 - 1.5f) * 3.5f, 0, role.IsDps() ? 5 : -3);

    private static Vector3? Bowtie(PartyRole role, PartyRole[] order)
    {
        var index = Array.IndexOf(order, role);
        return index < 4 ? Quadrant(index, 19, 5.2f) : Quadrant(index, 6.7f, 14.6f);
    }

    private Vector3? SpiritTakerSpread(PartyRole role)
    {
        var index = Index(role);
        var side = index % 4 is 0 or 3 ? -1 : 1;
        if (index < 4) return North(role) ? new(side * 5.6f, 0, -6) : new(side * 5f, 0, 10);
        return new(side * 12, 0, North(role) ? -2 : 6);
    }

    private Vector3? WaterStack(PartyRole role)
        => FromSim(North(role) ? 17.3f : -17.3f, state.EastWing ? -15.5f : 15.5f) + Middle(role)!.Value * 0.3f;

    private Vector3? DanceParty(PartyRole role) => FromSim(North(role) ? 15 : -15, 0) + Middle(role)!.Value * 0.3f;

    private static Vector3? AkhMorn(PartyRole role) => FruPositioning.AkhMornLightParty(role);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
