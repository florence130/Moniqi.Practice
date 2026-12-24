using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Fru.P2LightRampant;

// Two Luminous Hammer baiters; the other six chained in a loop that takes the six towers, two of
// them neighbours on the loop marked for Powerful Light; two waves of orbs, north or south first;
// Banish as pairs or spreads.
//
// The practice loop uses the two-row formation at assignment, with six tower seats and two hammer baits.
public sealed class FruP2LightRampantState
{
    public const float CursesAt = 18.75f;
    public const float TowerAt = 19f;
    public const float PowerfulLightAt = 25f;
    public const float CursesEndAt = 27.8f;
    public static float HammerAt(int wave) => 15.85f + 1.58f * wave;
    public const int HammerWaves = 5;
    public const float TowerRadius = 4f;

    // Natural party order reads the north row west to east, then the south row.
    // 0-5 alternate between stack groups. 6 and 7 start north and south respectively.
    private readonly PartyRole[] slots;

    public IReadOnlyList<PartyRole> InitiallySteeped { get; }
    public int WeightSlot { get; }
    public bool NorthOrbsFirst { get; }
    public bool Pairs { get; }
    public bool SupportPairs { get; }

    public FruP2LightRampantState(Rng rng, PartyRole playerRole, FruP2LightRampantStateOverrides overrides,
        DragonsongTargetPlan? targets = null)
    {
        var roles = rng.Shuffle(Enum.GetValues<PartyRole>());
        var duties = overrides.Duty.Resolve(playerRole);
        var baits = duties.Where(d => d.Value == LightRampantDuty.Bait).Select(d => d.Role);
        var tethers = duties.Where(d => d.Value == LightRampantDuty.Tether).Select(d => d.Role).ToList();
        var puddles = baits.Concat(roles.Where(r => !tethers.Contains(r))).Concat(roles).Distinct().Take(2)
                           .OrderBy(r => r).ToArray();
        InitiallySteeped = rng.Shuffle(Enum.GetValues<PartyRole>()).Take(4).ToList();
        WeightSlot = rng.Next(6);
        NorthOrbsFirst = overrides.NorthOrbsFirst ?? rng.NextBool();
        Pairs = overrides.Pairs ?? rng.NextBool();
        SupportPairs = rng.NextBool();
        if (targets?.Has("fru.hammer") == true) puddles = targets.Roles("fru.hammer");
        if (targets?.Has("fru.steeped") == true) InitiallySteeped = targets.Roles("fru.steeped");
        if (targets?.Has("fru.banish") == true)
        {
            Pairs = targets.Choice("fru.banish", 0) != "spread";
            SupportPairs = targets.Choice("fru.banish", 0) == "yes";
        }

        // CN two-row priority reads the six remaining seats west to east. The rightmost
        // extra seat crosses, then the southern three occupy the loop in reverse order.
        var loop = FruTargeting.LightLoop((int)puddles[0], (int)puddles[1]);
        slots = [.. loop.Select(s => (PartyRole)s), .. puddles];
        if (targets?.Has("fru.weight") == true)
            WeightSlot = Enumerable.Range(0, 6).Single(i => targets.Choice("fru.weight", loop[i]) == "yes" &&
                targets.Choice("fru.weight", loop[(i + 1) % 6]) == "yes");
    }

    public PartyRole Slot(int index) => slots[index];
    public int Index(PartyRole role) => Array.IndexOf(slots, role);
    public bool BaitsHammer(PartyRole role) => Index(role) >= 6;
    public bool NorthGroup(PartyRole role) => Index(role) is 0 or 2 or 4 or 7;

    public IEnumerable<PartyRole> Chained => slots.Take(6);
    public (PartyRole, PartyRole) ChainLink(int index) => (slots[index], slots[(index + 1) % 6]);
    public IEnumerable<PartyRole> HammerBaiters => slots.Skip(6);
    public PartyRole[] Weights => [slots[WeightSlot], slots[(WeightSlot + 1) % 6]];

    public int InitialStacks(PartyRole role) => (InitiallySteeped.Contains(role) ? 1 : 0) + (BaitsHammer(role) ? 1 : 0);

    public static Vector3 Tower(int index) => index switch
    {
        0 => new(-8 * MathF.Sqrt(3), 0, -8),
        1 => new(0, 0, 16),
        2 => new(8 * MathF.Sqrt(3), 0, -8),
        3 => new(-8 * MathF.Sqrt(3), 0, 8),
        4 => new(0, 0, -16),
        _ => new(8 * MathF.Sqrt(3), 0, 8),
    };

    public Vector3[] Orbs(bool first)
        => first == NorthOrbsFirst ? [Tower(4), Tower(5), Tower(3)] : [Tower(1), Tower(2), Tower(0)];
}
