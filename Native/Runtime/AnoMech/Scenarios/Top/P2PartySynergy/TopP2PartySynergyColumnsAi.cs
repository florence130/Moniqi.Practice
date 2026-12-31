using System;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

public abstract class TopP2PartySynergyColumnsAi : IScenarioAi<TopP2PartySynergyState>
{
    public abstract string Name { get; }
    protected abstract int WestPriority(PartyRole role);
    protected virtual bool CrossInnerRows => true;
    protected virtual void OrderSymbols(IAiRoles roles) { }
    protected virtual int StackToMove(int first, int second) => Math.Max(first, second);

    public void Run(TopP2PartySynergyState state, SimWorld world)
    {
        var ai = new AiManager(world);
        ScheduleOpening(ai, state, world);
        ai.Move(16f, () => SpreadPositions(state), arrivalTime: 21.5f);
        ai.Move(23f, () => PairedPositions(state, 2), arrivalTime: 28.4f);
        ai.Move(30f, () => PairedPositions(state, 15), arrivalTime: 33f);
    }

    protected virtual void ScheduleOpening(AiManager ai, TopP2PartySynergyState state, SimWorld world)
    {
        ai.Move(1f, LightPartyColumns, jitter: .7f);
        ai.Move(11f, () => AttackDodge(state), arrivalTime: 14.8f);
    }

    protected virtual IAiMove LightPartyColumns() => AiMove.Create(
        new(-4, -3.6f), new(4, -3.6f), new(-4, -1.2f), new(4, -1.2f),
        new(-4, 1.2f), new(4, 1.2f), new(-4, 3.6f), new(4, 3.6f)).NaturalOrder();

    private static IAiMove AttackDodge(TopP2PartySynergyState state)
    {
        var distance = (state.AttackF == OmegaAttack.Legs, state.AttackM == OmegaAttack.Sword) switch
        {
            (true, true) => 2.5f,
            (true, false) => -2.5f,
            (false, true) => -17f,
            _ => -10f
        };
        return AiMove.All(new(0, -1f)).ApplyPositions(state.AttackDir.Rotate(1).Apply, move => move.Multiply(distance));
    }

    protected ISwapStep AssignedRows(IAssignStep positions, TopP2PartySynergyState state) =>
        positions.Assignments(state.Order.List).ApplySwaps(SortRows, OrderSymbols, roles =>
        {
            if (state.Glitch != GlitchType.Far) return;
            roles.ByPosition(1, 7);
            if (CrossInnerRows) roles.ByPosition(3, 5);
        });

    private void SortRows(IAiRoles roles)
    {
        for (var west = 0; west < 8; west += 2)
            if (WestPriority(roles.RoleAt(west)) > WestPriority(roles.RoleAt(west + 1)))
                roles.ByPosition(west, west + 1);
    }

    private IAiMove SpreadPositions(TopP2PartySynergyState state)
    {
        var rows = AiMove.Create(
            new(-11, -16), new(11, -16), new(-11, -5.5f), new(11, -5.5f),
            new(-11, 5.5f), new(11, 5.5f), new(-11, 16), new(11, 16));
        return AssignedRows(rows, state).ApplyPositions(move =>
        {
            if (state.Glitch != GlitchType.Far) return;
            for (var i = 2; i <= 5; i++) move.MultiplyX(i, 18f / 11);
        }, state.NewNorthA.Apply);
    }

    private IAiMove PairedPositions(TopP2PartySynergyState state, float offset)
    {
        var pairs = AiMove.Create(
            new(-offset, 0), new(offset, 0), new(-offset, 0), new(offset, 0),
            new(-offset, 0), new(offset, 0), new(-offset, 0), new(offset, 0));
        return AssignedRows(pairs, state)
            .ApplySwaps(roles => SplitSameSideStacks(roles, state))
            .ApplyPositions(move => AdjustKnockback(move, state.Glitch), state.NewNorthB.Apply);
    }

    private void SplitSameSideStacks(IAiRoles roles, TopP2PartySynergyState state)
    {
        var first = roles.PositionOf(state.Stacks[0]);
        var second = roles.PositionOf(state.Stacks[1]);
        if ((first + second) % 2 != 0) return;
        var moved = StackToMove(first, second);
        var crossed = state.Glitch == GlitchType.Far && (CrossInnerRows || moved is < 2 or > 5);
        roles.ByPosition(moved, crossed ? 7 - moved : moved ^ 1);
    }

    private static void AdjustKnockback(IAiPositions move, GlitchType glitch)
    {
        if (glitch != GlitchType.Mid)
        {
            move.Multiply(19f / 15);
            return;
        }
        for (var i = 1; i < 8; i += 2) move.Rotate(i, MathF.PI / 2);
    }
}
