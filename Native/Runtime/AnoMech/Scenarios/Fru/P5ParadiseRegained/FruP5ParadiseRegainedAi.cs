using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.P5ParadiseRegained.FruP5ParadiseRegainedState;

namespace AnoMech.Scenarios.Fru.P5ParadiseRegained;

public sealed class FruP5ParadiseRegainedAi : IScenarioAi<FruP5ParadiseRegainedState>
{
    public string Name => "国服 · 人群无脑塔（近一奶左远右）";
    public string Group => "CN";

    private FruP5ParadiseRegainedState state = null!;

    public void Run(FruP5ParadiseRegainedState stateParam, SimWorld world) => Run(stateParam, world, 0f, null, TowerHitAt(0));

    internal void Run(FruP5ParadiseRegainedState stateParam, SimWorld world, float lineShift, Func<PartyRole?>? firstTank, float firstCleaveAt)
    {
        state = stateParam;
        var ai = new AiManager(world);
        bool encounter = firstTank != null;
        PartyRole WingSlot(PartyRole role) => firstTank?.Invoke() == PartyRole.OffTank && role.IsTank()
            ? role == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank : role;
        world.Teaching.Explain(TowerShowAt(0), 2.5f, "乐园再生 · 人群无脑塔", "以首塔为 6 点，近一奶左远右。", _ =>
            "近战踩首塔。治疗和远程在首塔左侧等候，随后各去固定塔。");
        world.Teaching.Explain(8.5f, TowerHitAt(2) - 8.5f, "乐园再生 · 双翼与踩塔",
            state.DarkFirst ? "暗先走左，先近后远。" : "光先走右，先远后近。", role => WingSlot(role) switch
            {
                PartyRole.MainTank => state.DarkFirst ? "左上引第一刀，随后去正北引远。" : "右上引第一刀，随后贴正北引近。",
                PartyRole.OffTank => state.DarkFirst ? "左下贴近引线，换坦后在左下引第二刀。" : "右下拉远引线，换坦后在右下引第二刀。",
                PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => state.DarkFirst
                    ? "踩首塔，随后穿过首领，贴正北躲远线。" : "踩首塔，随后穿过首领，去正北外侧躲近线。",
                PartyRole.RegenHealer or PartyRole.ShieldHealer => "首塔左侧等候，随后踩左上塔，不看二、三塔顺序。",
                _ => "首塔左侧等候，随后踩右上塔，不看二、三塔顺序。"
            });
        world.Teaching.Explain(30f + lineShift, EchoAt(3) - 29f, "极化打击 · 直线与回响", "按机制位依次引导，其余人随组躲回响。", role => BaitOrder(role) switch
        {
            0 => "引第 1、4 轮，锁定后横穿躲回响。",
            1 => "你引导第二轮。到前排接线，判定后换边。",
            2 => "你引导第三轮。到前排接线，判定后换边。",
            _ => "你留在组内，跟随标点躲直线与回响。"
        });
        void MoveWithCastWindow(float opens, Func<IAiMove> positions, float deadline, bool dodgeEcho = false, bool polarizing = false)
            => ai.Move(opens, positions, jitter: 0f, arrivalTime: deadline,
                useArrivalTime: member => !dodgeEcho || member is not SimPlayer,
                castWindowEnd: member => encounter && (FruPositioning.CanTimeRecordedCast(world, member) ||
                    polarizing && FruPositioning.CanTimePartyCast(world, member)) ? deadline : null);
        MoveWithCastWindow(2f, () => ByRole(_ => Vector3.Zero), TowerShowAt(0));
        MoveWithCastWindow(TowerShowAt(0), () => ByRole(role => state.Rotate(role.IsTank() ? new(0, 0, 7) : FirstWingSpot(role))), 8.3f);
        ai.Move(10f, () => ByRole(role => role.IsTank() ? state.Rotate(FirstWingSpot(WingSlot(role))) : null), jitter: 0f, arrivalTime: firstCleaveAt, precise: true);
        ai.Move(SecondWingMoveAt, () => ByRole(role => state.Rotate(SecondWingSpot(WingSlot(role)))), jitter: 0f, precise: true, arrivalTime: TowerHitAt(1));
        MoveWithCastWindow(LineSetupAt(lineShift), () => ByRole(PolarizingPreposition), 30f + lineShift);
        MoveWithCastWindow(30f + lineShift, () => ByRole(role => LineSpot(role, 0, dodged: false)), LinesAimedAt(0) + lineShift, polarizing: true);
        for (var round = 0; round < 4; round++)
        {
            var r = round;
            // The line snapshots before its damage lands. Leave the resolved line, then wait
            // for the stationary echo to snapshot before returning to the next stack.
            if (r > 0) MoveWithCastWindow(LinesAt(r) - (encounter ? 1.8f : 1.4f) + lineShift,
                () => ByRole(role => LineSpot(role, r, dodged: false)), LinesAimedAt(r) + lineShift, polarizing: true);
            MoveWithCastWindow(LinesAt(r) + (encounter ? .68f : 1.2f) + lineShift,
                () => ByRole(role => LineSpot(role, r, dodged: true)), EchoAt(r) + lineShift, dodgeEcho: true, polarizing: true);
        }
    }

    private static float LinesAimedAt(int round) => LinesAt(round) - 0.1f;

    private Vector3 FirstWingSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => new(state.DarkFirst ? -6.0622f : 6.0622f, 0f, -3.5f),
        PartyRole.OffTank => state.DarkFirst ? new(-.55f, 0f, 1.2f) : new(7f, 0f, 7f),
        PartyRole.MeleeDpsA => new(-.65f, 0f, 7f),
        PartyRole.MeleeDpsB => new(.65f, 0f, 7f),
        _ => new(-4f, 0f, 6.8f),
    };

    private Vector3 SecondWingSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => new(0f, 0f, state.DarkFirst ? -10f : -1f),
        PartyRole.OffTank => new(state.DarkFirst ? -6.0622f : 6.0622f, 0f, 3.5f),
        PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => new(0f, 0f, state.DarkFirst ? -1.8f : -8.3f),
        PartyRole.RegenHealer or PartyRole.ShieldHealer => new(-5.2f, 0f, -4.7f),
        _ => new(5.2f, 0f, -4.7f),
    };

    private static int BaitOrder(PartyRole role) => role switch
    {
        PartyRole.MainTank or PartyRole.OffTank => 0,
        PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => 1,
        PartyRole.PhysRangedDps or PartyRole.CasterDps => 2,
        _ => -1,
    };

    private static bool StartsWest(PartyRole role)
        => role is PartyRole.MainTank or PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;

    private static Vector3? PolarizingPreposition(PartyRole role)
        => BaitOrder(role) == 0 ? new Vector3(0f, 0f, -3.5f) : LineSpot(role, 0, dodged: false);

    private static Vector3? LineSpot(PartyRole role, int round, bool dodged)
    {
        var order = BaitOrder(role);
        // Only the two front players change sides after a bait. Tanks return for round four.
        int resolved = dodged ? round + 1 : round;
        bool crossed = order >= 0 && order < resolved && !(order == 0 && resolved == 4);
        bool Baits(int wave) => order == wave % 3;
        var sign = StartsWest(role) != crossed ? -1f : 1f;
        if (!dodged)
        {
            var depth = Baits(round) ? 4f : 6f;
            return new Vector3(sign * depth, 0f, depth);
        }
        var next = Baits(Math.Min(round + 1, 3));
        return new Vector3(sign * (next ? 0.6f : 1.8f), 0f, next ? 6.2f : 8.5f);
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
