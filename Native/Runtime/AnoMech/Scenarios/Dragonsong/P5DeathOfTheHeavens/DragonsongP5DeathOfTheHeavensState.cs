using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;

public enum PlaystationShape { Circle, Triangle, Square, Cross }

// The logged trio starts 80s into P5. In Moeshen's Death I diagram Guerrique is twelve:
// Darkscale is on his diameter and the spear and dive cross on the two other line axes.
// Circle goes to two Dooms, cross to two unmarked players, and square and triangle to one of each.
public sealed class DragonsongP5DeathOfTheHeavensState
{
    public const float KnightsOfTheRoundAt = 1.89f;
    public const float DeathCastAt = 5.0f;
    public const float UntargetableAt = 12.0f;
    // Death of the Heavens' cast ends (FFLogs P5 88.96) and Thordan's jump-out timeline starts.
    public const float JumpOutAt = 8.96f;
    public const ushort ThordanJumpOut = 4576; // mon_sp/d1053/hide/mon_sp004
    public const float JumpOutFadedAfter = 4.6f; // its opacity reaches 0 at 4.50s
    public const float GuerriqueRevealAt = 14.1f;
    public const float DeathstormAt = 15.94f;
    public const float DoomAt = 16.8f;
    public const float DoomExpiresAt = 43.0f;
    public const float HeavyImpactCastAt = 18.16f;
    public const float HeavyImpactFirstAt = 24.13f;
    public static readonly float[] HeavyImpactRingAt = [26.04f, 27.90f, 29.77f, 31.63f];
    public const float LinesCastAt = 20.03f;
    public const float LightningStormCastAt = 20.03f;
    public const float LightningStormAt = 26.2f;
    public const float WingsCastAt = 20.03f;
    public const float CleanseCastAt = 26.1f;
    public const float CleansesEndAt = 43.5f;
    public const float TwisterSnapshotAt = 26.7f;
    public const float TwistersActiveAt = 27.4f;
    public const float TwistersEndAt = 32.2f;
    public const float IconsAt = 34.04f;
    public const float HeavensflameCastAt = 34.2f;
    public const float GazeCastAt = 34.2f;
    public const float FaithUnmovingCastAt = 35.3f;
    public const float HolyMeteorCastAt = 35.3f;
    public const float ChainsAt = 38.08f;
    public const float GazeAt = 39.3f;
    public const float HeavensflameAt = 41.8f;
    // P5's end, the same in the three kills up to the HP gate (block time): King Thordan back at the
    // centre, Ancient Quaga, a swing (68.2s), Heavenly Heel. From there all on the slowest kill's clock
    // (JTYX; DSR-FULL-DUTY "P5 → P6 join"): three Ascalon's Mights (157.47/159.12/160.76), the surrender
    // (26215, 167.04, under 3% HP in retail), after which he stays targetable and takes damage for 7.0s
    // (5.59-7.00 in the kills) before going untargetable (174.04); the dragons of P6 targetable at
    // P6ZeroAt (184.32), 10.28s later. Video 2 places the lines and the exit on that P6 anchor: "我认输……"
    // 19.6s and "天真啊，光之使徒……" 10.6s before the dragons (so just before the surrender and with the
    // untargetability), and his model gone about 2.5s after the untargetability. Its own surrender is not
    // readable (frames too blurred). P6's first block takes over DescentLead before P6ZeroAt, as they
    // come down. JTYX's Aetheric Burst (begun 165.62, cut by the surrender) is not cast.
    // Holy Meteor's eight Meteor Circles, a 14y ring (FFLogs), targetable from MeteorsAt; each goes down at
    // the first kill's own time (bearings 0, 45, ... 315) unless the party takes it first. Retail brings
    // Thordan back the moment the last falls (HP-gated; 55.82 then 55.87 here).
    public const float MeteorsAt = 44.8f;
    public const float MeteorWindow = 14.8f;
    public const float MeteorRadius = 14f;
    public static readonly float[] MeteorDownAt = [48.54f, 48.81f, 54.98f, 55.82f, 55.82f, 51.43f, 53.43f, 48.67f];
    public const float ReturnAt = 55.87f;
    public const float FinaleQuagaCastAt = 58.05f;
    public const float FinaleHeelCastAt = 70.2f;
    public static readonly float[] FinaleMightAt = [77.47f, 79.12f, 80.76f];
    public const float DefeatAt = 87.04f;
    public const float UntargetableAfterDefeat = 7.0f;
    public const float SurrenderUntargetableAt = DefeatAt + UntargetableAfterDefeat;
    public const float WarpOutAfter = 2.5f;
    public const float P6ZeroAt = 104.32f;
    public const float YieldAt = P6ZeroAt - 19.6f;
    public const float NaiveAt = P6ZeroAt - 10.6f;
    public const float NextPhaseAt = P6ZeroAt - P6Dragons.DragonsongP6State.DescentLead;

    public const float GuerriqueOffset = 9f;
    public const float ThordanRadius = 25f;

