using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

public enum DragonGlow { Both, Nidhogg, Hraesvelgr }

// Nidhogg and Hraesvelgr from three FFLogs kills (P6 0 = the phase's first event; times are the logs').
// Nidhogg holds (-22, 0), Hraesvelgr (22, 0). Mortal Vow goes on a DPS at 25.49s and passes every
// 34.0s (59.48, 93.53, 127.58, 161.65), the giver Mortal Atonement for 100s; Mogu's order is the
// poisoned DPS, MT, ST, then D1/D2 (logged). Rolled per run: both Wyrmsbreaths' tethers (three fire to
// Nidhogg, three ice to Hraesvelgr, on non-tanks) and glows, both Hallowed Wings' side and near/far,
// the first Cauterize's lane, the Wroth Flames orbs (four possible second-wave quadrants), Akh Morn's
// target, the Spreading/Entangled Flames, and Hot Tail or Hot Wing each time.
public sealed class DragonsongP6State
{
    // Wyrmsbreath I to Hallowed Wings I.
    public const float Tethers1At = 11.14f;
    public const float Wyrmsbreath1CastAt = 11.23f;
    public const float Breaths1At = 18.32f;
    public const float VowApplyAt = 25.49f;
    public const float AkhAfah1CastAt = 28.65f;
    public const float AkhAfah1At = 36.86f;
    public const float Wings1CastAt = 42.47f;
    public const float CauterizeNCastAt = 46.04f;
    public const float Wings1At = 51.13f;
    public static readonly float[] PassAt = [59.48f, 93.53f, 127.58f, 161.65f];
    public const float VowSeconds = 34.0f;
    public const float AtonementSeconds = 100f;

    // Wroth Flames.
    public const float WrothCastAt = 62.55f;
    public const float FlamesAt = 66.55f;
    public const float FlamesResolveAt = 89.61f;
    public const float AkhMornCastAt = 67.84f;
    public static readonly float[] AkhMornAt = [75.81f, 77.50f, 79.06f, 80.62f];
    public const float AkhMornPoolVisualDelay = 1.2f;
    // The ground model precedes harmful contact. In 61 clears the last recorded occupants
    // were still inside at +3.614s / +2.670s / +1.829s / +2.094s. These are bounds, not proc times.
    internal const float FirstPoolArmingDelay = 3.8f;
    internal const float RepeatPoolArmingDelay = 2.75f;
    internal const ushort AkhMornBleeding = 2951;
    public const float AkhMornPoolsEndAt = 91f;
    public const float CauterizeHCastAt = 70.92f;
    public static readonly float[] OrbCastAt = [74.17f, 76.17f, 79.15f];
    public const float OrbCast = 5f;
    public const float Tail1CastAt = 82.26f;
    public const float TailAoeCast = 6.5f;
    public const float AkhAfah2CastAt = 97.84f;
    public const float AkhAfah2At = 106.03f;

