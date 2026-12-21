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

    private FruP2LightRampantState state = null!;
    private SimWorld world = null!;

    public void Run(FruP2LightRampantState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        var ai = new AiManager(world);
        world.Teaching.Explain(3f, 5.75f, "光之失控 · 双横排", "北排 MT ST H1 H2，南排 D1 D2 D3 D4。", role =>
            $"你在{(role.IsDps() ? "南" : "北")}排从西数第 {(int)role % 4 + 1} 位。四人排最右侧补到另一排最右。");
        world.Teaching.Explain(8.75f, PowerfulLightAt - 8.75f, "光之失控 · 正六芒星", "光锤顺时针 30° 起跑，同排左北右南。", role =>
        {
            string group = state.NorthGroup(role) ? "北偏东" : "南偏西";
            if (state.BaitsHammer(role))
                return $"从{(state.Index(role) == 6 ? "A 偏 2" : "C 偏 4")}起跑，顺时针绕内圈放四次，第五次外引，回{group}分摊。";
            string[] towers = ["西北 1", "正南 C", "东北 2", "西南 4", "正北 A", "东南 3"];
            var tower = state.Index(role);
            return $"踩{towers[tower]}塔，{(tower is 0 or 5 ? "靠外等第五锤落地，再" : "")}沿外圈去{group}分摊。";
        });
        world.Teaching.Explain(PowerfulLightAt, 30.52f - PowerfulLightAt, "光之失控 · 光球", "分摊结束后，沿场边躲两轮光球。", role =>
        {
            if (state.NorthGroup(role)) return state.NorthOrbsFirst ? "东北侧先靠东，再靠北。" : "东北侧先靠北，再靠东。";
            return state.NorthOrbsFirst ? "西南侧先靠西，再靠南。" : "西南侧先靠南，再靠西。";
        });
        world.Teaching.Explain(30.52f, 3.33f, "光之失控 · 中央塔", "两层进塔，其他人留在塔外。", role =>
            Stacks(role) == 2 ? "你有两层，进场中踩塔。" : "你留在塔外，等中央塔结算。");
        world.Teaching.Explain(33.85f, 3.3f, "光之失控 · 强放逐", "两人分摊或八人分散。", _ => state.Pairs ? "与搭档在标点分摊。" : "去自己的分散点。");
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

    private static float HammerSnapshotAt(int wave) => HammerAt(wave) - FruHolyPuddles.SnapshotBeforeHit;

    private int Stacks(PartyRole role) => world.Party.Get(role)?.FindStatus(StatusId.Lightsteeped)?.Stacks ?? 0;

    private static Vector3 FromSim(float north, float east) => new(east * S, 0, -north * S);

    private static Vector3? Preposition(PartyRole role) => new(((int)role % 4 - 1.5f) * 3.5f, 0, role.IsDps() ? 5 : -5);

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

    private Vector3? BanishSpot(PartyRole role) => state.Pairs && (int)role < 4
        ? ClockSpot(role switch
        {
            PartyRole.MainTank => PartyRole.PhysRangedDps,
            PartyRole.OffTank => PartyRole.CasterDps,
            PartyRole.RegenHealer => PartyRole.MeleeDpsA,
            _ => PartyRole.MeleeDpsB,
        })
        : ClockSpot(role);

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