    // Side of the canonical east/west strategy, before turning it for a north/south pull.
    public int GuerriqueSide { get; }
    public bool NorthSouth { get; }
    public float GuerriqueBearing => ((GuerriqueSide > 0 ? 90 : 270) + (NorthSouth ? 90 : 0)) % 360;
    public float SpearBearing { get; }
    public float DiveBearing { get; }
    public float DarkscaleBearing { get; }
    public float VidofnirBearing { get; }
    internal Vector3 Orient(Vector3 at) => NorthSouth ? new(-at.Z, at.Y, at.X) : at;
    internal Vector3 Unorient(Vector3 at) => NorthSouth ? new(at.Z, at.Y, -at.X) : at;
    public float ThordanBearing { get; }
    public float EyeBearing { get; }
    public IReadOnlySet<PartyRole> Dooms { get; }
    public IReadOnlyDictionary<PartyRole, PlaystationShape> Shapes { get; private set; }
    private readonly HashSet<PartyRole> fixedShapes = [];
    private readonly Rng circleTies;

    // Death II picks the two Dooms furthest apart from each other. On the
    // horizontal lineup these are the two ends, even if the entire row is
    // off-centre. Preserve any explicit shape drills and break ties by seed.
    internal void SnapshotCircles(Func<PartyRole, Vector3?> position)
    {
        var previous = Dooms.Where(r => Shapes[r] == PlaystationShape.Circle).OrderBy(r => r).ToArray();
        if (previous.Length != 2 || previous.All(fixedShapes.Contains)) return;
        var available = Dooms.Where(r => !fixedShapes.Contains(r) || previous.Contains(r)).OrderBy(r => r).ToArray();
        var positions = available.ToDictionary(r => r, position);
        if (positions.Values.Any(p => p == null)) return;
        var candidates = new List<PartyRole[]>();
        var best = -1f;
        for (var i = 0; i < available.Length; i++)
        for (var j = i + 1; j < available.Length; j++)
        {
            var a = available[i];
            var b = available[j];
            if (previous.Any(r => fixedShapes.Contains(r) && r != a && r != b)) continue;
            var distance = Vector3.DistanceSquared(positions[a]!.Value, positions[b]!.Value);
            if (distance < best) continue;
            if (distance > best) candidates.Clear();
            best = distance;
            candidates.Add([a, b]);
        }
        var next = candidates.Count == 1 ? candidates[0] : candidates[circleTies.Next(candidates.Count)];
        if (next.SequenceEqual(previous)) return;
        var shapes = Shapes.ToDictionary();
        foreach (var (outgoing, incoming) in previous.Except(next).Zip(next.Except(previous)))
            (shapes[outgoing], shapes[incoming]) = (shapes[incoming], shapes[outgoing]);
        Shapes = shapes;
    }

    public DragonsongP5DeathOfTheHeavensState(Rng rng, DragonsongP5DeathOfTheHeavensStateOverrides? overrides = null,
        Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        overrides ??= new();
        circleTies = rng.Fork("dsr-p5-circle-ties");
        GuerriqueSide = (overrides.GuerriqueEast ?? rng.NextBool()) ? 1 : -1;
        NorthSouth = !overrides.GuerriqueEast.HasValue && rng.NextBool();
        float Bearing(float offset) => (GuerriqueBearing + offset) % 360f;
        float[] lanes = [60, 120, 240, 300];
        var spear = rng.Next(lanes.Length);
        SpearBearing = Bearing(lanes[spear]);
        DiveBearing = Bearing(lanes[(spear + (rng.NextBool() ? 1 : 3)) % lanes.Length]);
        DarkscaleBearing = Bearing(rng.NextBool() ? 180 : 0);
        var markers = Enumerable.Range(0, 8).Select(i => i * 45f).Where(a => a != DarkscaleBearing).ToArray();
        var vidofnir = markers.Where(a => a != overrides.ThordanBearing && a != overrides.EyeBearing).ToArray();
        VidofnirBearing = vidofnir[rng.Next(vidofnir.Length)];
        var thordan = markers.Where(a => a != VidofnirBearing && a != overrides.EyeBearing).ToArray();
        ThordanBearing = overrides.ThordanBearing ?? thordan[rng.Next(thordan.Length)];
        var eyes = new[] { 135f, 180f, 225f }.Select(a => (ThordanBearing + a) % 360f)
            .Where(a => a != VidofnirBearing && a != DarkscaleBearing).ToArray();
        EyeBearing = overrides.EyeBearing ?? eyes[rng.Next(eyes.Length)];
        var roles = Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        Dooms = (overrides.Dooms is { Count: 4 } d ? d : roles.Take(4)).ToHashSet();
        if (overrides.Shapes is { Count: 8 } s)
            Shapes = s;
        else
        {
            var dooms = Dooms.OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
            var others = Enum.GetValues<PartyRole>().Where(r => !Dooms.Contains(r)).OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
            Shapes = new Dictionary<PartyRole, PlaystationShape>
            {
                [dooms[0]] = PlaystationShape.Circle, [dooms[1]] = PlaystationShape.Circle,
                [dooms[2]] = PlaystationShape.Triangle, [others[0]] = PlaystationShape.Triangle,
                [dooms[3]] = PlaystationShape.Square, [others[1]] = PlaystationShape.Square,
                [others[2]] = PlaystationShape.Cross, [others[3]] = PlaystationShape.Cross,
            };
        }
        if (targets?.Has("p5.doom") == true)
        {
            Dooms = targets.Roles("p5.doom").ToHashSet();
            Shapes = targets.Shapes<PlaystationShape>("p5.shape");
            fixedShapes.UnionWith(Dooms.Where(r => targets.IsPinned("p5.shape", (int)r)));
        }
        else if (overrides.Shapes is { Count: 8 }) fixedShapes.UnionWith(Dooms);
    }
}