    // Hallowed Wings II to Touchdown.
    public const float Wings2CastAt = 110.52f;
    public const float Tail2CastAt = 112.53f;
    public const float Wings2At = 119.16f;
    public const float Tethers2At = 131.47f;
    public const float Wyrmsbreath2CastAt = 131.55f;
    public const float Breaths2At = 138.64f;
    public const float BurnSeconds = 11f;
    public const float PyreticAt = 149.6f;
    public const float PyreticEndAt = 152.1f;
    public const float LanesMoveAt = 144.5f;
    public const float CauterizeBothCastAt = 146.17f;
    internal const float DiveTickSeconds = 3f;
    internal const uint DiveTickDamage = 20_000;
    internal const int DiveTickCount = 9;
    public const float TouchdownAt = 157.28f;
    public const float TouchdownAoeAt = 158.17f;
    public const float RevengeCastAt = 159.42f;
    public const float TouchdownTargetableAt = 158.22f;
    // The dragons' own timelines (m0755 TMBs), fitted to the logs' targetability. show/mon_sp001
    // (4561) lands a dragon in 2.33s: video 2 has them coming down from P6 -2.8 to -0.3, before
    // they are targetable at 0, so the first block runs DescentLead ahead of P6 0. A take-off leaves
    // the model faded out. The logs make the dragon untargetable 3.67s after it starts and targetable
    // at its next spot 4.86s after (Nidhogg 40.65/41.85, Hraesvelgr 65.53/66.68, both 143.67/144.88):
    // it is moved unseen and shown there again. Video 2 shows Nidhogg at his lane's end at 45.
    // A dive (Cauterize's hide/mon_sp001/003) also fades the dragon out; it is untargetable as it
    // lands and targetable at home 3.08s (Nidhogg, 54.08) or 5.21s (Hraesvelgr, 81.11) later.
    public const float DescentLead = 2.4f;
    public const float NidhoggTakesOffAt = 36.99f;
    public const float HraesvelgrTakesOffAt = 61.83f;
    public const float BothTakeOffAt = 140.0f;
    public const float TakeOffHides = 3.67f;
    public const float TakeOffShows = 4.86f;
    public const float CauterizeLands = 4.96f;
    public const float NidhoggHomeAfterDive = 3.08f;
    public const float HraesvelgrHomeAfterDive = 5.21f;
    public static readonly float[] OrbBirthAt = [66.85f, 68.87f, 72.06f];
    // P6 to P7 on the first kill's clock: the dragons fall (HP-gated; 172.17 and 173.42 there), the
    // eyes and Estinien come at 182.41 and Alphinaud at 188.53 (stage cues), King Thordan stands 12y
    // north from 190.45, Shockwave 199.44, the eyes fly into him at 201.31, he becomes the Dragon-king
    // with Alternative End at 215.13, and P7 begins at 224.66.
    public const float NidhoggFallsAt = 172.17f;
    public const float HraesvelgrFallsAt = 173.42f;
    // Hraesvelgr's HP runs out 2.06s before his death is logged (171.67/173.73 and 167.87/169.93 in
    // two kills), and his thanks come just after it; Nidhogg's death is never logged: he goes
    // untargetable as his HP runs out and leaves with his own timeline (hide/mon_sp006, 4578, the
    // dying roar), not the death animation Hraesvelgr plays.
    public const float HraesvelgrDownAt = HraesvelgrFallsAt - 2.06f;
    // (moeshen p7a, the logs, video 2) Estinien and Alphinaud come in with the eyes beside Estinien,
    // each tethered to him (176.19); Alphinaud calls Estinien (177.9), who cries out (181.8), and his
    // Resentment hits everyone (183.7) as the eyes grow and move 10y to either side (29050, 182.41);
    // Alphinaud attacks the left eye (188.53); Thordan comes down at the north edge; Shockwave hits at
    // 199.6; the eyes fly into him (201.31) as he absorbs them and transforms (TransformAt); Alphinaud
    // carries Estinien off (204.4); Alternative End hits at 215.31; the screen whites out and shatters
    // onto P7's floor (video 2 at 216-219); the Dragon-king appears in the middle as P7 begins. The
    // yells' times are their chat lines in video 2.
    public const float EyesAt = 176.0f;
    public const float EyeTethersAt = 176.19f;
    public const float CallEstinienAt = 177.9f;
    public const float EstinienCryAt = 181.8f;
    public const float EyesMoveAt = 182.41f;
    public const float ResentmentHitsAt = 183.7f;
    public const float ThatIsThordanAt = 195.0f;
    public const float FusionPathAt = 200.4f;
    // No log line marks the transformation; it was read from the two timelines' TMBs and placed on
    // video 2. King Thordan's hide/mon_sp002 and the Dragon-king's hide/mon_sp001 hold three nodes
    // (C093) at the same offsets (13.83, 15.00, 23.33s), so they start together, when Thordan appears:
    // his model fades in at +0.1s under a light pillar (+0.33s; video 190.8); the magenta sweep (+8.4s)
    // comes just before Shockwave (198.6); the red glow at +11.17s (201.6) as the eyes fly in; the
    // Dragon-king's crystal model fades in at +15.17s (205.6); the slash at +24.17s (214.6) as Thordan
    // fades out (+24.47s, with Alternative End); the shatter at +28.67s (219.1) after the Dragon-king
    // fades out (+27.30s). Batch w started them at 201.4 and every one of these came 10.95s late.
    public const float TransformAt = KingThordanAt;
    // The poet's dark box in video 2.
    public const float NarrationAt = 220.5f;
    // Each eye casts 25587 at King Thordan (logged 201.31/201.49): its hide timeline (mon_sp005) flies
    // it into him, which video 2 shows from about 202.0 to 202.8. The tethers are gone by 201.5.
    // In game the eye merges into Thordan 1.8s after its cast, and its model comes back at its own
    // spot just after that, so it is removed then.
    public const float LeftEyeFliesAt = 201.31f;
    public const float RightEyeFliesAt = 201.49f;
    public const float EyeFlightSeconds = 1.8f;
    public const float CarryEstinienAt = 204.4f;
    public const float AlliesLeaveAt = 205.0f;
    public const float KingThordanAt = 190.45f;
    public const float ShockwaveAt = 199.44f;
    public const float AlternativeEndAt = 215.13f;
    public const float FloorChangesAt = 217.0f;
    public const float EndAt = 224.66f;

