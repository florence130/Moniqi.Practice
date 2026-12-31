using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P2PartySynergy;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    internal IEnumerable<EncounterSupport90> TwinSupport(TopP2Twins twins)
    {
        var clock = twins.Elapsed;
        if (Tank.Short is > 0 and var personal)
            return TwinTank(clock, personal);
        return Job switch
        {
            WhiteMage => TwinWhiteMage(twins, clock),
            Scholar => TwinScholar(twins, clock),
            Sage => TwinSage.At(clock),
            _ when clock is >= 108 and < 111 && Ranged > 0 => [new(Ranged)],
            _ => []
        };
    }

    private IEnumerable<EncounterSupport90> TwinTank(float clock, uint personal)
    {
        if (clock is >= 9 and < 11.5f)
            yield return new(Tank.Long);
        if (clock is >= TopP2Twins.SolarRayAt + 2 and < 15 or >= 63 and < 66 or >= 94.3f and < 97)
            yield return new(personal);
        if (clock is >= 84 and < 88)
            yield return new(7531);
        if (Role == PartyRole.MainTank && clock is >= 11.5f and < 15 or >= 72 and < 75 ||
            Role == PartyRole.OffTank && clock is >= 20 and < 23 or >= 81 and < 84)
            yield return new(7535);
        if (Job == 19 && clock is >= 19.5f and < 22 or >= 73 and < 76)
            yield return new(personal);
        if (Role == PartyRole.MainTank && clock is >= 86 and < 89 ||
            Role == PartyRole.OffTank && clock is >= 12 and < 15 or >= 106 and < 110)
            yield return new(Tank.Party);
        if (Job is 19 or 21 && clock is >= 91 and < 94)
            yield return new(Tank.Secondary);
    }

    private IEnumerable<EncounterSupport90> TwinWhiteMage(TopP2Twins twins, float clock)
    {
        if (clock is >= 7 and < 9.5f && Party.Get(PartyRole.MainTank) is { } main)
            yield return new(25861, Recipient: main);
        if (clock is >= 9.5f and < 12 && Party.Get(PartyRole.OffTank) is { } other)
            yield return new(7432, Recipient: other);

        var returningTank = clock switch
        {
            >= 56.9f and < 59.3f => Party.Get(PartyRole.MainTank),
            >= 59.4f and < 61.5f => Party.Get(PartyRole.OffTank),
            _ => null
        };
        if (returningTank != null && returningTank.FindStatus(158, Source.GameObjectId) == null)
            yield return new(137, Recipient: returningTank);
        if (clock is >= 67 and < 72 && twins.FirstM != null && twins.Holder(twins.FirstM) is { } tank)
            yield return new(clock < 70 ? 25861u : 7432u, Recipient: tank);

        foreach (var request in TwinWhiteMageWindows.At(clock))
            yield return request;

        if (twins.Limitless?.MemoryResolved == true && clock is >= 122 and < 125 &&
            Injured(.15f))
            yield return new(133);
    }

    private static readonly Schedule TwinWhiteMageWindows = new(
        new(46, 48.5f, 7433),
        new(49, 52.5f, 133),
        new(54.4f, 56.25f, 16534),
        new(103, 106, 25862, AtCenter: true),
        new(100, 103, 3569, AtCenter: true),
        new(104, 107, 16536),
        new(107, 110, 7433),
        new(111.8f, 114.3f, 16534),
        new(114, 116.5f, 124));

    private IEnumerable<EncounterSupport90> TwinScholar(TopP2Twins twins, float clock)
    {
        if (clock is >= 7.9f and < 10.5f)
            yield return new(16542);
        if (clock is >= 13 and < 16 && Party.Get(PartyRole.OffTank) is { } partner)
            yield return new(7434, Recipient: partner);
        if (clock is >= 17 and < 20)
            yield return new(16537);

        foreach (var request in TwinScholarOpening.At(clock))
            yield return request;

        if (clock is >= 61.5f and < 65 && !Run.WaitingForRegroup(Source, 3583) &&
            Injured(.75f, 3))
            yield return new(3583);
        if (clock is >= 101 and < 104)
            yield return new(16545);
        if (twins.Limitless?.MemoryResolved == true && clock < 130)
            yield return new(16537);

        foreach (var request in TwinScholarFinish.At(clock))
            yield return request;
    }

    private static readonly Schedule TwinScholarOpening = new(
        new(10.7f, 13, 186),
        new(53.7f, 55.5f, 186),
        new(80, 82.5f, 186),
        new(115, 117.5f, 186),
        new(57, 60, 16542));

    private static readonly Schedule TwinScholarFinish = new(
        new(85, 88, 25868),
        new(113.5f, 116, 188, AtCenter: true),
        new(108, 111, 16546),
        new(115, 118, 16546));

    private static readonly Schedule TwinSage = new(
        new(9, 12, 24298),
        new(52, 55, 24298),
        new(105, 109, 24298),
        new(16, 19, 24302),
        new(79, 82, 24302),
        new(99, 102, 24310),
        new(103, 105.5f, 24311));
}
