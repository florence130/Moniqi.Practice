using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong;

// Where the party stands while King Thordan, facing south at the centre, is burned after each P5 trio:
// the tank taking his swings and Heavenly Heel 4y in front, the other beside it; after Heel the two swap
// and the other takes the three Ascalon's Mights from the same spot, the first stepping out east, clear
// of the 30° cone. Everyone else 6y behind him.
public static class DragonsongP5Finale
{
    public static IAiMove Spots(bool swapped)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => (Vector2?)(role switch
        {
            PartyRole.MainTank => swapped ? new Vector2(5, 2) : new Vector2(0, 4),
            PartyRole.OffTank => swapped ? new Vector2(0, 4) : new Vector2(-3, 3),
            _ => new Vector2(((int)role - 4.5f) * 1.2f, -6),
        })).ToArray()).NaturalOrder();
}
