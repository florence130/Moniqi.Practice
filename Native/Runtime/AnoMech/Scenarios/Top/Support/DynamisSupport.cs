using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    internal IEnumerable<EncounterSupport90> DynamisSupport(TopP5 dynamis, float lead, TopEncounterNumbers numbers)
    {
        foreach (var request in RaySupport(dynamis))
            yield return request;
        if (Run.P5Practice == null && Job is WhiteMage or Scholar)
            foreach (var request in BetweenVersions(dynamis.Elapsed))
                yield return request;

        foreach (var request in VersionSupport(dynamis, lead, numbers))
            yield return request;
        if (lead is < -.1f and > -5.5f)
            foreach (var request in AfterVersion())
                yield return request;

        var clock = dynamis.SegmentElapsed;
        var requests = (dynamis.Active, Job) switch
        {
            (TopP5DeltaScenario, WhiteMage) => DeltaWhiteMage.At(clock),
            (TopP5DeltaScenario, Scholar) => DeltaScholar.At(clock),
            (TopP5OmegaScenario, WhiteMage) => OmegaWhiteMage.At(clock),
            (TopP5OmegaScenario, Scholar) => OmegaScholar.At(clock),
            (TopP5SigmaScenario, WhiteMage or Scholar or Sage) => SigmaSupport(clock),
            _ => null
        };
        if (requests != null)
            foreach (var request in requests)
                yield return request;

        if (Boss?.Targetable == true && Tank.Short is > 0 and var action && !dynamis.NeedsSwap(Source) &&
            dynamis.Active is TopP5OmegaScenario && dynamis.Holder == Source && clock is >= 14 and < 18)
            yield return new(action);
    }

    private IEnumerable<EncounterSupport90> BetweenVersions(float clock)
    {
        if (clock is >= 252 and < 256.3f)
        {
            if (Job == Scholar)
                yield return new(3583);
            else if (clock < 253.5f)
                yield return new(7561);
            else if (clock >= 254 && Injured(.8f, 2))
            {
                yield return new(16534);
                yield return new(133);
            }
            yield break;
        }
        if (clock is >= 79.7f and < 83 or >= 168 and < 171)
        {
            if (Job == WhiteMage && Injured(.8f, 3))
                yield return new(16534);
            if (Job == Scholar)
            {
                yield return new(16542);
                yield return new(16543);
            }
            yield break;
        }
        if (clock is not (>= 86 and < 93 or >= 175 and < 182) || !Injured(.85f, 3))
            yield break;
        if (Job == WhiteMage)
        {
            yield return new(16534);
            if (Source.FindStatus(150, Source.GameObjectId) == null)
                yield return new(133);
        }
        else
            yield return new(3583);
    }

    private IEnumerable<EncounterSupport90> VersionSupport(TopP5 dynamis, float lead, TopEncounterNumbers numbers)
    {
        var raidwide = lead is > .7f and < 7.5f;
        var blind = Run.P5Practice == null && dynamis.Elapsed is >= TopP5.BlindFaithAt and < TopP5.CheckAt;
        if (lead is > .7f and < 14.4f || blind)
        {
            if (Tank.Party is > 0 and var group &&
                (Job is 19 or 21 || lead < 10 || blind))
                yield return new(group);
            if (Ranged is > 0 and var ranged)
                yield return new(ranged);
        }

        if (!raidwide && !blind)
            yield break;

        if (Role == PartyRole.MainTank && lead is > 2 and <= 6 ||
            Role == PartyRole.OffTank && (lead is > 1 and <= 3 && Boss?.ActiveStatusSnapshot.Any(s => s.StatusId == 1193) == false || blind))
            yield return new(7535);
        switch (Job)
        {
            case WhiteMage:
                if (Run.P5Practice != null || dynamis.Active is TopP5DeltaScenario or TopP5OmegaScenario || blind)
                    yield return new(16536);
                if (lead is >= 3 and <= 5 || blind)
                    yield return new(3569, Vector3.Zero);
                break;
            case Scholar:
                if (lead > 4)
                    yield return new(166);
                if (Run.P5Practice != null || dynamis.Active is TopP5SigmaScenario || blind)
                    yield return new(25868);
                if (lead > 1 && !Source.HasStatusFromAnySource(299))
                    yield return new(188, Vector3.Zero);
                if ((lead is > 2.2f and < 6 || blind && dynamis.Elapsed < TopP5.CheckAt - 2.2f) &&
                    MissingShields(3))
                    yield return new(186, BarrierFor: blind && Boss != null &&
                        numbers.Hit(TopActions.BlindFaith, Boss) is { } hit
                        ? (hit, TopP5.CheckAt - dynamis.Elapsed + TopActions.BlindFaith.Timing.DamageDelay) : null);
                if (lead is > .8f and < 3.5f)
                    yield return new(16538);
                break;
            case Sage:
                yield return new(24298);
                yield return new(24310);
                break;
        }
    }

    private bool MissingShields(int count)
    {
        foreach (var member in Party.ActiveMembers())
            if (member.FindStatus(297, Source.GameObjectId) == null && --count == 0)
                return true;
        return false;
    }

    private IEnumerable<EncounterSupport90> AfterVersion() => Job switch
    {
        WhiteMage => [new(16534), new(133)],
        Scholar => [new(3583), new(16537)],
        Sage => [new(24299)],
        _ => []
    };

    private IEnumerable<EncounterSupport90> SigmaSupport(float clock)
    {
        var needsHealing = Injured(.75f, 2, includeShields: true);
        if (Job == WhiteMage)
        {
            if (clock is >= 33.7f and < 36.5f && needsHealing)
                yield return new(16534);
            if (clock is >= 37 and < 39.8f && needsHealing)
                yield return new(124);
            if (clock is >= 46.5f and < 49.5f && needsHealing)
                yield return new(133);
            if (clock is >= 50 and < 53.5f &&
                Injured(.75f, 2))
            {
                yield return new(16534);
                yield return new(124);
            }
        }
        if (Job == Scholar)
        {
            if (clock is >= 47.5f and < 52.5f && needsHealing)
                yield return new(16543);
            if (clock is >= 16.5f and < 19.5f or >= 36.5f and < 39 or >= 48 and < 50)
                yield return new(186);
            if (clock is >= 34 and < 36.5f && needsHealing)
                yield return new(3583);
        }
        if (Job == Sage && clock is >= 34 and < 37 && needsHealing)
            yield return new(24299);
    }

    private static readonly Schedule DeltaWhiteMage = new(
        new(21, 24, 133),
        new(30, 33, 25862, AtCenter: true),
        new(36, 40, 16534),
        new(42, 45, 16534));

    private static readonly Schedule DeltaScholar = new(
        new(21, 24, 186),
        new(33, 36, 186),
        new(28, 31, 16545),
        new(33, 36, 16546),
        new(42, 45, 16546),
        new(36, 39, 188, AtCenter: true));

    private static readonly Schedule OmegaWhiteMage = new(
        new(42, 45, 25862, AtCenter: true),
        new(47, 50, 7433),
        new(49, 52, 16534),
        new(62, 63.5f, 16534));

    private static readonly Schedule OmegaScholar = new(
        new(43, 46, 16545),
        new(49, 52, 16546),
        new(62, 63.5f, 16546));
}
