using System;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

public class TopP2PartySynergyLpduAi : TopP2PartySynergyColumnsAi
{
    public override string Name => "LPDU";

    private static readonly PartyRole[] WestPriorityOrder =
    [
        PartyRole.MainTank,
        PartyRole.RegenHealer,
        PartyRole.MeleeDpsA,
        PartyRole.PhysRangedDps,
        PartyRole.CasterDps,
        PartyRole.MeleeDpsB,
        PartyRole.ShieldHealer,
        PartyRole.OffTank,
    ];

    protected override int WestPriority(PartyRole role) => Array.IndexOf(WestPriorityOrder, role);
}

internal sealed class TopP2PartySynergyMoogleAi : TopP2PartySynergyColumnsAi
{
    public override string Name => "莫古力";

    protected override int WestPriority(PartyRole role) => TopMoogleAi.Rank(role);

    protected override IAiMove LightPartyColumns() => AiMove.Create(
        new(-6.65f, 5.8f), new(-4.75f, 5.8f), new(-2.85f, 5.8f), new(-.95f, 5.8f),
        new(.95f, 5.8f), new(2.85f, 5.8f), new(4.75f, 5.8f), new(6.65f, 5.8f))
        .Assignments(TopMoogleAi.Priority);

    protected override void OrderSymbols(IAiRoles roles) => roles.Reorder([2, 3, 6, 7, 0, 1, 4, 5]);

    internal static IAiMove NearestDodge(TopP2PartySynergyState state, SimParty party)
    {
        // In the female's frame the legs leave a narrow central strip. The
        // staff leaves two flanks. Sword pushes the safe point out of the
        // male's circle, shield keeps it inside. Choose before reading rows.
        var sword = state.AttackM == OmegaAttack.Sword;
        var legs = state.AttackF == OmegaAttack.Legs;
        var flank = legs ? new Vector2(1.65f, sword ? -2 : 2) :
            sword ? new Vector2(8, -1) : new Vector2(7, 8);
        var turn = Matrix3x2.CreateRotation(state.AttackDir.RadiansFromNorth);
        var left = Vector2.Transform(new(-flank.X, flank.Y), turn);
        var right = Vector2.Transform(flank, turn);
        var seats = new Vector2?[8];
        foreach (var (role, member) in party.FilledSlots())
        {
            var p = member.Placement().Position2;
            var delta = Vector2.DistanceSquared(p, left) - Vector2.DistanceSquared(p, right);
            seats[(int)role] = (MathF.Abs(delta) < .01f ? TopMoogleAi.Rank(role) < 4 : delta < 0) ? left : right;
        }
        return AiMove.Create(seats).NaturalOrder();
    }

    internal void MarkRows(SimParty party, object owner, TopP2PartySynergyState? assignment = null)
    {
        if (assignment != null) BindRows(assignment);
        Sign[] signs = [Sign.Circle, Sign.Attack1, Sign.Cross, Sign.Attack2, Sign.Triangle, Sign.Attack3, Sign.Square, Sign.Attack4];
        AssignedRows(AiMove.Create()).ApplySwaps(roles =>
        {
            for (var i = 0; i < signs.Length; ++i)
                if (party.Get(roles.RoleAt(i)) is { } member)
                    party.TryMarkUnassigned(signs[i], member, owner);
        });
    }
}

public abstract class TopP2PartySynergyColumnsAi : IScenarioAi<TopP2PartySynergyState>
{
    public abstract string Name { get; }
    protected abstract int WestPriority(PartyRole role);
    protected virtual void OrderSymbols(IAiRoles roles) { }

    private TopP2PartySynergyState state = null!;
    protected void BindRows(TopP2PartySynergyState assignment) => state = assignment;

    public void Run(TopP2PartySynergyState s, SimWorld world)
    {
        state = s;
        var ai = new AiManager(world);
        if (this is TopP2PartySynergyMoogleAi)
        {
            ai.Move(.3f, LightPartyColumns, jitter: 0, precise: true);
            ai.Move(11f, () => TopP2PartySynergyMoogleAi.NearestDodge(s, world.Party), jitter: 0, precise: true);
        }
        else
        {
            ai.Move(1f, LightPartyColumns, jitter: .7f);
            ai.Move(11f, AttackDodge, arrivalTime: 14.8f);
        }
        ai.Move(16f, SpreadPositions, arrivalTime: 21.5f);
        ai.Move(23f, KnockbackPositions, arrivalTime: 28.4f);
        ai.Move(30f, StackPositions, arrivalTime: 33f);
    }

