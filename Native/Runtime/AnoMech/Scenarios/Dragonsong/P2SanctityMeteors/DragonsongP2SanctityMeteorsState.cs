using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

// Sanctity of the Ward's second half, from three FFLogs kills (Sources/DSR/FFLogs; P2 120-147s,
// re-based so 0 = 120.0): Prey on two players of one class, Heavens' Stake (fire at the intercardinals
// 12y out, donut beyond 15y), Hiemal Storm on four players, the first eight Conviction towers, the two
// Holy Comet runs, Faith Unmoving and the last eight towers. Bearings clockwise from north.
public sealed class DragonsongP2SanctityMeteorsState
{
    public const float PreyAt = 1.34f;
    public const float StakeAt = 8.94f;
    public const float StormAt = 9.12f;
    public const float FirstTowersAt = 13.35f;
    public static float CometAt(int drop) => 14.77f + drop * 1.42f;
    public const int CometDrops = 7;
    public const float KnockbackAt = 23.75f;
    public const float LastTowersAt = 26.69f;
    // UNVERIFIED: when the fire and ice void zones go away. All three kills soak the last towers 6y
    // from where a void zone was, so they are gone by then.
    public const float VoidzonesEndAt = 21.0f;
    public const float ZoneVisualsEndAt = KnockbackAt - 0.1f;
    // Whether the void zones still hurt; set by the scenario (they stay drawn to ZoneVisualsEndAt).
    public bool ZonesHurt { get; internal set; }

    public const float OuterTower = 18f;
    public const float InnerTower = 6f;
    public const float StakeRadius = 12f;

    // Outer towers are cardinal or ±30°, with one or two per quadrant; the remaining towers
    // occupy distinct inner intercardinals.
    public IReadOnlyList<float> OuterTowers { get; }
    public IReadOnlyList<float> InnerTowers { get; }
    public bool PreyOnSupports { get; }
    public IReadOnlyList<PartyRole> Prey { get; }

    public DragonsongP2SanctityMeteorsState(Rng rng)
    {
        var doubledCount = rng.NextBool() ? 1 : 2;
        var doubled = Enumerable.Range(0, 4).OrderBy(_ => rng.Next(int.MaxValue)).Take(doubledCount).ToHashSet();
        var outer = new List<float>();
        for (var q = 0; q < 4; q++)
            outer.AddRange(new[] { -30f, 0f, 30f }.OrderBy(_ => rng.Next(int.MaxValue)).Take(doubled.Contains(q) ? 2 : 1).Select(o => (q * 90f + o + 360f) % 360f));
        OuterTowers = outer;
        InnerTowers = new[] { 45f, 135f, 225f, 315f }.OrderBy(_ => rng.Next(int.MaxValue)).Take(4 - doubledCount).ToArray();
        PreyOnSupports = rng.NextBool();
        var pool = PreyOnSupports
            ? new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer }
            : new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps };
        Prey = pool.OrderBy(_ => rng.Next(int.MaxValue)).Take(2).ToArray();
    }

    public bool IsPrey(PartyRole role) => Prey.Contains(role);
    public static bool IsSupport(PartyRole role) => role < PartyRole.MeleeDpsA;
    // Hiemal Storm takes the four players of the class without Prey (UNVERIFIED which class; every
    // kill puts each pair under exactly one storm either way).
    public bool StormTarget(PartyRole role) => IsSupport(role) != PreyOnSupports;

    // Mogu pairs (P2 12m37s): MT/D1 at A (north), H2/D4 at B (east), ST/D2 at C (south), H1/D3 at D
    // (west). The Prey pairs must end up opposite each other on north and south: when they already
    // face each other east-west the whole layout turns a quarter; when they are neighbours one pair
    // trades places with the pair opposite the other.
    public IReadOnlyDictionary<PartyRole, int> Quadrants()
    {
        (PartyRole Support, PartyRole Dps)[] pairs =
        [
            (PartyRole.MainTank, PartyRole.MeleeDpsA), (PartyRole.ShieldHealer, PartyRole.CasterDps),
            (PartyRole.OffTank, PartyRole.MeleeDpsB), (PartyRole.RegenHealer, PartyRole.PhysRangedDps),
        ];
        var quadrantOfPair = new[] { 0, 1, 2, 3 };
        int PreyPair(int i) => Array.FindIndex(pairs, p => p.Support == Prey[i] || p.Dps == Prey[i]);
        var (a, b) = (PreyPair(0), PreyPair(1));
        if (a != b)
        {
            if ((quadrantOfPair[a] + 2) % 4 == quadrantOfPair[b])
            {
                if (quadrantOfPair[a] % 2 == 1) quadrantOfPair = quadrantOfPair.Select(q => (q + 1) % 4).ToArray();
            }
            else
            {
                // Move b's pair to the quadrant opposite a's, swapping with whoever is there.
                var target = (quadrantOfPair[a] + 2) % 4;
                var other = Array.IndexOf(quadrantOfPair, target);
                (quadrantOfPair[b], quadrantOfPair[other]) = (target, quadrantOfPair[b]);
                if (quadrantOfPair[a] % 2 == 1) quadrantOfPair = quadrantOfPair.Select(q => (q + 1) % 4).ToArray();
            }
        }
        var result = new Dictionary<PartyRole, int>();
        for (var i = 0; i < 4; i++)
        {
            result[pairs[i].Support] = quadrantOfPair[i];
            result[pairs[i].Dps] = quadrantOfPair[i];
        }
        return result;
    }
}
