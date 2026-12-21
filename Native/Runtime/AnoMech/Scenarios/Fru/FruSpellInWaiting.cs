using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru;

// A delayed spell belongs to the life that received the mark. The assignment can
// outlast its status icon by a frame, so checking HasStatus at expiry loses valid hits.
internal sealed class FruSpellInWaiting(SimParty party)
{
    private readonly Dictionary<PartyRole, ActionActorSnapshot> holders = new();

    internal SimCharacter? Mark(PartyRole role)
    {
        if (party.Get(role) is not { } member || ActionActorSnapshot.Capture(member) is not { } snapshot) return null;
        holders[role] = snapshot;
        return member;
    }

    internal SimCharacter? Current(PartyRole role) =>
        holders.TryGetValue(role, out var saved) && saved.IsCurrent && party.Get(role) == saved.Actor ? saved.Actor : null;
}
