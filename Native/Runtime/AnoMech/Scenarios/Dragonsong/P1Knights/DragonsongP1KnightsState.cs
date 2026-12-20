using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

public enum PlaystationShape { Circle, Triangle, Square, Cross }

// Everything one P1 pull rolls. The timeline and the strategy read the same instance.
public sealed class DragonsongP1KnightsState
{
    // Who Ser Adelphel tethers first; a tank takes it over by stepping into the beam. UNVERIFIED that
    // retail only picks non-tanks.
    public PartyRole ShieldBashFirstHolder { get; }

    // Heavensblaze's stack target, never the bashed tank (BossMod's Heavensblaze component).
    public PartyRole HeavensblazeTarget { get; }

    // The four marked for the first Hyperdimensional Slash; the other four take the second.
    public IReadOnlyList<PartyRole> FirstSlashMarked { get; }
    public IReadOnlyList<PartyRole> SecondSlashMarked { get; }
    public PartyRole FirstConeTarget { get; }
    public PartyRole SecondConeTarget { get; }

    // Shining Blade: the cardinal Ser Adelphel appears at (bearing in degrees), and which way the
    // first charge turns from it.
    public float AdelphelBearing { get; }
    public bool FirstChargeClockwise { get; }

    // Heavensflame: two players per shape, each pair tethered.
    public IReadOnlyDictionary<PartyRole, PlaystationShape> Playstation { get; }

    internal bool ExecutionReleased { get; set; }
    public bool FullDimension { get; }

    public DragonsongP1KnightsState(Rng rng, DragonsongP1KnightsStateOverrides overrides,
        Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        var roles = Enum.GetValues<PartyRole>();
        var nonTanks = roles.Where(r => r is not (PartyRole.MainTank or PartyRole.OffTank)).ToArray();
        // Every roll draws whether overridden or not, so pinning one leaves the others unchanged.
        var holder = nonTanks[rng.Next(nonTanks.Length)];
        var blaze = nonTanks[rng.Next(nonTanks.Length)];
        ShieldBashFirstHolder = overrides.ShieldBashFirstHolder ?? holder;
        HeavensblazeTarget = overrides.HeavensblazeTarget ?? blaze;

        var shuffled = roles.OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        var first = overrides.FirstSlashMarked ?? shuffled.Take(4).ToArray();
        FirstSlashMarked = first.OrderBy(r => r).ToArray();
        SecondSlashMarked = roles.Except(first).OrderBy(r => r).ToArray();

        var cardinal = rng.Next(4);
        var clockwise = rng.NextBool();
        AdelphelBearing = (overrides.AdelphelCardinal ?? cardinal) * 90f;
        FirstChargeClockwise = overrides.FirstChargeClockwise ?? clockwise;

        // By role, as the Mogu board pairs them: cross a tank and a healer, square the other tank and a
        // DPS, triangle the other healer and a DPS, circle the last two DPS.
        var tanks = new[] { PartyRole.MainTank, PartyRole.OffTank }.OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        var healers = new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer }.OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        var dps = new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps }.OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        Playstation = overrides.Playstation ?? new Dictionary<PartyRole, PlaystationShape>
        {
            [tanks[0]] = PlaystationShape.Cross, [healers[0]] = PlaystationShape.Cross,
            [tanks[1]] = PlaystationShape.Square, [dps[0]] = PlaystationShape.Square,
            [healers[1]] = PlaystationShape.Triangle, [dps[1]] = PlaystationShape.Triangle,
            [dps[2]] = PlaystationShape.Circle, [dps[3]] = PlaystationShape.Circle,
        };

        var full = rng.NextBool();
        FullDimension = overrides.FullDimension ?? full;
        FirstConeTarget = SecondSlashMarked[rng.Next(SecondSlashMarked.Count)];
        SecondConeTarget = FirstSlashMarked[rng.Next(FirstSlashMarked.Count)];
        if (targets == null) return;
        if (targets.Has("p1.shield")) ShieldBashFirstHolder = targets.One("p1.shield");
        if (targets.Has("p1.blaze")) HeavensblazeTarget = targets.One("p1.blaze");
        if (targets.Has("p1.slash"))
        {
            FirstSlashMarked = targets.Roles("p1.slash", "1");
            SecondSlashMarked = targets.Roles("p1.slash", "2");
            FirstConeTarget = targets.One("p1.cone", "1");
            SecondConeTarget = targets.One("p1.cone", "2");
        }
        if (targets.Has("p1.shape")) Playstation = targets.Shapes<PlaystationShape>("p1.shape");
    }

    // Where the first charge ends: a quarter turn around the wall from Ser Adelphel.
    public float FirstChargeBearing => AdelphelBearing + (FirstChargeClockwise ? 90f : -90f);

    // The path runs Adelphel -> first end -> its opposite -> Adelphel's opposite -> back, with a sphere
    // between each pair of walls: the diagonal between Adelphel and the first end, and its opposite,
    // are covered. This diagonal and its opposite (SafeDiagonal + 180) are not.
    public float SafeDiagonal => (AdelphelBearing + FirstChargeBearing) / 2f + 90f;
}
