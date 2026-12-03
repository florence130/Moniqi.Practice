using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// One Exaflare's Edge, Akh Morn's Edge or Gigaflare's Edge cycle's rolls.
public sealed record DragonsongP7Cycle(
    float Start,
    // The three spots 8y out: south and the two north intercardinals ("up"), or north and the two south.
    bool Up,
    // Each exaflare's forward bearing (its lines go forward and to both sides).
    float[] ExaflareBearings,
    bool[] Ice,
    // Gigaflare spots 14y out, in the order they go off.
    Vector3[] Gigaflares,
    int TowerHits)
{
    public Vector3[] Spots => Up
        ? [new(-6.93f, 0, -4f), new(6.93f, 0, -4f), new(0, 0, 8f)]
        : [new(6.93f, 0, 4f), new(-6.93f, 0, 4f), new(0, 0, -8f)];
    // The tanks' tower is the one on the north-south axis.
    public Vector3 TankTower => Spots[2];

    public float ExaflareCastAt => Start + 3.80f;
    public float ExaflareFirstAt => Start + 10.68f;
    public float Step(int k) => ExaflareFirstAt + k * 1.9f;
    public float InOut1At => Start + 10.95f;
    public float[] TrinityA => [Start + 19.03f, Start + 23.05f];
    public float AkhMornCastAt => Start + 25.01f;
    public float[] TowerAt => [.. Enumerable.Range(0, TowerHits).Select(i => Start + 31.71f + (i == 0 ? 0f : 2.18f + (i - 1) * 1.07f))];
    public float InOut2At => Start + 31.79f;
    private float Shift => (TowerHits - 5) * 1.07f;
    public float[] TrinityB => [TowerAt[^1] + 6.38f, TowerAt[^1] + 10.40f];
    public float GigaflareCastAt => Start + 49.47f + Shift;
    public float[] GigaflareAt => [GigaflareCastAt + 9f, GigaflareCastAt + 13f, GigaflareCastAt + 17f];
    public float InOut3At => GigaflareAt[0] + 0.17f;
    public float[] TrinityC => [GigaflareAt[2] + 10.26f, GigaflareAt[2] + 14.28f];
    public float Length => 78.88f + Shift;

    // Every explosion of step k: the three starts first, then each start's three lines 7y a step.
    public IEnumerable<Vector3> Explosions(int k)
    {
        for (var i = 0; i < 3; i++)
        {
            if (k == 0) { yield return Spots[i]; continue; }
            foreach (var turn in new[] { 0f, -90f, 90f })
                yield return Spots[i] + Bearing(ExaflareBearings[i] + turn, 7f * k);
        }
    }
}

// The Dragon-king from three FFLogs kills (P7 0 = the phase's first event). Three cycles, the later
// ones a tower hit longer (5, 6, 7) and so 1.07s later each. The kills end at 205.31, 208.39 and
// 217.78 (the last mid Morn Afah's Edge, the enrage); here the Dragon-king falls once the last Trinity
// lands, 2.1s before Morn Afah's Edge would begin, and the block holds for his death.
// Logged: the 8y triangle up or down per cycle (exaflare starts and towers together), the 14y
// gigaflare triangle and its order, Flames (out) or Ice (in) each time. UNVERIFIED: exaflares'
// forward bearings drawn from the eight compass points (the logs show several) and re-rolled until
// the party can stand somewhere through them, Gigaflare's falloff fatal inside 10y.
public sealed class DragonsongP7State
{
    public IReadOnlyList<DragonsongP7Cycle> Cycles { get; }
    public float MornAfahAt => Cycles[2].TowerAt[^1] + 12.68f;
    // DSW2States.P7MornAfahsEdge measures the first helper hit 0.7s after the 10s visual cast.
    internal const float FirstSwordDelay = 10.7f;
    internal const float SwordInterval = 3.2f;
    public float KillAt => MornAfahAt - 2.1f;
    public float EndAt => KillAt + 10f;

    // Trinity's nearest non-tank, in turn.
    public static readonly PartyRole[] Catchers =
        [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.RegenHealer, PartyRole.ShieldHealer];

    public DragonsongP7State(Rng rng, Func<DragonsongP7Cycle, bool> solvable, DragonsongP7StateOverrides? overrides = null)
    {
        var cycles = new List<DragonsongP7Cycle>();
        var start = 0f;
        for (var c = 0; c < 3; c++)
        {
            DragonsongP7Cycle cycle;
            var tries = 0;
            do
            {
                var up = c == 0 && overrides?.FirstUp is { } forcedUp ? forcedUp : rng.NextBool();
                var gigaUp = rng.NextBool();
                Vector3[] giga = gigaUp
                    ? [new(0, 0, -14f), new(-12.12f, 0, 7f), new(12.12f, 0, 7f)]
                    : [new(0, 0, 14f), new(12.12f, 0, -7f), new(-12.12f, 0, -7f)];
                cycle = new DragonsongP7Cycle(start, up,
                    [rng.Next(8) * 45f, rng.Next(8) * 45f, rng.Next(8) * 45f],
                    c == 0 && overrides?.FirstIce is { Length: 3 } forcedIce ? forcedIce : [rng.NextBool(), rng.NextBool(), rng.NextBool()],
                    giga.OrderBy(_ => rng.Next(int.MaxValue)).ToArray(),
                    5 + c);
            } while (!solvable(cycle) && ++tries < 200);
            cycles.Add(cycle);
            start += cycle.Length;
        }
        Cycles = cycles;
    }
}
