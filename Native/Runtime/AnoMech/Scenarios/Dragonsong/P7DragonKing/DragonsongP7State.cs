using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// One Exaflare's Edge, Akh Morn's Edge or Gigaflare's Edge cycle's rolls.
public sealed record DragonsongP7Cycle(
    float Start,
    // Starting pull direction for a standalone drill, before the first live snapshot.
    bool Up,
    // Each exaflare's forward bearing (its lines go forward and to both sides).
    float[] ExaflareBearings,
    bool[] Ice,
    // Gigaflare spots 14y out, in the order they go off.
    Vector3[] Gigaflares,
    int TowerHits)
{
    private float? exaflareFacing;
    private float? towerFacing;
    private float? gigaflareFacing;
    internal float StartingFacing => Up ? MathF.PI : 0f;
    internal float ExaflareFacing => exaflareFacing ?? StartingFacing;
    internal float TowerFacing => towerFacing ?? ExaflareFacing;
    internal float GigaflareFacing => gigaflareFacing ?? (TowerFacing + MathF.PI);
    internal void SnapshotExaflares(float facing) => exaflareFacing ??= facing;
    internal void SnapshotTowers(float facing) => towerFacing ??= facing;
    internal void SnapshotGigaflares(float facing) => gigaflareFacing ??= facing;

    internal static Vector3 Relative(float facing, float right, float forward)
    {
        var (sin, cos) = MathF.SinCos(facing);
        if (MathF.Abs(sin) < .00001f) sin = 0;
        if (MathF.Abs(cos) < .00001f) cos = 0;
        return new(sin * forward - cos * right, 0, cos * forward + sin * right);
    }

    internal static Vector3[] Triangle(float facing, float radius = 8f) =>
    [
        Relative(facing, -6.93f / 8f * radius, .5f * radius),
        Relative(facing, 6.93f / 8f * radius, .5f * radius),
        Relative(facing, 0, -radius),
    ];

    public Vector3[] Spots => Triangle(ExaflareFacing);
    internal Vector3[] TowerSpots => Triangle(TowerFacing);
    public Vector3 TankTower => Relative(TowerFacing, 0, -8f);
    internal Vector3 Gigaflare(int index) => gigaflareFacing is { } facing
        ? Relative(facing, Gigaflares[index].X, -Gigaflares[index].Z) : Gigaflares[index];
    internal float ExaflareRotation(int origin) => ExaflareFacing - ExaflareBearings[origin] * MathF.PI / 180f;

    // All 183 sets in the two public DSR exports (plus the three reference
    // clears) have a diagonal and exactly one original centre stays clear.
    // Count actual arms, including the missing direction. All-diagonal sets
    // occur. The remaining 212 geometric candidates have no known weights.
    internal bool MatchesExaflarePattern()
    {
        if (ExaflareBearings.All(bearing => bearing % 90f == 0f)) return false;
        var starts = Spots;
        var safe = 0b111;
        for (var step = 1; step < 6; step++)
        foreach (var blast in Explosions(step))
        {
            for (var i = 0; i < starts.Length; i++)
                if (Vector3.DistanceSquared(starts[i], blast) <= 6f * 6f) safe &= ~(1 << i);
            if (safe == 0) return false;
        }
        return safe is 1 or 2 or 4;
    }

    public float ExaflareCastAt => Start + 3.80f;
    // Boss-facing samples in all three clears resume before the last moving
    // flames and the third meteor. The three sets of helper positions stay fixed.
    internal float ExaflareTurnAt => ExaflareCastAt + 10.2f;
    // Action 28060 has a 6.6s native bar and a 0.3s release gap. Across 183
    // sets, 28061 followed that release by 1.958/3.828/5.697/7.567/9.438s.
    public float ExaflareFirstAt => ExaflareCastAt + 6.9f;
    public float Step(int k) => k == 0 ? ExaflareFirstAt : ExaflareFirstAt + 1.958f + (k - 1) * 1.87f;
    public float InOut1At => Start + 10.95f;
    public float[] TrinityA => [Start + 19.03f, Start + 23.05f];
    public float AkhMornCastAt => Start + 25.01f;
    internal float TowerTurnAt => AkhMornCastAt + 13.5f + Shift;
    public float[] TowerAt => [.. Enumerable.Range(0, TowerHits).Select(i => Start + 31.71f + (i == 0 ? 0f : 2.18f + (i - 1) * 1.07f))];
    public float InOut2At => Start + 31.79f;
    private float Shift => (TowerHits - 5) * 1.07f;
    public float[] TrinityB => [TowerAt[^1] + 6.38f, TowerAt[^1] + 10.40f];
    public float GigaflareCastAt => Start + 49.47f + Shift;
    // Both P7C and P7D show the three markers two seconds apart, starting
    // about two seconds into the cast. The three underlying bars start together.
    internal static float GigaflareOmenDelay(int index) => 2f * (index + 1);
    internal float GigaflareTurnAt => GigaflareCastAt + 12.3f;
    public float[] GigaflareAt => [GigaflareCastAt + 9f, GigaflareCastAt + 13f, GigaflareCastAt + 17f];
    public float InOut3At => GigaflareAt[0] + 0.17f;
    public float[] TrinityC => [GigaflareAt[2] + 10.26f, GigaflareAt[2] + 14.28f];
    public float Length => 78.88f + Shift;

    // The last two waves lose arms beyond the arena. A 32y cutoff reproduces
    // all 549 late-wave counts. The observations only bound it to [31.77,32.74].
    private const float ExaflareLimit = 32f;

    public IEnumerable<Vector3> Explosions(int k)
    {
        var starts = Spots;
        for (var i = 0; i < 3; i++)
        {
            if (k == 0) { yield return starts[i]; continue; }
            var facing = ExaflareRotation(i);
            var advance = Relative(facing, 0, 7f * k);
            var side = Relative(facing, 7f * k, 0);
            var forward = starts[i] + advance;
            var left = starts[i] - side;
            var right = starts[i] + side;
            if (forward.LengthSquared() <= ExaflareLimit * ExaflareLimit) yield return forward;
            if (left.LengthSquared() <= ExaflareLimit * ExaflareLimit) yield return left;
            if (right.LengthSquared() <= ExaflareLimit * ExaflareLimit) yield return right;
        }
    }
}

