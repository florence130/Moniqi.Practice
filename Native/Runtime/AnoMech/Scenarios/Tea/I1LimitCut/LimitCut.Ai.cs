using System;
using System.Numerics;
using static AnoMech.Scenarios.Tea.TeaArena;

namespace AnoMech.Scenarios.Tea.I1LimitCut;

internal sealed partial class LimitCut
{
    private const float InnerRing = 14f;
    private const float OuterRing = 18.4f;
    private const float PairSpacing = 20f;

    private void PlanRoute()
    {
        Move(0, _ => Vector2.Zero, true);
        for (var wave = 0; wave < Blasts.Length; wave++)
        {
            if (wave % 5 == 4) continue;
            var step = wave - wave / 5;
            var time = Blasts[wave] + .06f;
            Move(time, seat => Trail(Array.IndexOf(order, seat), step, time), true);
        }
        for (var pair = 0; pair < Swords.Length; pair++) TurnPair(pair);
        Move(Blasts[^1] + .06f, seat => Array.IndexOf(order, seat) < 6 ? Vector2.Zero : null, true);
    }

    private Vector2? Trail(int number, int step, float time)
    {
        var pair = number / 2;
        var sword = Swords[pair];
        if (time > sword - 1.7f && time < sword + 1.55f) return null;
        var leadingPair = time > Swords[pair % 2] ? pair >= 2 : pair < 2;
        var angle = first + Side(number) + step * 45 - (step == 0 ? 6 : 0);
        if (leadingPair) return Clock(angle - (number % 2) * PairSpacing, InnerRing);
        var otherSword = Swords[(pair + 2) % 4];
        if (time > otherSword - 1.7f && time < otherSword) return null;
        return Clock(angle - (number % 2) * 7, OuterRing);
    }

    private static float Side(int number) => number % 4 < 2 ? 180 : 0;

    private void TurnPair(int pair)
    {
        var time = Swords[pair];
        var odd = order[2 * pair];
        var even = order[2 * pair + 1];
        var axis = first + Side(2 * pair) + (pair switch { 0 => 90, 1 => 135, 2 => 225, _ => 315 });
        Move(time - 1.65f, seat => seat == odd ? Clock(axis, InnerRing) : seat == even ? Clock(axis - PairSpacing, InnerRing) : null, true);
        if (pair < 3)
            Move(time + .1f, seat =>
            {
                var number = Array.IndexOf(order, seat);
                if (number % 4 / 2 != pair % 2 || seat == even || seat == odd) return null;
                if (pair < 2) return Clock(axis + 42 - (number % 2) * PairSpacing, InnerRing);
                return Clock(axis + 42 - (number % 2) * 7, OuterRing);
            }, true);
        Move(time + .85f, seat => seat == odd ? pair == 3 ? Vector2.Zero : Clock(axis + 42, OuterRing) : null, true);
        Move(time + 1.62f, seat => seat == even ? pair == 3 ? Vector2.Zero : Clock(axis + 35, OuterRing) : null, true);
    }
}
