using System.Collections.Immutable;
using System.Linq;
using Step = AnoMech.Core.Combat.DragoonWeavePlan90.Step;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongDragoonOpening
{
    internal const string Profile = "cn-2026.10.06-dsr-opening-drg90-recovery-v2";
    internal static bool Owns(string key) => Steps.Any(step => step.Key == key);

    internal static readonly ImmutableArray<Step> Steps =
    [
        new("lance_charge-1", "LANCE_CHARGE", 85, 5.213, 3.056, 6.713),
        new("geirskogul-1", "GEIRSKOGUL", 3555, 8.289, 6.132, 9.789, WaitForRaidBuff: true),
        new("high_jump-1", "HIGH_JUMP", 16478, 10.162, 8.005, 11.662, FirstJump: true),
        new("life_surge-1", "LIFE_SURGE", 83, 11.011, 8.700, 14.261),
        new("dragonfire_dive-1", "DRAGONFIRE_DIVE", 96, 12.657, 10.500, 14.157),
        new("nastrond-1", "NASTROND", 7400, 13.502, 15.450, 15.900),
        new("stardiver-1", "STARDIVER", 16480, 15.197, 13.040, 16.697),
        new("mirage_dive-1", "MIRAGE_DIVE", 7399, 17.648, 15.491, 19.148),
        new("life_surge-2", "LIFE_SURGE", 83, 18.272, 16.115, 21.522),
        new("wyrmwind_thrust-1", "WYRMWIND_THRUST", 25773, 27.718, 25.561, 29.218),
        new("high_jump-2", "HIGH_JUMP", 16478, 40.504, 38.347, 42.004),
        new("mirage_dive-2", "MIRAGE_DIVE", 7399, 42.864, 40.707, 44.364),
        new("wyrmwind_thrust-2", "WYRMWIND_THRUST", 25773, 56.136, 53.979, 57.636),
        new("lance_charge-2", "LANCE_CHARGE", 85, 67.100, 64.943, 68.600),
        new("geirskogul-2", "GEIRSKOGUL", 3555, 69.461, 67.304, 70.961),
        new("high_jump-3", "HIGH_JUMP", 16478, 71.958, 69.801, 73.458),
        new("life_surge-3", "LIFE_SURGE", 83, 72.848, 69.900, 76.098),
        new("stardiver-2", "STARDIVER", 16480, 74.541, 72.384, 76.041),
        new("nastrond-2", "NASTROND", 7400, 76.991, 74.834, 78.491),
        new("mirage_dive-3", "MIRAGE_DIVE", 7399, 77.611, 75.454, 79.111),
        new("wyrmwind_thrust-3", "WYRMWIND_THRUST", 25773, 81.978, 79.821, 83.478),
        new("high_jump-4", "HIGH_JUMP", 16478, 103.091, 100.934, 104.591),
        new("mirage_dive-4", "MIRAGE_DIVE", 7399, 105.542, 103.385, 107.042),
        new("wyrmwind_thrust-4", "WYRMWIND_THRUST", 25773, 108.037, 105.880, 109.537),
        new("lance_charge-3", "LANCE_CHARGE", 85, 127.282, 125.125, 128.782),
        new("geirskogul-3", "GEIRSKOGUL", 3555, 129.776, 127.619, 131.276),
        new("life_surge-4", "LIFE_SURGE", 83, 130.399, 128.242, 133.649),
        new("nastrond-3", "NASTROND", 7400, 132.311, 130.154, 133.811),
        new("high_jump-5", "HIGH_JUMP", 16478, 134.807, 132.650, 136.307),
        new("dragonfire_dive-2", "DRAGONFIRE_DIVE", 96, 137.659, 135.502, 139.159),
        new("mirage_dive-5", "MIRAGE_DIVE", 7399, 139.841, 137.684, 141.341),
        new("life_surge-5", "LIFE_SURGE", 83, 142.468, 140.311, 145.718),
        new("stardiver-3", "STARDIVER", 16480, 147.543, 145.386, 149.043),
        new("wyrmwind_thrust-5", "WYRMWIND_THRUST", 25773, 149.814, 147.657, 151.314),
    ];
}