    public const float WyrmsbreathCast = 6.3f;
    public const float SwirlingCast = 7.0f;
    public const float WingsCast = 7.5f;

    public static readonly Vector3 Nidhogg = new(-22, 0, 0);
    public static readonly Vector3 Hraesvelgr = new(22, 0, 0);

    // Reference placement for each of the four observed second-wave quadrants: three orbs a set, set 1 by the centre, sets 2 and 3 in
    // opposite quadrants.
    public static readonly Vector3[][][] OrbLayouts =
    [
        [[new(6, 0, -6), new(0, 0, 6), new(-6, 0, 0)], [new(-7, 0, 19), new(-13, 0, 13), new(-19, 0, 7)], [new(19, 0, -13), new(13, 0, -7), new(7, 0, -19)]],
        [[new(6, 0, -6), new(0, 0, 6), new(-6, 0, 0)], [new(19, 0, 7), new(13, 0, 19), new(7, 0, 13)], [new(-7, 0, -13), new(-13, 0, -7), new(-19, 0, -19)]],
        [[new(6, 0, 0), new(0, 0, -6), new(-6, 0, 6)], [new(-7, 0, -13), new(-13, 0, -19), new(-19, 0, -7)], [new(19, 0, 13), new(13, 0, 7), new(7, 0, 19)]],
        [[new(-6, 0, 0), new(0, 0, -6), new(6, 0, 6)], [new(7, 0, -19), new(13, 0, -7), new(19, 0, -13)], [new(-19, 0, 7), new(-13, 0, 13), new(-7, 0, 19)]],
    ];

    // true = fire (Nidhogg), false = ice (Hraesvelgr); six non-tanks each time.
    public IReadOnlyDictionary<PartyRole, bool> Tethers1 { get; }
    public IReadOnlyDictionary<PartyRole, bool> Tethers2 { get; }
    public DragonGlow Glow1 { get; }
    public DragonGlow Glow2 { get; }
    public PartyRole VowFirst { get; }
    internal DragonsongP6Vows Vows { get; } = new();
    public PartyRole FirstDarkAfah { get; }
    public PartyRole SecondDarkAfah { get; }
    // Who holds Mortal Vow from each step: first, after pass 1..4.
    public IReadOnlyList<PartyRole> VowChain { get; }
    // Hallowed Wings: Hraesvelgr's left wing (the south half) or right (north); near or far plumes.
    public bool Wings1Left { get; }
    public bool Wings1Far { get; }
    public bool Wings2Left { get; }
    public bool Wings2Far { get; }
    // The first Cauterize: Nidhogg's lane east (+1) or west (-1) of the centre, diving from the
    // north (-1) or south (+1).
    public int CauterizeLane { get; }
    public int CauterizeFrom { get; }
    public int OrbLayout { get; }
    public Vector3[][] Orbs { get; }
    public int WrothLane { get; }
    public int WrothFrom { get; }
    public int FinalNidhoggSide { get; }
    public PartyRole AkhMornTarget { get; }
    public IReadOnlyList<PartyRole> Spreading { get; }
    public IReadOnlyList<PartyRole> Entangled { get; }
    public bool Tail1 { get; }
    public bool Tail2 { get; }