    protected virtual IAiMove LightPartyColumns()
    {
        return AiMove.Create(
            new(-4, -3.6f),
            new(4, -3.6f),
            new(-4, -1.2f),
            new(4, -1.2f),
            new(-4, 1.2f),
            new(4, 1.2f),
            new(-4, 3.6f),
            new(4, 3.6f)
        ).NaturalOrder();
    }

    private IAiMove AttackDodge()
    {
        return AiMove.All(new(0, -1f))
                     .ApplyPositions(
                         AttackSafeCardinal,
                         AttackSafeSpot
                     );
    }

    protected ISwapStep AssignedRows(IAssignStep positions) => positions.Assignments(state.Order.List)
        .ApplySwaps(SwapForWestPriority, OrderSymbols, FullCrossOnFarGlitch);

    private IAiMove SpreadPositions()
    {
        return AssignedRows(AiMove.Create(
                         new(-11, -16),
                         new(11, -16),
                         new(-11, -5.5f),
                         new(11, -5.5f),
                         new(-11, 5.5f),
                         new(11, 5.5f),
                         new(-11, 16),
                         new(11, 16)
                     ))
                     .ApplyPositions(GlitchGeometry, state.NewNorthA.Apply);
    }

    private IAiMove KnockbackPositions()
    {
        return AiMove.Create(
                         new(-2, 0),
                         new(2, 0),
                         new(-2, 0),
                         new(2, 0),
                         new(-2, 0),
                         new(2, 0),
                         new(-2, 0),
                         new(2, 0)
                     )
                     .Assignments(state.Order.List)
                     .ApplySwaps(SwapForWestPriority, OrderSymbols, FullCrossOnFarGlitch, SplitSameSideStacks)
                     .ApplyPositions(AdjustKbForFarGlitch, state.NewNorthB.Apply);
    }

    private IAiMove StackPositions()
    {
        return AiMove.Create(
                         new(-15, 0),
                         new(15, 0),
                         new(-15, 0),
                         new(15, 0),
                         new(-15, 0),
                         new(15, 0),
                         new(-15, 0),
                         new(15, 0)
                     )
                     .Assignments(state.Order.List)
                     .ApplySwaps(SwapForWestPriority, OrderSymbols, FullCrossOnFarGlitch, SplitSameSideStacks)
                     .ApplyPositions(AdjustKbForFarGlitch, state.NewNorthB.Apply);
    }

    private void AttackSafeCardinal(IAiPositions move)
    {
        state.AttackDir.Rotate(1).Apply(move);
    }

    private void AttackSafeSpot(IAiPositions move)
    {
        float mul;
        if (state.AttackF == OmegaAttack.Legs)
            mul = state.AttackM == OmegaAttack.Sword ? 2.5f : -2.5f;
        else
            mul = state.AttackM == OmegaAttack.Sword ? -17f : -10f;
        move.Multiply(mul);
    }

    private void SwapForWestPriority(IAiRoles s)
    {
        for (int i = 0; i < 4; i++)
        {
            if (WestPriority(s.RoleAt(2 * i)) > WestPriority(s.RoleAt(2 * i + 1)))
            {
                s.ByPosition(2 * i, 2 * i + 1);
            }
        }
    }

    private void FullCrossOnFarGlitch(IAiRoles s)
    {
        if (state.Glitch == GlitchType.Far)
        {
            s.ByPosition(1, 7);
            s.ByPosition(3, 5);
        }
    }

    private void GlitchGeometry(IAiPositions move)
    {
        if (state.Glitch == GlitchType.Far)
        {
            var mul = 18f / 11;
            move.MultiplyX(2, mul);
            move.MultiplyX(3, mul);
            move.MultiplyX(4, mul);
            move.MultiplyX(5, mul);
        }
    }

    private void SplitSameSideStacks(IAiRoles s)
    {
        var pos0 = s.PositionOf(state.Stacks[0]);
        var pos1 = s.PositionOf(state.Stacks[1]);
        if ((pos0 + pos1) % 2 != 0) return;
        var southmost = Math.Max(pos0, pos1);
        s.ByPosition(southmost, TetherPartnerAfterCross(southmost));
    }

    private int TetherPartnerAfterCross(int position)
    {
        return state.Glitch == GlitchType.Far ? 7 - position : position ^ 1;
    }

    private void AdjustKbForFarGlitch(IAiPositions move)
    {
        if (state.Glitch == GlitchType.Mid)
            for (var i = 0; i < 4; i++)
                move.Rotate(i * 2 + 1, MathF.PI / 2);
        else
            move.Multiply(19f / 15);
    }

}
