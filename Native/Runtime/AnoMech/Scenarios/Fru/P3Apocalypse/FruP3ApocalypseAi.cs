using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P3Apocalypse.FruP3ApocalypseState;

namespace AnoMech.Scenarios.Fru.P3Apocalypse;

public sealed class FruP3ApocalypseAi : IScenarioAi<FruP3ApocalypseState>
{
    public string Name => "国服 · 人群车头";
    public string Group => "CN";

    private const float Scale = 20f / 47.4f;

    private FruP3ApocalypseState state = null!;
    private SimWorld world = null!;
    private readonly int[] slots = new int[8];

    public void Run(FruP3ApocalypseState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        AdjustWaterGroups();
        var ai = new AiManager(world);
        world.Teaching.Explain(0, WaterAppliedAt, "启示录 · 双方阵", "西侧坦奶，东侧输出。", _ =>
            "西侧上排 H1 MT，下排 H2 ST。东侧上排 D2 D4，下排 D1 D3。", role => Setup(role, adjusted: false));
        world.Teaching.Explain(WaterAppliedAt, 12f, "启示录 · 黑暗之水", "同水或同无水，靠后者换组。", role =>
        {
            string[] names = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
            var swap = Slot(role) == (int)role ? "留在原位" : $"与 {names[Slot(role)]} 换位，之后按该位处理";
            var water = state.WaterDuration(role) is > 0 and var duration ? $"第 {duration} 轮水" : "无水";
            return $"{water}，{swap}。去{(SupportGroup(role) ? "西" : "东")}组分摊，随后按方阵向外散开。";
        });
        world.Teaching.Explain(24.85f, 11.2f, "启示录 · 人群车头", "人群站地火起点的前一格，MT、D1 再逆地火方向走一格。", role =>
        {
            string[] compass = ["北", "东北", "东", "东南", "南", "西南", "西", "西北"];
            var position = (Slot(role) % 4) switch { 0 => "单独引圈", 1 => "人群内侧", 2 => "外侧顺时针偏", _ => "外侧逆时针偏" };
            return $"去{compass[SpreadSpoke(role)]}，{position}。红圈结束后回人群分摊。";
        });
        world.Teaching.Explain(36.05f, 14.75f, "启示录 · 引跳与击退", "二水后 MT 引最远跳，其他人回中。", role =>
            $"{(role == PartyRole.MainTank ? "二水后沿单独引圈方向拉远" : "二水后回场中")}。面向落地的首领，站{(SupportGroup(role) ? "左" : "右")}侧吃击退和三水。");
        static bool Frontline(PartyRole role) => role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
        ai.Move(0f, () => ByRole(role => Frontline(role) ? Setup(role, adjusted: false) : null));
        ai.Move(2.2f, () => ByRole(role => Frontline(role) ? null : Setup(role, adjusted: false)), arrivalTime: 12.3f,
            castWindowEnd: member => FruPositioning.CanTimeRecordedCast(world, member) ? 12.3f : null);
        ai.Move(16.9f, () => ByRole(role => Setup(role)), arrivalTime: 20.2f);
        ai.Move(20.2f, () => ByRole(FirstStack), arrivalTime: WaterAt(1),
            castWindowEnd: member => FruPositioning.CanTimeRecordedCast(world, member) ? WaterAt(1) : null);
        ai.Move(22.85f, () => ByRole(role => Setup(role, spread: true)), arrivalTime: 24.8f);
        ai.Move(28f, () => ByRole(Spread), jitter: 0, precise: true, arrivalTime: WaveAt(0),
            castWindowEnd: member => FruPositioning.CanTimeRecordedCast(world, member) ? WaveAt(0) : null);
        ai.Move(36.05f, () => ByRole(PostEruption), jitter: 0, precise: true);
        ai.Move(37f, () => ByRole(SecondStack), jitter: 0, precise: true, arrivalTime: WaveAt(3));
        ai.Move(WaterAt(2) + .05f, () => ByRole(role =>
            role == PartyRole.MainTank ? FruPositioning.Clock(SpreadSpoke(role), 17.5f) : Vector3.Zero), jitter: 0, precise: true);
        ai.Move(45.15f, () => ByRole(KnockbackStack), jitter: 0f);
        ai.Move(48.4f, () => ByRole(ReturnStack), jitter: 0f);
    }