    public DragonsongP6State(Rng rng, DragonsongP6StateOverrides? overrides = null,
        Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        overrides ??= new();
        var nonTanks = Enum.GetValues<PartyRole>().Where(r => r is not (PartyRole.MainTank or PartyRole.OffTank)).ToArray();
        IReadOnlyDictionary<PartyRole, bool> RollTethers() => nonTanks.OrderBy(_ => rng.Next(int.MaxValue))
            .Select((r, i) => (r, i < 3)).ToDictionary(p => p.r, p => p.Item2);
        Tethers1 = overrides.Tethers1 ?? RollTethers();
        Tethers2 = overrides.Tethers2 ?? RollTethers();
        if (targets?.Has("p6.breath1") == true) Tethers1 = nonTanks.ToDictionary(r => r, r => targets.Choice("p6.breath1", (int)r) == "fire");
        if (targets?.Has("p6.breath2") == true) Tethers2 = nonTanks.ToDictionary(r => r, r => targets.Choice("p6.breath2", (int)r) == "fire");
        Glow1 = overrides.Glow1 ?? (DragonGlow)rng.Next(3);
        Glow2 = overrides.Glow2 ?? (DragonGlow)rng.Next(3);
        PartyRole[] dps = [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
        VowFirst = overrides.VowFirst ?? dps[rng.Next(4)];
        if (targets?.Has("p6.vow") == true) VowFirst = targets.One("p6.vow");
        // The first giver's 100s Atonement ends before the last pass, but after the third.
        var d2First = VowFirst == PartyRole.MeleeDpsA;
        VowChain = [VowFirst, PartyRole.MainTank, PartyRole.OffTank,
            d2First ? PartyRole.MeleeDpsB : PartyRole.MeleeDpsA, d2First ? PartyRole.MeleeDpsA : PartyRole.MeleeDpsB];
        // Both healer pairings, including a reversal between the two casts, occur
        // in incoming.tsv. Keep the separate healer rolls off the layout stream.
        PartyRole DarkHealer(string id) => targets?.Has(id) == true ? targets.One(id, "dark")
            : rng.Fork(id).NextBool() ? PartyRole.RegenHealer : PartyRole.ShieldHealer;
        FirstDarkAfah = DarkHealer("p6.afah1");
        SecondDarkAfah = DarkHealer("p6.afah2");
        Wings1Left = overrides.Wings1Left ?? rng.NextBool();
        Wings1Far = overrides.Wings1Far ?? rng.NextBool();
        Wings2Left = overrides.Wings2Left ?? rng.NextBool();
        Wings2Far = overrides.Wings2Far ?? rng.NextBool();
        CauterizeLane = overrides.CauterizeLane ?? (rng.NextBool() ? 1 : -1);
        CauterizeFrom = overrides.CauterizeFrom ?? (rng.NextBool() ? 1 : -1);
        OrbLayout = overrides.OrbLayout ?? rng.Next(OrbLayouts.Length);
        var all = Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        AkhMornTarget = overrides.AkhMornTarget ?? all[0];
        var flames = Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        Spreading = overrides.Spreading ?? flames.Take(4).ToArray();
        Entangled = overrides.Entangled ?? flames.Skip(4).Take(2).ToArray();
        if (targets?.Has("p6.akh") == true) AkhMornTarget = targets.One("p6.akh");
        if (targets?.Has("p6.flames") == true)
        {
            Spreading = targets.Roles("p6.flames", "spread");
            Entangled = targets.Roles("p6.flames", "stack");
        }
        Tail1 = overrides.Tail1 ?? rng.NextBool();
        Tail2 = overrides.Tail2 ?? rng.NextBool();
        var layoutRng = rng.Fork("dsr-p6-dragon-layout");
        WrothLane = overrides.WrothLane ?? layoutRng.Next(3) - 1;
        WrothFrom = overrides.WrothFrom ?? layoutRng.NextSign();
        FinalNidhoggSide = overrides.FinalNidhoggSide ?? layoutRng.NextSign();
        Orbs = OrbLayouts[OrbLayout].Select(wave =>
        {
            var columns = wave.Select(orb => orb.X);
            var ordered = overrides.OrbLayout.HasValue ? columns : layoutRng.Shuffle(columns);
            return wave.Zip(ordered, (orb, x) => orb with { X = x }).ToArray();
        }).ToArray();
    }

    public bool Unmarked(PartyRole role) => !Spreading.Contains(role) && !Entangled.Contains(role);
}
