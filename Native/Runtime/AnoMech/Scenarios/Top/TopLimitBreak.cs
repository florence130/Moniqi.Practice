using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun : IEncounterLimitBreak
{
    private readonly HashSet<Guid> creditedCasts = [];
    private bool spentDuringTwins;
    private bool OwnsGauge => openingHealth is > 0 || Checkpoint == TopCheckpoint.P6;
    bool IEncounterLimitBreak.OwnsLimitBreak => OwnsGauge && currentWorld != null;

    private void StartGauge(SimWorld world)
    {
        if (!OwnsGauge) return;
        var gauge = world.Party.LimitBreak;
        creditedCasts.Clear();
        spentDuringTwins = false;
        SetGaugeRate(world, 220);
        // Standalone entries use the nearest gauge observation. No transition
        // calls Set, including a party arriving at the last phase without LB3.
        gauge.Set(P5Practice?.Gauge ?? Checkpoint switch
        {
            TopCheckpoint.P6 or TopCheckpoint.P4 or TopCheckpoint.Monitors => 3,
            TopCheckpoint.P5 => .494f,
            TopCheckpoint.HelloWorld => 2.819f,
            TopCheckpoint.Intermission => 2.562f,
            _ when StartsAtTwins => 1.148f,
            _ when StartsAtPantokrator => .656f,
            _ => 0
        });
    }

    private void SetGaugeRate(SimWorld world, ushort rate)
    {
        if (!OwnsGauge || world.Party.LimitBreak.LastObservation != null) return;
        world.Party.LimitBreak.ConfigureEncounterPassive(world.Party.FilledSlots().Select(slot =>
            new LimitBreakPartyMember(slot.member is SimPartyNpc bot ? bot.ClassJob : slot.member.Proxy?.ClassJob ?? 0,
                slot.role)), 3, rate, world.Events.Elapsed);
    }

    private void TickGauge(SimWorld world)
    {
        if (!OwnsGauge || enraged || P6 is { Cleared: true } or { Expired: true }) return;
        world.Party.LimitBreak.AdvanceReferencePassive(world.Events.Elapsed, true);
        // This new mechanics-only entry has no ordinary combat runtime.
        // Only its controlled training seats can request the party action.
        if (openingHealth is > 0 || P6 == null || !moveParty) return;
        foreach (var member in world.Party.AllMembers())
            if (world.Party.IsBotDriven(member) && AssignedLimitBreak(member) is { } aim)
                world.Party.TryAssignedLimitBreak(member, aim);
    }

    private void ObserveGauge(ActionResolved resolved)
    {
        if (!OwnsGauge || currentWorld == null || resolved.Caster is not SimEnemy caster ||
            resolved.ExecutionId is not { } execution) return;
        // The reference has one increment per Solar Ray and six on each
        // of Memory, the combined sniper hits and the three Run releases.
        // These are observed encounter gains, not a general mitigation formula.
        var id = resolved.Action.ActionId;
        var owned = id switch
        {
            ActionId.SolarRay_7E6A => Twins?.FirstM == caster,
            ActionId.SolarRay_7E6B => Twins?.FirstF == caster,
            ActionId.CosmoMemoryP2 => Twins?.Limitless?.Owns(caster) == true,
            ActionId.SniperCannon or ActionId.HighPoweredSniperCannon => Intermission?.Owns(caster) == true,
            ActionId.RunMiDeltaVersion or ActionId.RunMiSigmaVersion or ActionId.RunMiOmegaVersion =>
                P5 != null && caster == Boss,
            _ => false,
        };
        if (!owned || !creditedCasts.Add(execution)) return;
        var buster = id is ActionId.SolarRay_7E6A or ActionId.SolarRay_7E6B;
        foreach (var member in resolved.Hits)
            if (member is ISimPartyMember seat && currentWorld.Party.Get(seat.Role) == member &&
                seat.Role.IsTank() == buster && member.IsAlive() && !resolved.Killed.Contains(member))
                currentWorld.Party.LimitBreak.CreditEncounterGain(300);
    }

    IReadOnlyList<SimEnemy> IEncounterLimitBreak.LimitBreakTargets(SimCharacter actor) =>
        Member(actor) == null ? [] : P6?.Targets() ?? ((ICombatEncounter90)this).TargetsFor(actor);

    // Rounded means of 4 melee, 9 caster and 3 physical ranged hits in the
    // reference pull. Lower levels use the shared relative potency policy.
    uint IEncounterLimitBreak.LimitBreakDamage(uint action, SimEnemy target) => action switch
    {
        _ when openingHealth is not > 0 && target == Boss => 0,
        205 or 4246 or 7862 or 16578 or 34867 => 274_253,
        4244 or 4245 or 17106 => 249_291,
        _ => LimitBreakHandler.DamageAtMeleeReference(action, 466_769)
    };

    LimitBreakAim? IEncounterLimitBreak.AssignedLimitBreak(SimCharacter actor) => AssignedLimitBreak(actor);
    private LimitBreakAim? AssignedLimitBreak(SimCharacter actor)
    {
        if (!moveParty || currentWorld is not { } world || world.Party.LimitBreak.BotUsageDisabled ||
            !world.Party.IsBotDriven(actor) || actor is not ISimPartyMember seat || Member(actor) == null ||
            !actor.IsAlive() || enraged) return null;
        var role = world.Party.SwapJobSeat(seat.Role);
        if (Twins != null) return role is MeleeDpsA or MeleeDpsB ? FemaleLimitBreak(world, actor) : null;
        if (world.Party.LimitBreak.FilledBars != 3 || Boss is not { Targetable: true } boss) return null;
        if (P6 != null) return P6.Assignment(actor, role);
        // Reserve the gauge through monitors. The last P4 stack has regrouped
        // before this window, leaving enough time to finish a melee LB3.
        if (spentDuringTwins || P4 == null || role != MeleeDpsA || P4.BelowThreshold) return null;
        var remaining = targetWindowEnd - world.Events.Elapsed;
        return remaining is >= 8.5f and <= 11.5f ? new(boss) : null;
    }

    void IEncounterLimitBreak.LimitBreakReleased(ActionReleased release, int level)
    {
        if (release.Sequence == 0 || Member(release.Caster) == null ||
            !creditedCasts.Add(release.ExecutionId)) return;
        if (Twins != null)
        {
            spentDuringTwins = true;
            heldDamagePerSecond = null;
        }
        if (level == 3) phaseEvents?.Run(() => P6?.Released(release));
    }
}