// The Dragon-king from three FFLogs kills (P7 0 = the phase's first event). Three cycles, the later
// ones a tower hit longer (5, 6, 7) and so 1.07s later each. The kills end at 205.31, 208.39 and
// 217.78 (the last mid Morn Afah's Edge, the enrage); here the Dragon-king falls once the last Trinity
// lands, 2.1s before Morn Afah's Edge would begin, and the block holds for his death.
// Each triangle snapshots the holder's facing separately. Only helper arrows, sword colour
// and meteor order are rolled. The distribution of the eight observed arrow angles is unknown.
public sealed class DragonsongP7State
{
    public IReadOnlyList<DragonsongP7Cycle> Cycles { get; }
    public float MornAfahAt => Cycles[2].TowerAt[^1] + 12.68f;
    // DSW2States.P7MornAfahsEdge measures the first helper hit 0.7s after the 10s visual cast.
    internal const float FirstSwordDelay = 10.7f;
    internal const float SwordInterval = 3.2f;
    public float KillAt => MornAfahAt - 2.1f;
    public float EndAt => KillAt + 10f;

    // Mogu's planned baits. Trinity independently picks the actual closest player.
    public static readonly PartyRole[] Catchers =
        [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.RegenHealer, PartyRole.ShieldHealer];

    public DragonsongP7State(Rng rng, DragonsongP7StateOverrides? overrides = null)
    {
        var cycles = new List<DragonsongP7Cycle>();
        var start = 0f;
        // Rejected triples must not reroll any sword, meteor order or later cycle.
        var replacement = rng.Fork("dsr-p7-exaflare-replacement");
        static float[] Bearings(Rng source) => [source.Next(8) * 45f, source.Next(8) * 45f, source.Next(8) * 45f];
        for (var c = 0; c < 3; c++)
        {
            var cycle = new DragonsongP7Cycle(start, c != 0 || overrides?.FirstUp != false,
                Bearings(rng),
                c == 0 && overrides?.FirstIce is { Length: 3 } forcedIce ? forcedIce : [rng.NextBool(), rng.NextBool(), rng.NextBool()],
                rng.Shuffle(DragonsongP7Cycle.Triangle(MathF.PI, 14f)).ToArray(),
                5 + c);
            while (!cycle.MatchesExaflarePattern()) cycle = cycle with { ExaflareBearings = Bearings(replacement) };
            cycles.Add(cycle);
            start += cycle.Length;
        }
        Cycles = cycles;
    }
}
