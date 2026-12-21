using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P2LightRampant.FruP2LightRampantState;

namespace AnoMech.Scenarios.Fru.P2LightRampant;

public sealed class FruP2LightRampantAi : IScenarioAi<FruP2LightRampantState>
{
    public string Name => "国服 · 正六芒星，顺时针 30° 起跑";
    public string Group => "CN";

    private const float S = 1f / 2.358f;
    private static readonly string[] TowerNames = ["1（西北）", "C（正南）", "2（东北）", "4（西南）", "A（正北）", "3（东南）"];
    private static readonly string[] ClockNames = ["北", "东", "西", "南", "西南", "东南", "西北", "东北"];

    private FruP2LightRampantState state = null!;
    private SimWorld world = null!;

    public void Run(FruP2LightRampantState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        var ai = new AiManager(world);
        world.Teaching.Explain(3f, 5.75f, "光之失控 · 双横排", "沿目标圈站两排，北排 MT ST H1 H2，南排 D1 D2 D3 D4。", role =>
            $"你在{(role.IsDps() ? "南" : "北")}排从西数第 {(int)role % 4 + 1} 位。先数本排光锤圈，有圈出列，剩四人时最右补到对排最右。");
        world.Teaching.Explain(8.75f, PowerfulLightAt - 8.75f, "光之失控 · 正六芒星",
            "去掉光锤圈并补位后，从西到东，北排踩 1、C、2，南排踩 3、A、4。", Assignment);
        world.Teaching.Explain(PowerfulLightAt, 30.52f - PowerfulLightAt, "光之失控 · 光球", "分摊结束后，沿场边躲两轮光球。", role =>
        {
            var first = state.NorthOrbsFirst ? "正北球先炸，" : "正南球先炸，";
            if (state.NorthGroup(role)) return first + (state.NorthOrbsFirst ? "东北侧先靠东，再靠北。" : "东北侧先靠北，再靠东。");
            return first + (state.NorthOrbsFirst ? "西南侧先靠西，再靠南。" : "西南侧先靠南，再靠西。");
        });
        world.Teaching.Explain(30.52f, 3.33f, "光之失控 · 中央塔", "两层进塔，其他人留在塔外。", role =>
        {
            int stacks = Stacks(role);
            return $"你有 {stacks} 层过量光，" + (stacks == 2 ? "进场中踩塔。" : "只有 2 层进塔，你在塔外等。");
        });
        world.Teaching.Explain(33.85f, 3.3f, "光之失控 · 强放逐", "双人分摊时 DPS 找 T 奶站正点，分散时各站八方。", role =>
            !state.Pairs ? $"八人都有分散圈，去{ClockNames[(int)role]}侧，别与他人重叠。" :
            (role.IsDps() != state.SupportPairs ? "你有分摊点名，" : "搭档有分摊点名，") +
            $"和 {SeatName(BanishPartner(role))} 去{ClockNames[(int)BanishSeat(role)]}侧两人分摊。");
        world.Teaching.Explain(37.15f, 8.8f, "光之失控 · 光之海啸", "八道扇形，减员会有人多吃一道。", role =>
            $"回到{ClockNames[(int)role]}侧八方位，单独引导扇形。");
        ai.Move(3f, () => ByRole(Preposition), jitter: 0, arrivalTime: 8.75f, precise: true);
        ai.Move(9.75f, () => ByRole(role => state.BaitsHammer(role) ? HammerSpot(role, 0) : null), jitter: 0, precise: true);
        ai.Move(10.75f, () => ByRole(role => state.BaitsHammer(role) ? null : Tower(state.Index(role))), jitter: 0, precise: true);
        for (var wave = 0; wave < HammerWaves - 1; wave++)
        {
            var dropped = wave + 1;
            ai.Move(HammerSnapshotAt(wave) + 0.05f, () => ByRole(role => state.BaitsHammer(role) ? HammerSpot(role, dropped) : null),
                jitter: 0f, precise: true);
        }
        ai.Move(HammerSnapshotAt(HammerWaves - 1) + 0.05f, () => ByRole(role => state.BaitsHammer(role) ? GroupSpot(role) : null),
            jitter: 0, precise: true);
        ai.Move(TowerAt + .1f, () => ByRole(LeaveTower), jitter: 0, precise: true);
        ai.Move(HammerAt(HammerWaves - 1) + .1f, () => ByRole(role => state.Index(role) is 0 or 5 ? GroupSpot(role) : null),
            jitter: 0, precise: true, arrivalTime: PowerfulLightAt);
        ai.Move(PowerfulLightAt + 0.05f, () => ByRole(role => OrbSafeSpot(role, first: true)), jitter: 0f, precise: true);
        ai.Move(27.55f, () => ByRole(role => OrbSafeSpot(role, first: false)), jitter: 0f, precise: true);
        ai.Move(30.52f, () => ByRole(role => Stacks(role) == 2 ? Vector3.Zero : MiddleWait(role)), arrivalTime: 33.8f);
        ai.Move(33.85f, () => ByRole(BanishSpot), jitter: 0, arrivalTime: 37.1f, precise: true);
        ai.Move(37.15f, () => ByRole(ClockSpot), arrivalTime: 45.9f);
    }

