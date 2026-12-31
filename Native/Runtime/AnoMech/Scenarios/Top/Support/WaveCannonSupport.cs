using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P4;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    private static readonly Vector3 South = new(0, 0, 8);

    internal IEnumerable<EncounterSupport90> WaveCannons(float clock)
    {
        if (Role == PartyRole.MainTank && clock is >= 12 and < 15 or >= 49 and < 52 ||
            Role == PartyRole.OffTank && clock is >= 24 and < 27)
            yield return new(7535);
        if (Role == PartyRole.MainTank && clock is >= 1 and < 4.5f ||
            Role == PartyRole.OffTank && clock is >= 35.5f and < 39)
            yield return new(Tank.Party);

        var requests = Job switch
        {
            WhiteMage => WaveWhiteMage(clock),
            Scholar => WaveScholar(clock),
            Sage => WaveSage.At(clock),
            _ => null
        };
        if (requests != null)
            foreach (var request in requests)
                yield return request;
    }

    private IEnumerable<EncounterSupport90> WaveWhiteMage(float clock)
    {
        if (NeedsWaveHealing(clock))
            yield return new(133);

        if (clock is >= 12 and < 14.6f or >= 33 and < 36)
            yield return new(3569, South);
        if (clock is >= 25 and < 28)
            yield return new(7433);
        if (clock is >= 16 and < 19 or >= 36 and < 39 or >= 41 and < 44 ||
            clock is >= 26 and < 29 && !Run.WaitingForRegroup(Source, 16534))
            yield return new(16534);
        if (clock is >= 36.5f and < 38.3f &&
            Injured(.75f, 2, includeShields: true))
            yield return new(124);
    }

    private bool NeedsWaveHealing(float clock)
    {
        return clock switch
        {
            >= 6 and < 8.5f => Party.ActiveMembers().Any(p =>
                p.Health < p.MaxHealth * .85f || p.ConfirmedShieldHp < p.MaxHealth * .1f),
            >= 21 and < 23 => true,
            >= 26.9f and < 29.6f => Injured(.85f, 3),
            >= 43.5f and < 46 => Injured(.85f),
            _ => false
        };
    }

    private IEnumerable<EncounterSupport90> WaveScholar(float clock)
    {
        if (clock is >= 2 and < 5 || clock >= TopP4.BaitAt(1) && clock < TopP4.StackAt(1) - 1.5f)
            yield return new(166);
        if (clock is >= 4 and < 6.5f)
            yield return new(16542);

        if (clock is >= 17 and < 19 or >= 27 and < 29 or >= 37 and < 39 ||
            clock is >= 6 and < 8.5f or >= 49 and < 52 && NeedsBarrier((clock < 10 ? TopP4.FirstProtean : 57) - clock))
            yield return new(186);

        if (clock is >= 12 and < 15 or >= 45 and < 49)
            yield return new(188, South);

        foreach (var request in WaveScholarWindows.At(clock))
            yield return request;

        if (clock >= TopP4.StackAt(1) - 2.8f && clock < TopP4.StackAt(1) - .75f &&
            Injured(.65f, 2, includeShields: true) ||
            clock is >= 30.8f and < 34)
            yield return new(3583);
        if (clock is >= 41 and < 44)
            yield return new(16543);
    }

    private static readonly Schedule WaveScholarWindows = new(
        new(16, 19, 16537),
        new(37, 40, 16537),
        new(19, 22, 16545),
        new(22, 25, 16546),
        new(32, 35, 16546),
        new(26, 31, 25868));

    private static readonly Schedule WaveSage = new(
        new(12, 15, 24298),
        new(46, 49, 24298),
        new(20, 23, 24299),
        new(32, 35, 24299),
        new(23, 26, 24311),
        new(28, 31, 24310));
}
