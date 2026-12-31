using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P5;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    private IEnumerable<EncounterSupport90> RaySupport(TopP5 phase)
    {
        if (Run.P5Practice != null || Boss?.Targetable != true || phase.FirstRayTarget is not { } first)
            return [];
        for (var i = 0; i < TopP5.RayTimes.Length; i++)
        {
            var time = phase.Elapsed - TopP5.RayTimes[i];
            if (time is < -5 or >= 13)
                continue;
            return i % 2 == 0 && Party.IsBotDriven(first)
                ? SoloRay(i, time, first)
                : SharedRay(time, first);
        }
        return [];
    }

    private IEnumerable<EncounterSupport90> SoloRay(int i, float time, SimCharacter first)
    {
        var earliest = i == 0 && Job == 19 ? .25f : 1;
        if (Source == first && time >= earliest && time < 3.5f && Tank.Invulnerability is > 0 and var immunity)
            yield return new(immunity);
        if (time is >= 8.8f and < 11.5f && first.Health < first.MaxHealth * .5f)
        {
            if (Source == first && Job == 21)
                yield return new(3552);
            if (Job == WhiteMage)
                yield return new(140, Recipient: first);
        }
    }

    private IEnumerable<EncounterSupport90> SharedRay(float time, SimCharacter first)
    {
        if (Job == WhiteMage)
        {
            var warrior = Party.ActiveMembers().FirstOrDefault(m => m.Proxy?.ClassJob == 21) ?? first;
            if (time is >= 0 and < 3)
                yield return new(25861, Recipient: warrior);
            if (time is >= 3 and < 5 && TopP5Ai.OtherTank(Party, warrior) is { } partner)
                yield return new(7432, Recipient: partner);
        }
        if (Job == Scholar && time is >= -.5f and < 2 &&
            (first.FindStatus(297, Source.GameObjectId)?.RemainingTime is not > 9 ||
             TopP5Ai.OtherTank(Party, first)?.FindStatus(297, Source.GameObjectId)?.RemainingTime is not > 9))
            yield return new(186);
        if (Tank.Short is not (> 0 and var shortAction))
            yield break;
        if (time is >= -4 and < -.5f)
            yield return new(7531);
        if (time is >= -1 and < 2)
            yield return new(Tank.Long);
        if (time is >= 1 and < 3.5f)
            yield return new(Tank.Secondary);
        if (Source == first && time is >= 1.5f and < 4 && Boss?.HasStatusFromAnySource(1193) == false)
            yield return new(7535);
        if (time >= (Source == first ? 3 : 5.4f) && time < (Source == first ? 4.8f : 7.8f))
            yield return new(shortAction);
        if (Job == 21 && time is >= 8.8f and < 11.5f && Source.Health < Source.MaxHealth * .7f)
            yield return new(3552);
    }
}
