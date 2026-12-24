using System;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Top.P4;

internal sealed class TopP4State
{
    private readonly (PartyRole First, PartyRole Second)[] targets = new (PartyRole, PartyRole)[3];

    internal TopP4State(Rng rng)
    {
        // The two markers precede each volley. No cross-round exclusion is
        // established, so a seat may be marked again on the next volley.
        for (var i = 0; i < targets.Length; ++i)
        {
            var seats = rng.Shuffle(Enum.GetValues<PartyRole>()).Take(2).ToArray();
            targets[i] = (seats[0], seats[1]);
        }
    }

    internal (PartyRole First, PartyRole Second) Marked(int round) => targets[round];
}
