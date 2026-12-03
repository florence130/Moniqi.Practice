using System.Collections.Generic;

namespace AnoMech.Scenarios.Dragonsong;

// Generated from Sources/DSR/FFLogs/party-plan.tsv (Tools/FFLogsDsr `partyplan` over the three kills).
// Per phase and raidwide: the enemy cast that cues it and the seconds from that cast to the hit (0
// where no cast bar ends on the hit), what the retail party's percentage mitigation let through of a
// non-tank's hit (median; shields left out), and the mitigation kinds up on it in at least half the
// kills able to give them.
public sealed partial class DragonsongFight
{
    private static readonly Dictionary<string, Dictionary<uint, Raidwide>> Raidwides = new()
    {
        ["P2"] = new()
        {
            [25308] = new(25308, 4.6f, 1.000f, []), // Faith Unmoving
            [25534] = new(0, 0f, 0.810f, [Move.HealerField]), // Ultimate End
            [25542] = new(25542, 7.2f, 0.561f, [Move.Reprisal, Move.Addle, Move.Feint, Move.TankParty, Move.HealerField, Move.HealerBig]), // Ancient Quaga
            [25549] = new(25556, 6.4f, 1.000f, []), // Lightning Storm
            [25553] = new(25552, 5.1f, 1f, []), // The Dragon's Gaze
            [25554] = new(25552, 5.1f, 1f, []), // The Dragon's Glory
            [25567] = new(25567, 11.2f, 0.656f, [Move.MagickBarrier, Move.HealerField, Move.HealerBig]), // Conviction
            [25575] = new(25574, 7.9f, 1.000f, []), // Hiemal Storm
            [25577] = new(25308, 3.0f, 1.000f, []), // Holy Comet
            [28651] = new(28651, 11.2f, 1.000f, []), // Conviction
            [29564] = new(0, 0f, 1.000f, []), // Conviction
        },
        ["P3"] = new()
        {
            [26377] = new(0, 0f, 0.729f, [Move.TankParty, Move.RangedParty, Move.MagickBarrier, Move.HealerField]), // Final Chorus
            [26392] = new(26392, 5.5f, 1.000f, []), // Darkdragon Dive
        },
        ["P4"] = new()
        {
            [26810] = new(0, 0f, 0.900f, [Move.TankParty, Move.HealerField]), // Resentment
            [26813] = new(26813, 6.8f, 0.810f, [Move.Reprisal, Move.HealerField]), // Steep in Rage
        },
        ["P4.5"] = new()
        {
            [25313] = new(0, 0f, 1.000f, []), // Planar Prison
            [25316] = new(0, 0f, 0.590f, [Move.Addle, Move.TankParty, Move.HealerField, Move.HealerBig]), // Pure of Heart
            [25368] = new(25370, 2.2f, 0.590f, []), // Shockwave
        },
        ["P5"] = new()
        {
            [25308] = new(25308, 4.6f, 1f, []), // Faith Unmoving
            [25311] = new(27543, 7.2f, 1.000f, []), // Heavensflame
            [25542] = new(25542, 7.2f, 0.590f, [Move.Reprisal, Move.Addle, Move.Feint, Move.TankParty, Move.RangedParty, Move.HealerField]), // Ancient Quaga
            [25547] = new(25546, 4.5f, 1.000f, []), // Ascalon's Mercy Revealed
            [25549] = new(27539, 6.4f, 0.900f, [Move.HealerBig]), // Lightning Storm
            [25553] = new(25308, 4.0f, 1f, [Move.HealerBig]), // The Dragon's Gaze
            [25554] = new(25308, 4.0f, 1f, [Move.HealerBig]), // The Dragon's Glory
        },
        ["P6"] = new()
        {
            [26810] = new(29751, 0.5f, 1.000f, []), // Resentment
            [27958] = new(29751, 2.0f, 1.000f, []), // Flame Breath
            [27959] = new(29751, 2.0f, 1.000f, []), // Ice Breath
            [27974] = new(29751, 1.3f, 0.561f, [Move.Reprisal, Move.Addle, Move.Feint, Move.TankParty, Move.RangedParty, Move.MagickBarrier, Move.HealerField, Move.HealerBig]), // Akh Morn
            [27975] = new(26409, 5.3f, 0.454f, [Move.Reprisal, Move.Addle, Move.Feint, Move.TankParty, Move.RangedParty, Move.MagickBarrier, Move.HealerField, Move.HealerBig]), // Akh Morn
            [28903] = new(0, 0f, 0.900f, [Move.HealerField]), // Touchdown
            [29156] = new(29751, 1.0f, 1.000f, []), // Shockwave
            [29752] = new(29751, 1.3f, 0.729f, [Move.TankParty, Move.HealerField]), // Alternative End
        },
        ["P7"] = new()
        {
            [28054] = new(0, 0f, 0.810f, [Move.HealerField]), // Akh Morn's Edge
            [28058] = new(28058, 9.4f, 0.810f, [Move.HealerField, Move.HealerBig]), // Gigaflare's Edge
            [28114] = new(0, 0f, 0.810f, [Move.HealerField, Move.HealerBig]), // Gigaflare's Edge
            [28115] = new(0, 0f, 0.810f, [Move.HealerField, Move.HealerBig]), // Gigaflare's Edge
            [29453] = new(29453, 6.8f, 1f, [Move.TankParty, Move.HealerField]), // Akh Morn's Edge
        },
    };
}
