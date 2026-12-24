using System;
using System.Collections.Generic;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

internal static class TopDynamis
{
    // A clean transfer gives six different people one additional stack.
    // Keep the seat identities and reject a missing or overloaded recipient.
    internal static RoleList? Read(SimParty party, int transfer)
    {
        var (high, count) = transfer switch
        {
            1 => (1, 6),
            2 => (2, 4),
            3 => (3, 2),
            4 => (3, 8),
            _ => throw new ArgumentOutOfRangeException(nameof(transfer))
        };
        var roles = new List<PartyRole>(count);
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (party.Get(role) is not { } member || !member.IsAlive()) return null;
            var stacks = member.FindStatus(StatusId.QuickeningDynamis)?.Stacks ?? 0;
            if (stacks == high) roles.Add(role);
            else if (stacks != high - 1) return null;
        }
        return roles.Count == count ? new RoleList(party, roles) : null;
    }
}
