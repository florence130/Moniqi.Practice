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
    // The ground effects disappear with Faith Unmoving (Moeshen, Sanctity III).
    public const float VoidzonesEndAt = KnockbackAt;


    public const float OuterTower = 18f;
    public const float InnerTower = 6f;
    public const float StakeRadius = 12f;

    // Outer towers are cardinal or ±30°, with one or two per quadrant; the remaining towers
    // occupy distinct inner intercardinals.
    public IReadOnlyList<float> OuterTowers { get; }
    public IReadOnlyList<float> InnerTowers { get; }
    public bool PreyOnSupports { get; }
    public IReadOnlyList<PartyRole> Prey { get; }

    public DragonsongP2SanctityMeteorsState(Rng rng, Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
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
        if (targets?.Has("p2.meteor") == true)
        {
            Prey = targets.Roles("p2.meteor");
            PreyOnSupports = IsSupport(Prey[0]);
        }
    }

    public bool IsPrey(PartyRole role) => Prey.Contains(role);
    public static bool IsSupport(PartyRole role) => role < PartyRole.MeleeDpsA;
    // Hiemal Storm takes the four players of the class without Prey (UNVERIFIED which class; every
    // kill puts each pair under exactly one storm either way).
    public bool StormTarget(PartyRole role) => IsSupport(role) != PreyOnSupports;

    public IReadOnlyDictionary<PartyRole, int> Quadrants()
        => DragonsongP2SanctityMeteorsMoguAi.MeteorGroups(Prey);
}