    private void AdjustWaterGroups()
    {
        for (var i = 0; i < slots.Length; i++) slots[i] = i;
        var supports = Adjusters(0);
        var dps = Adjusters(4);
        for (var i = 0; i < supports.Length; i++)
            (slots[supports[i]], slots[dps[i]]) = (slots[dps[i]], slots[supports[i]]);
    }

    private int[] Adjusters(int start) => Enumerable.Range(0, 4)
        .Where(duration => Enumerable.Range(start, 4).Count(i => state.WaterDurations[i] == duration) == 2)
        .Select(duration => Enumerable.Range(start, 4).Last(i => state.WaterDurations[i] == duration))
        .Order()
        .ToArray();

    private int Slot(PartyRole role, bool adjusted = true) => adjusted ? slots[(int)role] : (int)role;
    private bool SupportGroup(PartyRole role) => Slot(role) < 4;

    private int CrowdSpoke(PartyRole role)
    {
        var spoke = state.Spoke(-1);
        return (spoke is 0 or >= 5) == SupportGroup(role) ? spoke : (spoke + 4) % 8;
    }

    private int SpreadSpoke(PartyRole role) => Slot(role) % 4 == 0
        ? (CrowdSpoke(role) + (state.Clockwise ? 7 : 1)) % 8 : CrowdSpoke(role);

    private static Vector3 Reference(float x, float z, float degrees = 0)
    {
        var angle = degrees * MathF.PI / 180;
        return new Vector3(x * MathF.Sin(angle) + z * MathF.Cos(angle), 0, -x * MathF.Cos(angle) + z * MathF.Sin(angle)) * Scale;
    }

    private Vector3? Setup(PartyRole role, bool adjusted = true, bool spread = false)
    {
        var slot = Slot(role, adjusted);
        var support = slot < 4;
        var local = slot % 4;
        var x = (local % 2 == 0 ? 1 : -1) * (support ? 1 : -1) * (spread ? 8 : 4);
        var z = (support ? -1 : 1) * (spread ? (local < 2 ? 9 : 27) : (local < 2 ? 8 : 16));
        return Reference(x, z);
    }

    private Vector3? FirstStack(PartyRole role) => Reference(0, SupportGroup(role) ? -12 : 12);

    private Vector3? Spread(PartyRole role)
    {
        var local = Slot(role) % 4;
        var spoke = SpreadSpoke(role);
        if (local < 2) return FruPositioning.Clock(spoke, 9.7f);
        return FruPositioning.Clock(spoke, 18.6f) + FruPositioning.Clock(spoke + 2, local == 2 ? 3.4f : -3.4f);
    }

    private Vector3? PostEruption(PartyRole role)
    {
        return Slot(role) % 4 < 2 ? SecondStack(role) : FruPositioning.Clock(CrowdSpoke(role), 14);
    }

    private Vector3? SecondStack(PartyRole role) =>
        FruPositioning.Clock(role == PartyRole.MainTank ? SpreadSpoke(role) : CrowdSpoke(role), 4.2f);

    private Vector3 OraclePosition()
        => world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.OracleP3)?.Position ?? Vector3.Zero;

    private Vector3? KnockbackStack(PartyRole role)
    {
        var boss = OraclePosition();
        var inward = boss.LengthSquared() > 0.01f ? Vector3.Normalize(-boss) : Vector3.UnitZ;
        var angle = (SupportGroup(role) ? 30 : -30) * MathF.PI / 180;
        var direction = new Vector3(inward.X * MathF.Cos(angle) - inward.Z * MathF.Sin(angle), 0,
            inward.X * MathF.Sin(angle) + inward.Z * MathF.Cos(angle));
        return boss + direction * 2;
    }

    private Vector3? ReturnStack(PartyRole role)
    {
        var boss = OraclePosition();
        var inward = boss.LengthSquared() > 0.01f ? Vector3.Normalize(-boss) : Vector3.UnitZ;
        var right = new Vector3(inward.Z, 0, -inward.X);
        return boss + inward * 2 + right * (SupportGroup(role) ? -4 : 4);
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
