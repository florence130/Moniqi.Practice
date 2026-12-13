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
    public string Name => "H first / M1-R1 NW / M2-R2 NE; lines T-M-R-T";

    private FruP5ParadiseRegainedState state = null!;

    public void Run(FruP5ParadiseRegainedState stateParam, SimWorld world) => Run(stateParam, world, 0f, false, TowerHitAt(0));

    internal void Run(FruP5ParadiseRegainedState stateParam, SimWorld world, float lineShift, bool recordedTanks, float firstCleaveAt)
    {
        state = stateParam;
        var ai = new AiManager(world);
        world.Teaching.Explain(30f + lineShift, EchoAt(3) - 29f, "极化打击 · 直线与回响", "按机制位依次引导，其余人随组躲回响。", role => BaitOrder(role) switch
        {
            0 => "引第 1、4 轮，锁定后横穿躲回响。",
            1 => "你引导第二轮。到前排接线，判定后换边。",
            2 => "你引导第三轮。到前排接线，判定后换边。",
            _ => "你留在组内，跟随标点躲直线与回响。"
        });
        // The fixed party's Paladin takes the first cone. The Dark Knight baits the first
        // tether, then Provokes for the second cone. Only their two wing positions exchange.
        PartyRole WingSlot(PartyRole role) => recordedTanks ? role switch
        {
            PartyRole.MainTank => PartyRole.OffTank,
            PartyRole.OffTank => PartyRole.MainTank,
            _ => role
        } : role;
        void MoveWithCastWindow(float opens, Func<IAiMove> positions, float deadline, bool dodgeEcho = false, bool polarizing = false)
            => ai.Move(opens, positions, jitter: 0f, arrivalTime: deadline,
                useArrivalTime: member => !dodgeEcho || member is not SimPlayer,
                castWindowEnd: member => recordedTanks && (FruPositioning.CanTimeRecordedCast(world, member) ||
                    polarizing && FruPositioning.CanTimePartyCast(world, member)) ? deadline : null);
        MoveWithCastWindow(2f, () => ByRole(StackUnderFirstTower), 8.3f);
        ai.Move(10f, () => ByRole(role => state.Rotate(FirstWingSpot(WingSlot(role)))), jitter: 0f, arrivalTime: firstCleaveAt);
        ai.Move(16.5f, () => ByRole(role => state.Rotate(SecondWingSpot(WingSlot(role)))), jitter: 0f, arrivalTime: TowerHitAt(1));
        MoveWithCastWindow(MathF.Max(TowerHitAt(2) + .1f, 25.5f + lineShift), () => ByRole(PolarizingPreposition), 30f + lineShift);
        MoveWithCastWindow(30f + lineShift, () => ByRole(role => LineSpot(role, 0, dodged: false)), LinesAimedAt(0) + lineShift, polarizing: true);
        for (var round = 0; round < 4; round++)
        {
            var r = round;
            // The line snapshots before its damage lands. Leave the resolved line, then wait
            // for the stationary echo to snapshot before returning to the next stack.
            if (r > 0) MoveWithCastWindow(LinesAt(r) - (recordedTanks ? 1.8f : 1.4f) + lineShift,
                () => ByRole(role => LineSpot(role, r, dodged: false)), LinesAimedAt(r) + lineShift, polarizing: true);
            MoveWithCastWindow(LinesAt(r) + (recordedTanks ? .68f : 1.2f) + lineShift,
                () => ByRole(role => LineSpot(role, r, dodged: true)), EchoAt(r) + lineShift, dodgeEcho: true, polarizing: true);
        }
    }

    private static float LinesAimedAt(int round) => LinesAt(round) - 0.1f;

    private Vector3? StackUnderFirstTower(PartyRole role) => state.Rotate(new Vector3(((int)role - 3.5f) * 0.35f, 0f, 7f));

    private Vector3 FirstWingSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => new(state.DarkFirst ? -6.0622f : 6.0622f, 0f, -3.5f),
        PartyRole.OffTank => state.DarkFirst ? new(0f, 0f, 1f) : new(10f, 0f, 10f),
        PartyRole.RegenHealer => new(-0.65f, 0f, 7f),
        PartyRole.ShieldHealer => new(0.65f, 0f, 7f),
        PartyRole.MeleeDpsA => new(-3.5f, 0f, 9.5f),
        PartyRole.PhysRangedDps => new(-3.8f, 0f, 9.7f),
        PartyRole.MeleeDpsB => new(3.5f, 0f, 9.5f),
        _ => new(3.8f, 0f, 9.7f),
    };

    private Vector3 SecondWingSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => new(0f, 0f, state.DarkFirst ? -14f : -1f),
        PartyRole.OffTank => new(state.DarkFirst ? -6.0622f : 6.0622f, 0f, 3.5f),
        PartyRole.RegenHealer => new(-0.65f, 0f, -7.5f),
        PartyRole.ShieldHealer => new(0.65f, 0f, -7.5f),
        PartyRole.MeleeDpsA => new(-5f, 0f, -4.5f),
        PartyRole.PhysRangedDps => new(-5.2f, 0f, -4.7f),
        PartyRole.MeleeDpsB => new(5f, 0f, -4.5f),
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
