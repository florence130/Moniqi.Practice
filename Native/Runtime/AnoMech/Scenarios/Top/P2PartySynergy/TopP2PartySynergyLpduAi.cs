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

    protected override void ScheduleOpening(AiManager ai, TopP2PartySynergyState state, SimWorld world)
    {
        ai.Move(.3f, LightPartyColumns, jitter: 0, precise: true);
        ai.Move(11f, () => NearestDodge(state, world.Party), jitter: 0, precise: true);
    }

    internal static IAiMove NearestDodge(TopP2PartySynergyState state, SimParty party)
    {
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

    internal void MarkRows(SimParty party, object owner, TopP2PartySynergyState assignment)
    {
        Sign[] signs = [Sign.Circle, Sign.Attack1, Sign.Cross, Sign.Attack2, Sign.Triangle, Sign.Attack3, Sign.Square, Sign.Attack4];
        AssignedRows(AiMove.Create(), assignment).ApplySwaps(roles =>
        {
            for (var i = 0; i < signs.Length; ++i)
                if (party.Get(roles.RoleAt(i)) is { } member)
                    party.TryMarkUnassigned(signs[i], member, owner);
        });
    }
}
