using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P3;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    internal IEnumerable<EncounterSupport90> IntermissionSupport(float clock)
    {
        var lead = TopIntermission.SnipersAt - clock;
        if (Job == WhiteMage && lead is > 21 and <= 26 &&
            Injured(.95f))
        {
            yield return new(16534);
            if (!Source.HasStatusFromAnySource(150))
                yield return new(133);
        }
        if (Job == Scholar && lead is > 21 and <= 23)
            yield return new(186);
        if (Role == PartyRole.MainTank && lead is > 12 and <= 16)
            yield return new(Tank.Party);
        if (lead is > 8 and <= 10)
        {
            if (Ranged is > 0 and var ranged)
                yield return new(ranged);
            if (Job == Sage)
                yield return new(24298);
        }
    }

    internal IEnumerable<EncounterSupport90> MonitorSupport(float clock)
    {
        if (Role == PartyRole.OffTank && clock is >= 3 and < 7)
            yield return new(7535);
        if (clock is >= 10.6f and < 13 && Tank.Short is > 0 and var guard &&
            Holder == Source)
            yield return new(guard);
        if (Job == Scholar && clock is >= .25f and < 3.5f)
            yield return new(186);
        if (clock is < 10.8f or >= 13.6f)
            yield break;
        if (Job == WhiteMage)
            yield return new(16534);
        if (Job == Scholar)
            yield return new(3583);
        if (Job == Sage)
            yield return new(24299);
    }

    internal IEnumerable<EncounterSupport90> HelloSupport(float clock)
    {
        if (clock is >= 1.4f and < 4 && Job is WhiteMage or Scholar && Injured(.8f, 3))
            yield return new(Job == WhiteMage ? 16534u : 3583u);

        var beforeBlast = TopHelloWorldState.SecondBlastFromPull - clock;
        var requests = Job switch
        {
            WhiteMage => HelloWhiteMage(clock, beforeBlast),
            Scholar => HelloScholar(clock, beforeBlast),
            Sage => HelloSage.At(clock),
            19 or 21 or 32 or 37 => HelloTank(clock),
            _ => null
        };
        if (requests != null)
            foreach (var request in requests)
                yield return request;
        if (clock is >= 29 and < 32 or >= 88 and < 91 && Ranged > 0)
            yield return new(Ranged);
    }

    private IEnumerable<EncounterSupport90> HelloTank(float clock)
    {
        if (Role == PartyRole.OffTank && clock is >= 1 and < 5 or >= 106 and < 110 ||
            Role == PartyRole.MainTank && clock is >= 28 and < 31)
            yield return new(Tank.Party, WeaveOnly: true);
        if (Role == PartyRole.MainTank && clock is >= 4 and < 7 or >= 108 and < 112 ||
            Role == PartyRole.OffTank && clock is >= 92 and < 96)
            yield return new(7535, WeaveOnly: true);

        if (Holder != Source)
            yield break;

        if (clock is >= 8 and < 11 or >= 100 and < 103)
            yield return new(7531);
        if (clock is >= 14 and < 17 or >= 54 and < 57 or >= 101 and < 104)
            yield return new(Tank.Short);
        if (Job == 21 && clock is >= 99 and < 103 && Source.Health < Source.MaxHealth * .8f)
            yield return new(3552);
        if (clock is >= 117.5f and < 119)
            yield return new(Tank.Secondary);
        if (clock is >= 34 and < 37)
            yield return new(Tank.Long);
    }

    private IEnumerable<EncounterSupport90> HelloWhiteMage(float clock, float beforeSecondBlast)
    {
        if (Holder is { } tank)
        {
            if (clock is >= 10 and < 13 or >= 77 and < 80)
                yield return new(25861, Recipient: tank);
            if (clock is >= 16 and < 19 or >= 35 and < 38 or >= 58 and < 61 or >= 98 and < 101 or >= 106 and < 109)
                yield return new(7432, Recipient: tank);
        }

        if (clock is >= 11 and < 14 or >= 103 and < 106)
            yield return new(3569, Vector3.Zero);
        if (beforeSecondBlast is > 9 and <= 13 &&
            Injured(.8f, 3) &&
            Source.FindStatus(150, Source.GameObjectId) == null)
            yield return new(133);

        foreach (var request in HelloWhiteMageWindows.At(clock))
            yield return request;
    }

    private static readonly Schedule HelloWhiteMageWindows = new(
        new(41, 45, 25862, AtCenter: true),
        new(46, 49, 16536),
        new(107, 110, 7433),
        new(9.8f, 12.7f, 16534),
        new(34, 37, 16534),
        new(56, 59, 16534),
        new(77, 80, 16534),
        new(98, 101, 16534),
        new(117.5f, 119, 16534));

    private IEnumerable<EncounterSupport90> HelloScholar(float clock, float beforeSecondBlast)
    {
        if (clock is >= 4 and < 7 or >= 108 and < 111)
            yield return new(16542);

        if (beforeSecondBlast is > 6.5f and <= 13.5f &&
            NeedsBarrier(beforeSecondBlast + 1, count: 3, minimum: 0))
            yield return new(186);

        if (beforeSecondBlast is > 1.5f and <= 6)
            yield return new(188, Vector3.Zero);

        foreach (var request in HelloScholarWindows.At(clock))
            yield return request;
    }

    private static readonly Schedule HelloScholarWindows = new(
        new(1, 3.8f, 186),
        new(106, 109, 186),
        new(109, 113, 188, AtCenter: true),
        new(9.6f, 12, 3583),
        new(117.5f, 119, 3583),
        new(33, 36, 16543),
        new(97, 100, 16543),
        new(67, 70, 16545),
        new(70, 73, 25868),
        new(73, 76, 16546),
        new(77.5f, 80, 16546));

    private static readonly Schedule HelloSage = new(
        new(2, 5, 24298),
        new(46, 49, 24298),
        new(107, 110, 24298),
        new(5, 8, 24302),
        new(68, 71, 24302),
        new(44, 46, 24310),
        new(66, 68, 24311));
}
