using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P6;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    internal IEnumerable<EncounterSupport90> FinalSupport(TopP6 final)
    {
        var clock = final.Elapsed;
        return Job switch
        {
            19 or 21 or 32 or 37 => FinalTank(clock),
            WhiteMage => FinalWhiteMage(clock),
            Scholar => FinalScholar(final, clock),
            Sage => FinalSage.At(clock),
            23 or 31 or 38 when clock is >= 75 and < 78 or >= 174 and < 176.4f => [new(Ranged)],
            _ => []
        };
    }

    private IEnumerable<EncounterSupport90> FinalTank(float clock)
    {
        // The ten-second debuff must reach the 88.84 / 122.51 snapshots.
        // Retry past the invulnerability weave if the first slot was busy.
        if (Role == PartyRole.MainTank && clock is >= 79.2f and < 87.7f ||
            Role == PartyRole.OffTank && clock is >= 113 and < 121.4f)
            yield return new(CombatEnemyAreaMitigation.Action);
        if (clock is >= 25 and < 27 ||
            Role == PartyRole.MainTank && clock is >= 147 and < 151 ||
            Role == PartyRole.OffTank && clock is >= 115 and < 119)
            yield return new(7531);
        if (clock is >= 37 and < 40 or >= 151 and < 154)
            yield return new(Tank.Secondary);
        if (clock is >= 40 and < 42.9f or >= 119.5f and < 122 or >= 154 and < 156.8f)
            yield return new(Tank.Short);
        if (clock is >= 110 and < 113)
            yield return new(Tank.Long);
        if (clock is >= 80 and < 87)
            yield return new(Tank.Invulnerability);
        if (clock is >= 90 and < 93 && Source.Health < Source.MaxHealth * .65f && Job == 21)
            yield return new(3552);
        // A barrier issued before the two proteans is spent before the charge.
        if (Role == PartyRole.OffTank && Job is 19 or 21 && clock is >= 83.25f and < 87.7f)
            yield return new(Tank.Party);
        if (Role == PartyRole.MainTank && clock is >= 30 and < 33 or >= 137 and < 140 ||
            Role == PartyRole.OffTank && (clock is >= 173 and < 178 ||
                Job is 32 or 37 && clock is >= 75 and < 78))
            yield return new(Tank.Party, WeaveOnly: true);
        if (Role == PartyRole.MainTank && clock is >= 4 and < 7 or >= 150 and < 154 ||
            Role == PartyRole.OffTank && clock is >= 36 and < 40 or >= 179 and < 182)
            yield return new(7535, WeaveOnly: true);
    }

    private IEnumerable<EncounterSupport90> FinalWhiteMage(float clock)
    {
        if (clock is >= 1 and < 4 or >= 94 and < 97 or >= 185 and < 189)
            yield return new(3569, Vector3.Zero);
        var tank = Party.ActiveMembers().FirstOrDefault(m => m.Proxy?.ClassJob == 21)
            ?? Party.Get(PartyRole.MainTank);
        if (tank != null)
        {
            if (clock is >= 38 and < 41 or >= 117 and < 120)
                yield return new(25861, Recipient: tank);
            if (clock is >= 36 and < 39 or >= 115 and < 118)
                yield return new(7432, Recipient: tank);
            if (clock is >= 151 and < 154)
                yield return new(7432, Recipient: Party.Get(PartyRole.OffTank) ?? tank);
            if (clock is >= 90 and < 93 && tank.Health < tank.MaxHealth * .5f)
                yield return new(140, Recipient: tank);
        }

        foreach (var request in FinalWhiteMageWindows.At(clock))
            yield return request;
    }

    private static readonly Schedule FinalWhiteMageWindows = new(
        new(103, 106, 16536),
        new(111, 114, 7433),
        new(173, 176, 7433),
        new(179, 182.2f, 25862, AtCenter: true),
        new(13, 15, 16534),
        new(44.4f, 47, 16534),
        new(83.4f, 86, 16534),
        new(90, 92.5f, 16534),
        new(117, 119.5f, 16534),
        new(124, 126, 16534),
        new(158.1f, 161, 16534),
        new(183, 186, 16534));

    private IEnumerable<EncounterSupport90> FinalScholar(TopP6 final, float clock)
    {
        foreach (var request in FinalScholarOpening.At(clock))
            yield return request;

        if (NeedsFinalBarrier(clock))
            yield return new(186);

        if (clock is >= 7 and < 11 or >= 109 and < 114 or >= 169 and < 172)
            yield return new(16542, WeaveOnly: true);
        if (clock is >= 71 and < 76)
            yield return new(16538);
        if (clock is >= 37 and < 40)
            yield return new(188, new(-6, 0, 6));
        if (clock is >= 78 and < 81 or >= 112 and < 115)
            yield return new(188, new(0, 0, 5));
        if (clock is >= 150 and < 153)
        {
            var dive = TopP6Ai.Point(final.SecondDiveDirection, 5);
            yield return new(188, new(dive.X, 0, dive.Y));
        }
        if (clock is >= 191.8f and < TopP6.FlareHit - 1.5f)
        {
            var stack = TopP6Ai.FlareStack(Party, final.Flares);
            yield return new(188, new(stack.X, 0, stack.Y));
        }

        if (clock is >= 12.6f and < 16 or >= 83.25f and < 86 or >= 117 and < 120)
            yield return new(3583);
        if (clock is >= 14 and < 18 or >= 158 and < 162)
            yield return new(16543, WeaveOnly: true);

        if (clock is >= 84 and < 87.7f && Injured(1, includeShields: true))
            yield return new(16543);

        foreach (var request in FinalScholarFinish.At(clock))
            yield return request;

        if (clock is >= 83.5f and < 86.5f or >= 117 and < 120 or >= 183.5f and < 186.3f ||
            clock is >= 171 and < 174 && NeedsBarrier(182 - clock, skipTanks: true))
            yield return new(186);
    }

    private bool NeedsFinalBarrier(float clock) => clock switch
    {
        >= 4 and < 8.5f => NeedsBarrier(13 - clock, skipTanks: true),
        >= 82.65f and < 85.5f => NeedsBarrier(88.84f - clock, skipTanks: true),
        >= 107 and < 110 => NeedsBarrier(117 - clock, skipTanks: true),
        >= 132 and < 138 => NeedsBarrier(157.1f - clock, skipTanks: true),
        >= 56 and < 60 or >= 193 and < 196 => true,
        _ => false
    };

    private static readonly Schedule FinalScholarOpening = new(
        new(180.35f, 185, 25868),
        new(81.4f, 82.6f, 7561),
        new(182.4f, 183.9f, 7561),
        new(187, 196, 166));

    private static readonly Schedule FinalScholarFinish = new(
        new(35, 38, 16545),
        new(170, 173, 16545),
        new(38, 40, 25868),
        new(40, 43, 16546),
        new(48, 51, 16546),
        new(174, 176.4f, 16546),
        new(185, 188, 16546));

    private static readonly Schedule FinalSage = new(
        new(3, 6, 24298),
        new(37, 40, 24298),
        new(74, 77, 24298),
        new(107, 110, 24298),
        new(148, 151, 24298),
        new(184, 187, 24298),
        new(20, 23, 24302),
        new(84, 87, 24302),
        new(169, 171.5f, 24302),
        new(40, 43, 24311),
        new(171.5f, 175, 24311),
        new(27, 30, 24310),
        new(153, 156, 24310));
}
