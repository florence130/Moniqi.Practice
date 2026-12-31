using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P3;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun
{
    // The two reopeners use the live cooldowns left by the previous enemy.
    // Laser Shower bounds the latest possible return, even while F is immune.
    float? ICombatEncounter90.NextBurstIn
    {
        get
        {
            if (!moveParty || openingHealth is not > 0 || currentWorld == null || enraged)
                return null;
            if (Twins is { } twins)
                return twins.EnrageIn + TopIntermission.ReturnAt;
            if (Intermission is { } transition)
                return TopIntermission.ReturnAt - transition.Elapsed;
            if (Phase != TopZone.P1 || route == null || Boss?.Targetable != true)
                return null;
            var remaining = targetWindowEnd - currentWorld.Events.Elapsed;
            return remaining is > 0 and <= 25 ? remaining + TopP2Twins.TargetableAt : null;
        }
    }

    private readonly Dictionary<(SimCharacter Source, uint Action), float> supportReleases = [];

    void ICombatEncounter90.ConfirmSupport(SimCharacter source, uint action)
    {
        if (currentWorld != null && action is 124 or 133 or 185 or 186 or 7432 or 16534 or 16546)
            supportReleases[(source, action)] = currentWorld.Events.Elapsed;
    }


    IEnumerable<EncounterSupport90> ICombatEncounter90.SupportFor(SimCharacter source)
    {
        if (currentWorld == null || currentWorld.Events.Elapsed < PullAt)
            yield break;
        var now = currentWorld.Events.Elapsed;
        foreach (var request in PlannedSupport(source))
            if (!supportReleases.TryGetValue((source, request.Action), out var time) || now - time >= 3.5f)
                yield return request;
    }

    private IEnumerable<EncounterSupport90> PlannedSupport(SimCharacter source)
    {
        if (!moveParty || numbers?.ConfirmsIncomingDamage != true || source.Proxy is not { } actor ||
            currentWorld?.Party.IsBotDriven(source) != true || Member(source) != source ||
            source is not ISimPartyMember seat)
            yield break;

        var party = currentWorld.Party;
        var plan = new TopSupportPlan(this, party, source, actor.ClassJob, party.SwapJobSeat(seat.Role));
        if (actor.ClassJob == 34 && CanUseTengentsu(currentWorld, source))
            yield return new(36962, WeaveOnly: true);
        if (Phase == TopZone.P4 && P4 == null && actor.ClassJob == 28 &&
            ((ICombatEncounter90)this).TargetReturnsIn is >= 3 and <= 6)
            yield return new(186);

        foreach (var request in PhaseSupport(plan, numbers))
            yield return request;
    }

    private bool CanUseTengentsu(SimWorld world, SimCharacter source)
    {
        if (source.HasStatusFromAnySource(3853) || source.HasStatusFromAnySource(3854))
            return false;
        var encounter = (ICombatEncounter90)this;
        if (encounter.AssignedHit(source) is { In: > .6f and < 3.6f })
            return true;
        return world.Children.OfType<SimEnemy>().Any(enemy =>
            enemy.Proxy is { Exists: true, IsCasting: true } cast && cast.EntityId == enemy.EntityId &&
            cast.CastActionId == enemy.Casting.ActionId && cast.TotalCastTime - cast.CurrentCastTime is > .6f and < 3.25f &&
            encounter.ForecastRaidwide(cast.CastActionId) != 0);
    }

    private IEnumerable<EncounterSupport90> PhaseSupport(TopSupportPlan plan, TopEncounterNumbers combat)
    {
        if (P4 is { } cannons)
            return plan.WaveCannons(cannons.Elapsed);
        if (Monitors is { } monitors)
            return plan.MonitorSupport(monitors.Elapsed);
        if (Twins is { } twins)
            return plan.TwinSupport(twins);
        if (HelloWorld is { } hello)
            return plan.HelloSupport(hello.Elapsed);
        if (P6 is { Opened: true, Cleared: false, Expired: false } final)
            return plan.FinalSupport(final);
        if (Phase == TopZone.P5 && P5 is { } dynamis)
            return plan.DynamisSupport(dynamis, VersionLead(dynamis), combat);
        if (Intermission is { } transition)
            return plan.IntermissionSupport(transition.Elapsed);
        if (Phase != TopZone.P1)
            return [];
        if (pantokrator != null)
            return plan.PantokratorSupport(pantokrator.Elapsed);
        if (loop == null || PastStandaloneLoop())
            return [];
        return plan.LoopSupport(loop.Elapsed, route != null);
    }

    private bool PastStandaloneLoop() => route == null && State != null && loop != null &&
        loop.Elapsed > State.Waves[^1].BlasterAt + .7f;
}
