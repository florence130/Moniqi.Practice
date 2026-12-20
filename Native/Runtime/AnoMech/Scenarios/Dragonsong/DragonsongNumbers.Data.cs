using System.Collections.Generic;

namespace AnoMech.Scenarios.Dragonsong;

// Based on Sources/DSR/FFLogs/numbers.tsv (Tools/FFLogsDsr `combine` over the three kills).
// P3 adds wheel estimates and observed three-person tower values from the wider set in DSR-REBUILD.md.
// Per phase and boss ability, four medians: the unmitigated hit on one tank and on one other member,
// and the HP each of them lost to it after the retail party's mitigation and shields. Damage-over-
// time ticks are left out. The logged unmitigated amount keeps the target's defence, so a tank takes
// about 0.66 of what the others do wherever both were hit. A side no kill logged is the other side
// times or over 0.66, and so is a tank side outside 0.55-0.8 of the other: there the tank took a
// vulnerability or a different share of a split. "spread" marks an ability whose kills' own medians
// differ by more than 20%: a stack split or a vulnerability, not one number.
public static partial class DragonsongNumbers
{
    private static readonly Dictionary<string, Dictionary<uint, (uint Tank, uint Other, uint TankLost, uint OtherLost)>> Hits = new()
    {
        ["P2"] = new()
        {
            [25297] = (48292, 73170, 0, 0), // Holy Shield Bash (others derived)
            [25299] = (21068, 31921, 10261, 15547), // Holy Bladedance (others derived)
            [25308] = (2916, 4940, 2916, 4865), // Faith Unmoving
            [25531] = (31261, 49525, 17336, 37886), // Attack
            [25534] = (62034, 95885, 30124, 45563), // Ultimate End
            [25541] = (81137, 122935, 31025, 47008), // Ascalon's Might (others derived)
            [25542] = (53929, 79892, 16392, 27827), // Ancient Quaga
            [25543] = (173760, 263273, 55227, 83677), // Heavenly Heel (others derived)
            [25549] = (26875, 41791, 18076, 32049), // Lightning Storm
            [25551] = (42329, 64135, 18984, 28764), // The Dragon's Rage (tank derived; logged 32840)
            [25565] = (41762, 63275, 18101, 27425), // Skyward Leap (tank derived)
            [25567] = (3328, 5043, 2074, 3143), // Conviction (tank derived)
            [25571] = (33890, 43316, 0, 23026), // Sacred Sever
            [25575] = (24666, 35847, 12735, 19198), // Hiemal Storm
            [25577] = (1115, 1680, 1060, 1651), // Holy Comet
            [28651] = (3357, 5002, 3340, 4976), // Conviction
            [29564] = (3359, 4967, 3215, 4817), // Conviction
        },
        ["P3"] = new()
        {
            [26377] = (61484, 94493, 8618, 32244), // Final Chorus
            [26382] = (13850, 21513, 8383, 10355), // Dark High Jump
            [26383] = (13408, 20315, 4708, 7133), // Dark Spineshatter Dive (tank derived)
            [26384] = (14285, 21644, 5098, 7724), // Dark Elusive Jump (tank derived)
            [26385] = (10295, 15598, 3476, 5267), // Darkdragon Dive (tank derived; logged 23535)
            [26388] = (47844, 72945, 24206, 39782), // Eye of the Tyrant
            // Four calculated hits across 64 P3 samples (17,219..23,247). Estimated 20k before
            // active mitigation for either shape, using the table's 0.66 tank ratio.
            [26389] = (13200, 20000, 13200, 20000), // Gnashing Wheel
            [26390] = (13200, 20000, 13200, 20000), // Lashing Wheel
            [26391] = (9588, 14528, 9588, 14528), // Darkdragon Dive (tank derived)
            [26392] = (9860, 14835, 4501, 9587), // Darkdragon Dive
            [26393] = (9676, 14875, 7328, 13600), // Three-person Darkdragon Dive, 37 releases in the public exports
            [26394] = (10000, 15684, 2479, 8199), // Darkdragon Dive
            [26396] = (248888, 377103, 98449, 149165), // Soul Tether (others derived)
            [26416] = (32018, 48512, 20041, 30365), // Attack (others derived)
        },
        ["P4"] = new()
        {
            [26810] = (25891, 40207, 1565, 116), // Resentment
            [26811] = (16516, 25024, 12284, 18612), // Attack (others derived)
            [26813] = (39937, 61563, 23368, 39953), // Steep in Rage
            [26815] = (39092, 59231, 29137, 44147), // Flare Star (tank derived)
            [26817] = (39293, 62417, 25805, 40873), // Flare Nova
            [26820] = (33636, 55131, 32636, 36292), // Mirage Dive
        },
        ["P4.5"] = new()
        {
            [25313] = (17623, 26271, 7534, 15852), // Planar Prison
            [25316] = (40392, 62612, 22764, 33738), // Pure of Heart
            [25368] = (4104, 6250, 0, 590), // Shockwave
            [25369] = (20236, 30661, 11225, 17007), // Brightwing (tank derived; logged 38964) (spread 1.706)
        },
        ["P5"] = new()
        {
            [25308] = (136, 206, 136, 206), // Faith Unmoving (tank derived)
            [25311] = (35687, 55692, 25837, 43692), // Heavensflame
            [25531] = (34127, 54667, 17675, 21916), // Attack
            [25541] = (87047, 131889, 17760, 26909), // Ascalon's Might (others derived) (spread 1.011)
            [25542] = (58497, 86163, 14931, 31399), // Ancient Quaga
            [25543] = (187345, 283856, 53725, 81402), // Heavenly Heel (others derived)
            [25547] = (13537, 20510, 0, 0), // Ascalon's Mercy Revealed (tank derived; logged 36879) (spread 1.061)
            [25549] = (30503, 46192, 10264, 26186), // Lightning Storm
            [27530] = (41058, 63028, 0, 32478), // Spiral Pierce
            [27537] = (8629, 12316, 6607, 7215), // Liquid Heaven (spread 0.450)
            [29346] = (42454, 64324, 20059, 30392), // Skyward Leap (tank derived)
        },
        ["P6"] = new()
        {
            [26409] = (33843, 51277, 21094, 31961), // Flame Blast (others derived)
            [26810] = (25888, 39791, 16106, 29124), // Resentment
            [27938] = (18158, 27512, 11779, 17847), // Wyrmclaw (others derived)
            [27945] = (126799, 192120, 55149, 83559), // Hallowed Plume (others derived)
            [27946] = (18213, 27595, 12771, 19350), // Wyrmclaw (others derived)
            [27952] = (9312, 14109, 8773, 13292), // Mortal Vow (tank derived)
            [27953] = (8969, 14369, 8072, 12416), // Mortal Vow
            [27958] = (20649, 31287, 17421, 26396), // Flame Breath (tank derived)
            [27959] = (20145, 30522, 9503, 14399), // Ice Breath (tank derived)
            [27961] = (48708, 73800, 26843, 40671), // Dark Orb (others derived)
            [27962] = (48547, 73556, 20528, 31103), // Holy Orb (others derived)
            [27965] = (122634, 185809, 36052, 54624), // Staggering Breath (others derived)
            [27966] = (229860, 51182, 99210, 33132), // Cauterize (the front tank takes the dive whole; kept as logged)
            [27967] = (229471, 56571, 98449, 37475), // Cauterize (the front tank takes the dive whole; kept as logged)
            [27970] = (46087, 68945, 26867, 38166), // Akh Afah
            [27972] = (44128, 70084, 27304, 42658), // Akh Afah
            [27974] = (37189, 55639, 3278, 4963), // Akh Morn (spread 0.493)
            [27975] = (36495, 56616, 8368, 20037), // Akh Morn
            [28903] = (9098, 14018, 6858, 9913), // Touchdown
            [29156] = (23763, 35959, 15884, 25871), // Shockwave
            // No clip in the three clears. Estimated 40k, using the same 0.66 tank ratio.
            [29739] = (26400, 40000, 26400, 40000), // Spreading Flames, other players only
            [29740] = (27895, 42554, 19318, 21201), // Entangled Flames (spread 0.354)
            [29752] = (76900, 117454, 19087, 43579), // Alternative End
        },
        ["P7"] = new()
        {
            [28054] = (23070, 34955, 8675, 13144), // Akh Morn's Edge (tank derived; logged 70682) (spread 0.937)
            [28055] = (68194, 103324, 15659, 23726), // Akh Morn's Edge (others derived) (spread 0.981)
            [28058] = (40562, 60877, 10763, 21946), // Gigaflare's Edge
            [28063] = (44095, 66811, 32383, 49065), // Trinity (others derived) (spread 0.212)
            [28064] = (39854, 60385, 31883, 48308), // Trinity (others derived) (spread 0.206)
            [28065] = (26884, 40733, 19199, 29090), // Trinity (tank derived)
            [28114] = (40691, 60750, 17003, 33258), // Gigaflare's Edge
            [28115] = (40339, 60860, 24322, 40140), // Gigaflare's Edge
            [29452] = (23505, 35614, 6420, 9727), // Akh Morn's Edge (tank derived)
            [29453] = (23782, 36034, 870, 1318), // Akh Morn's Edge (tank derived)
            [29454] = (67126, 101706, 11597, 17571), // Akh Morn's Edge (others derived) (spread 0.937)
        },
    };

    // Per phase, the hits aimed at a tank: those no non-tank was hit by in any kill ("others derived"
    // above), and the front of P6's double Cauterize. A tank takes these through its own cooldowns
    // and the caster's debuffs, as the logged tanks did (IncomingHit.TankDirect).
    private static readonly Dictionary<string, HashSet<uint>> TankDirect = new()
    {
        ["P2"] = [25297, 25299, 25541, 25543],
        ["P3"] = [26396, 26416],
        ["P4"] = [26811],
        ["P5"] = [25541, 25543],
        ["P6"] = [26409, 27938, 27945, 27946, 27961, 27962, 27965, 27966, 27967],
        // The JTYX clear also has a tank solo a normal tower (29452 / 28054).
        // Apply the tank's own mitigation to the whole share on either side.
        ["P7"] = [28054, 28055, 28063, 28064, 29452, 29453, 29454],
    };
}
