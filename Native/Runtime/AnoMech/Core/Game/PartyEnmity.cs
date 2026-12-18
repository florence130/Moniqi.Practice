using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

// Only encounters with an owned combat roster supply a holder. Reading the HUD must
// never establish a new tank, consume a Provoke or change a cast snapshot.
internal interface IPartyEnmitySource
{
    SimCharacter? EnmityHolder(SimEnemy enemy);
}

internal static class PartyEnmity
{
    // The existing Pandora priority is ordinal. There is no percentage for lower ranks.
    internal static IEnumerable<(PartyRole role, SimCharacter member)> Ordered(SimWorld world, SimCharacter? holder) =>
        world.Party.FilledSlots().Where(slot => slot.member.IsAlive())
            .OrderByDescending(slot => ReferenceEquals(slot.member, holder))
            .ThenByDescending(slot => slot.role.IsTank())
            .ThenByDescending(slot => world.SimEvents.Meter.DamageForSeat((int)slot.role))
            .ThenBy(slot => slot.role);

    internal static byte[] Seats(SimWorld world, SimEnemy enemy)
    {
        if (world.SimEvents.Listener is not IPartyEnmitySource source || world.SimEvents.Meter.Finished ||
            !enemy.Targetable || !enemy.SpawnConfig.IsHostile || !enemy.IsAlive() ||
            source.EnmityHolder(enemy) is not { } holder || !holder.IsAlive()) return [];
        var seats = Ordered(world, holder).Select(slot => (byte)slot.role).ToArray();
        return seats.Length > 0 && ReferenceEquals(world.Party.Get(seats[0]), holder) ? seats : [];
    }
}
