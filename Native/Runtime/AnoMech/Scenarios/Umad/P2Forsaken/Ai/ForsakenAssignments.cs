using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using static AnoMech.Scenarios.Umad.UmadConstants;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

internal sealed class ForsakenAssignments
{
    private sealed class Group(IEnumerable<PartyRole> roles)
    {
        public PartyRole[] Initial { get; } = InBaitOrder(roles);
        private PartyRole[]? nextOrder;
        public PartyRole[] Order => nextOrder ?? Initial;

        public void Advance(PartyRole[] positions, TowerReorder reorder, bool even)
        {
            if (reorder == TowerReorder.None) return;
            nextOrder = positions;
            if (even || reorder == TowerReorder.SouthFlex)
                (nextOrder[2], nextOrder[3]) = (nextOrder[3], nextOrder[2]);
        }

        private static PartyRole[] InBaitOrder(IEnumerable<PartyRole> roles)
        {
            var order = roles.Order().ToArray();
            (order[0], order[1]) = (order[1], order[0]);
            return order;
        }
    }

    private readonly UmadP2ForsakenState state;
    private readonly ForsakenFormation formation;
    private readonly Group alpha;
    private readonly Group beta;

    public ForsakenAssignments(UmadP2ForsakenState state, ForsakenFormation formation)
    {
        this.state = state;
        this.formation = formation;
        var stacks = state.Lockons.Where(pair => pair.Value == LockonId.ForsakenStack).Select(pair => pair.Key).ToArray();
        var support = stacks.Single(role => !role.IsDps());
        var dps = stacks.Single(role => role.IsDps());
        alpha = new([support, dps, Partner(support), Partner(dps)]);
        beta = new(Enum.GetValues<PartyRole>().Except(alpha.Initial));
    }

    private static PartyRole Partner(PartyRole role) => (PartyRole)((int)role ^ 2);

    public IAiMove TowerPositions(int index)
    {
        var (active, passive) = index is < 3 or 7 ? (alpha, beta) : (beta, alpha);
        var even = index % 2 == 1;
        var positions = even ? EvenOrder(active, index) : OddOrder(active, index);
        var move = formation.Tower(even).Assignments([.. positions, .. passive.Initial])
            .ApplyPositions(state.NewNorthAt(index).Apply);
        active.Advance(positions, formation.Reorder, even);
        return move;
    }

    private PartyRole[] OddOrder(Group group, int index)
    {
        var right = Find(group, index, LockonId.ForsakenStack);
        var left = Find(group, index, LockonId.ForsakenStack, 1);
        if (index == 0 && SwapFirstStacks(right))
            (right, left) = (left, right);
        return [right, Find(group, index, LockonId.ForsakenCone), left, Find(group, index, LockonId.ForsakenChariot)];
    }

    private bool SwapFirstStacks(PartyRole first) => formation.FirstStack switch
    {
        FirstStackSide.SupportRight => first.IsDps(),
        FirstStackSide.ConeGroupRight => GroupLockon(first) != LockonId.ForsakenCone,
        _ => false
    };

    private uint GroupLockon(PartyRole stack)
    {
        foreach (var (role, lockon) in state.Lockons)
            if (role.IsDps() == stack.IsDps() && lockon != LockonId.ForsakenStack)
                return lockon;
        return 0;
    }

    private PartyRole[] EvenOrder(Group group, int index) =>
    [
        Find(group, index, LockonId.ForsakenCone), Find(group, index, LockonId.ForsakenChariot),
        Find(group, index, LockonId.ForsakenCone, 1), Find(group, index, LockonId.ForsakenChariot, 1)
    ];

    private PartyRole Find(Group group, int index, uint mechanic, int occurrence = 0)
    {
        var seen = 0;
        foreach (var role in group.Order)
            if (state.Lockons[role] == mechanic && seen++ == occurrence)
                return role;
        DiagnosticLog.Warn($"Lockons {string.Join(",", state.Lockons)}");
        var message = $"Can't find {mechanic}.{occurrence}, for {index}, for {string.Join(",", group.Order)}";
        DiagnosticLog.Warn(message);
        throw new InvalidOperationException(message);
    }
}
