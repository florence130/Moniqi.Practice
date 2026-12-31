using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P1;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    internal IEnumerable<EncounterSupport90> LoopSupport(float clock, bool continuous)
    {
        if (clock is >= 1 and < 20 && Holder is { } main)
        {
            if (clock is >= 1 and < 4 && Role.IsTank())
                yield return new(7531, WeaveOnly: true);
            if (main == Source && clock is >= 2 and < 5 && Tank.Short is > 0 and var shortAction)
                yield return new(shortAction);
            if (Job == WhiteMage && clock is >= 1 and < 4)
                yield return new(25861, Recipient: main);
            if (Job == WhiteMage && clock is >= 13 and < 16)
                yield return new(7432, Recipient: main);
        }

        if (Job == WhiteMage)
        {
            if (clock is >= 15 and < 17.6f &&
                Injured(.75f, includeShields: true) ||
                continuous && clock is >= 59 and < 61)
                yield return new(133);
            if (clock is >= 37 and < 39)
                yield return new(7433);
            if (clock is >= 39 and < 42 or >= 48 and < 51 || continuous && clock is >= 61 and < 63.9f)
                yield return new(16534);
        }
        if (Job == Scholar)
        {
            // The fairy returns before the first Whispering Dawn at 36s.
            if (clock is >= .35f and < 2.2f)
                yield return new(3587, WeaveOnly: true);
            if (clock is >= 15 and < 17.6f)
                yield return new(186);
            if (clock is >= 36 and < 39)
                yield return new(16537);
            if (clock is >= 39 and < 42 or >= 48 and < 51)
                yield return new(3583);
            if (clock is >= 46 and < 49)
                yield return new(16543);
        }
    }

    internal IEnumerable<EncounterSupport90> PantokratorSupport(float time)
    {
        var first = new TopMissileWave(0).HitAt;
        return Job switch
        {
            19 or 21 or 32 or 37 => PantokratorTank(time),
            WhiteMage => PantokratorWhiteMage(time, first),
            Scholar => PantokratorScholar(time, first),
            Sage => PantokratorSage.At(time),
            23 or 31 or 38 when time >= first + 4 && time < first + 7 => [new(Ranged)],
            _ => []
        };
    }

    private IEnumerable<EncounterSupport90> PantokratorTank(float time)
    {
        if (Role == PartyRole.MainTank && time is >= 14 and < 17 ||
            Role == PartyRole.OffTank && time is >= 27 and < 30)
            yield return new(7535);
        if (Role == PartyRole.MainTank && time is >= 21 and < 23 ||
            Role == PartyRole.OffTank && time is >= 31 and < 34)
            yield return new(Tank.Party);
        if (time is >= 43 and < 45 && Job is 19 or 21)
            yield return new(Tank.Invulnerability);
        if (time is >= 40 and < 42 && Job is not (19 or 21))
            yield return new(7531);
        if (time is >= 43.3f and < 46)
            yield return new(Tank.Short);
    }

    private static IEnumerable<EncounterSupport90> PantokratorWhiteMage(float time, float first)
    {
        if (time is >= 1 and < 3.7f)
            yield return new(133);
        if (time is >= 3.7f and < 6.4f)
            yield return new(16534);
        if (time is >= 9 and < 12)
            yield return new(3569, Vector3.Zero);
        if (time >= first - 1.6f && time < first + 1.6f)
            yield return new(25862, Vector3.Zero);
        if (time >= first + 1.6f && time < first + 5)
            yield return new(16536);
        if (time is >= 18 and < 21 or >= 24 and < 27 or >= 30 and < 33 or >= 36 and < 39)
            yield return new(16534);
        if (time is >= 29.8f and < 33)
            yield return new(7433);
    }

    private static IEnumerable<EncounterSupport90> PantokratorScholar(float time, float first)
    {
        if (time is >= 2.2f and < 5)
            yield return new(186);
        if (time is >= 8 and < 11)
            yield return new(166);
        if (time >= first - 4 && time < first - .5f)
            yield return new(16545);
        if (time is >= 19 and < 22)
            yield return new(188, Vector3.Zero);
        if (time is >= 25 and < 28)
            yield return new(16542);
        if (time is >= 30 and < 34)
            yield return new(3583);
        if (time >= first - 1 && time < first + 2)
            yield return new(25868);
        if (time >= first && time < first + 2.2f || time >= first + 11 && time < first + 13.2f)
            yield return new(16546);
    }

    private static readonly Schedule PantokratorSage = new(
        new(2.5f, 5, 24302),
        new(5, 7.5f, 24310),
        new(7.5f, 10, 24298),
        new(10, 13, 24311));
}