    private string Assignment(PartyRole role)
    {
        int index = state.Index(role);
        int circles = state.HammerBaiters.Count(r => r.IsDps() == role.IsDps());
        string row = role.IsDps() ? "南排" : "北排";
        string group = state.NorthGroup(role) ? "北偏东" : "南偏西";
        string count = $"{row} {circles} 圈，";
        if (state.BaitsHammer(role))
        {
            string order = circles == 2 ? (index == 6 ? "你是左圈，走北侧" : "你是右圈，走南侧")
                : (index == 6 ? "你是北排唯一的圈" : "你是南排唯一的圈");
            string start = index == 6 ? "A 偏 2" : "C 偏 4";
            return $"{count}{order}。在 {start}（顺时针 30°）起跑，顺时针内圈放四锤，第五锤外引，再去{group}分摊。";
        }

        // Read the settled slots used by Tower(), including the reversed south row.
        bool south = index >= 3;
        string adjust = circles switch
        {
            0 when role.IsDps() != south => "你在最右，跨排补位后",
            0 => $"{SeatName(role.IsDps() ? PartyRole.CasterDps : PartyRole.ShieldHealer)} 跨排补位后",
            1 => "有圈者出列后",
            _ => $"两圈出列、{SeatName(state.Slot(south ? 3 : 2))} 补入后"
        };
        int column = south ? 6 - index : index + 1;
        string wait = index is 0 or 5 ? "靠外等第五锤落地，再" : "";
        return $"{count}{adjust}你在{(south ? "南" : "北")}排从西数第 {column} 位，踩 {TowerNames[index]} 塔。{wait}沿外圈去{group}分摊。";
    }

    private static float HammerSnapshotAt(int wave) => HammerAt(wave) - FruHolyPuddles.SnapshotBeforeHit;

    private int Stacks(PartyRole role) => world.Party.Get(role)?.FindStatus(StatusId.Lightsteeped)?.Stacks ?? 0;

    private static Vector3 FromSim(float north, float east) => new(east * S, 0, -north * S);

    private static Vector3? Preposition(PartyRole role)
    {
        float angle = ((int)role % 4 - 1.5f) * MathF.PI / 4;
        return new(5 * MathF.Sin(angle), 0, (role.IsDps() ? 5 : -5) * MathF.Cos(angle));
    }

    private Vector3? HammerSpot(PartyRole role, int dropped)
    {
        float degrees = dropped == 4 ? 160 : 30 + dropped * 40;
        float angle = degrees * MathF.PI / 180;
        var spot = new Vector3(MathF.Sin(angle), 0, -MathF.Cos(angle)) * (dropped == 4 ? 14.5f : 6.8f);
        return state.Index(role) == 6 ? spot : -spot;
    }

    private Vector3? GroupSpot(PartyRole role) => new Vector3(6.9f, 0, -17.2f) * (state.NorthGroup(role) ? 1 : -1);

    private Vector3? LeaveTower(PartyRole role) => state.Index(role) switch
    {
        0 => new(-9.1f, 0, -16.8f),
        5 => new(9.1f, 0, 16.8f),
        6 or 7 => null,
        _ => GroupSpot(role)
    };

    private Vector3? OrbSafeSpot(PartyRole role, bool first)
    {
        var wideNorth = first == state.NorthOrbsFirst;
        return state.NorthGroup(role)
            ? FromSim(wideNorth ? 37.2f : 42, wideNorth ? 27.8f : 16.7f)
            : FromSim(wideNorth ? -42 : -37.2f, wideNorth ? -16.7f : -27.8f);
    }

    private Vector3 MiddleWait(PartyRole role) => state.NorthGroup(role)
        ? state.NorthOrbsFirst ? FromSim(16.1f, 0) : FromSim(7, 12)
        : state.NorthOrbsFirst ? FromSim(-7, -12) : FromSim(-16.1f, 0);

    private static PartyRole BanishPartner(PartyRole role) => role switch
    {
        PartyRole.MainTank => PartyRole.PhysRangedDps,
        PartyRole.OffTank => PartyRole.CasterDps,
        PartyRole.RegenHealer => PartyRole.MeleeDpsA,
        PartyRole.ShieldHealer => PartyRole.MeleeDpsB,
        PartyRole.MeleeDpsA => PartyRole.RegenHealer,
        PartyRole.MeleeDpsB => PartyRole.ShieldHealer,
        PartyRole.PhysRangedDps => PartyRole.MainTank,
        _ => PartyRole.OffTank,
    };

    private PartyRole BanishSeat(PartyRole role) => state.Pairs && role.IsDps() ? BanishPartner(role) : role;
    private Vector3? BanishSpot(PartyRole role) => ClockSpot(BanishSeat(role));

    private static Vector3? ClockSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => FromSim(18, 0),
        PartyRole.OffTank => FromSim(0, 18),
        PartyRole.RegenHealer => FromSim(0, -18),
        PartyRole.ShieldHealer => FromSim(-18, 0),
        PartyRole.MeleeDpsA => FromSim(-12, -12),
        PartyRole.MeleeDpsB => FromSim(-12, 12),
        PartyRole.PhysRangedDps => FromSim(12, -12),
        _ => FromSim(12, 12),
    };

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
