using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P45Rescue;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private IEnumerable<CombatJobModelAction> RescueActions(SimCharacter healer, CombatJobModelBridge model,
        DragonsongP45RescueScenario.RescueForecast rescue, Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (healer.Proxy is not { } actor || HasReleasedHeal(rescue.Ally, 140)) yield break;
        var job = actor.ClassJob;
        var now = game.World.Events.Elapsed;
        var deadline = rescue.PureIn;
        var early = job == 24 && rescue.Exposed && deadline <= 16 &&
            model.SecondsToNextCharge("cd_BENEDICTION") is > 0 and var cd &&
            cd + .62 >= deadline && !game.World.Party.ActiveMembers().Any(m => m.Health <= .3m * m.MaxHealth);
        if (!rescue.Emergency && !early) yield break;
        if (job == 24 && rescue.Emergency && metadata(140) is { } bene && PartyRecovery.Reaches(healer, rescue.Ally, bene) &&
            model.Actions(140).FirstOrDefault(a => a.Ready && a.AbsoluteHealing) is { } instant)
            yield return instant;
        if (!rescue.Critical && HasPendingHeal(healer, rescue.Ally)) yield break;
        foreach (var id in PartyRecovery.Direct(job))
        {
            if (metadata(id) is not { } row || !PartyRecovery.Reaches(healer, rescue.Ally, row)) continue;
            if (model.Actions(id).FirstOrDefault(a => a.ActionId == id && PartyRecovery.Fits(a, healer, now, deadline)) is { } heal)
                yield return heal;
        }
    }

    private enum RecoveryReason { IncomingHit, Transition, Injury }

    // The source model and geometry decide which actions can reach the patient in time.
    // Player and NPC inputs have separate admission paths after this selection.
    private IEnumerable<(CombatJobModelAction Action, SimCharacter Target)> RecoveryActions(
        SimCharacter source, CombatJobModelBridge model, PartyRecovery.Risk[] patients, RecoveryReason reason,
        bool reserveBenediction, Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (patients.Length == 0 || source.Proxy is not { } actor) yield break;
        var job = actor.ClassJob;
        var encounter = LocalEncounter90;
        var now = game.World.Events.Elapsed;
        CombatJobModelAction? Ready(uint id, float deadline) => model.Actions(id).FirstOrDefault(a =>
            a.ActionId == id && PartyRecovery.Fits(a, source, now, deadline) &&
            (a.CastSeconds == 0 || CombatCastMovement.CanWalkDuringCast(source) ||
                encounter == null || encounter.NextImmediateMoveIn(source) >= a.CastSeconds));
        var first = patients[0];
        if (reason == RecoveryReason.Injury && encounter != null && job == 24 && !reserveBenediction &&
            metadata(140) is { } emergency && Ready(140, first.In) is { AbsoluteHealing: true } benediction)
            foreach (var patient in patients)
                if (PartyRecovery.Critical(patient.Target) && !HasReleasedHeal(patient.Target, 140) &&
                    PartyRecovery.Reaches(source, patient.Target, emergency))
                    yield return (benediction, patient.Target);
        if (first.Target is not SimEnemy && patients.Count(p => p.Target is not SimEnemy) >= (reason == RecoveryReason.Injury ? 3 : 2))
        {
            foreach (var id in PartyRecovery.Area(job, model.BaseNumericProfile.Level))
            {
                if (encounter?.DeferAreaRecovery(source, id, first.In) == true ||
                    metadata(id) is not { CanTargetSelf: true, EffectRange: > 0 } row ||
                    Vector3.Distance(source.Position, first.Target.Position) > row.EffectRange ||
                    patients.Count(p => p.Target is not SimEnemy && Vector3.Distance(source.Position, p.Target.Position) <= row.EffectRange) < 2 ||
                    Ready(id, first.In) is not { } action) continue;
                yield return (action, source);
            }
        }
        foreach (var patient in patients)
        {
            if (HasReleasedHeal(patient.Target, 140)) continue;
            // Leave time to re-evaluate the actual HP after the other cast. A low
            // patient or an imminent hit can still need two healers at once.
            if (patient.In > 3 && patient.Target.Health > .45m * patient.Target.MaxHealth &&
                (HasDirectHealPlanned(source, patient.Target) || HasReleasedHeal(patient.Target))) continue;
            foreach (var id in PartyRecovery.Direct(job))
            {
                if (id == 189 && HoldEncounterLustrate(source, model, patient.In) &&
                        (reason != RecoveryReason.Injury || patient.Target.Health > .30m * patient.Target.MaxHealth) ||
                    id == 16531 && HoldLastGroupLily(source, model, patient.In) ||
                    metadata(id) is not { } row || !PartyRecovery.Reaches(source, patient.Target, row) ||
                    Ready(id, patient.In) is not { } action ||
                    reason == RecoveryReason.Injury && PartyRecovery.Priority == 0 && DeferScholarSpell(source, patient.Target, id)) continue;
                yield return (action, patient.Target);
            }
            // A small heal in flight is not proof of survival. Only wait while a later
            // Benediction can still reach the patient before the observed hit.
            if (reason == RecoveryReason.IncomingHit && job == 24 && !reserveBenediction && patient.In > .62f &&
                (patient.In <= 1.25f || !HasReleasedHeal(patient.Target)) && metadata(140) is { } bene &&
                PartyRecovery.Reaches(source, patient.Target, bene) && Ready(140, patient.In) is { AbsoluteHealing: true } instant)
                yield return (instant, patient.Target);
        }
    }

    private bool TryPreparePartyRecovery(SimPartyNpc source, CombatJobModelBridge model,
        DragonsongFight? fight, out PartySupportPlan? support,
        RoutineRecoveryTiming timing = RoutineRecoveryTiming.BeforePlan)
    {
        support = null;
        var world = game.World;
        var rescue = fight?.ActiveRescue?.ForecastRescue();
        CombatJobActionMetadata? Metadata(uint id) => NpcModelActionMetadata(source, id);
        if (rescue is { } forecast)
            foreach (var action in RescueActions(source, model, forecast, Metadata))
                if (BuildModelPlan(source, forecast.Ally, model, action, true, out var rescuePlan, rescueDeficit: true))
                {
                    support = ModelSupport(rescuePlan!);
                    return true;
                }
        var patients = fight != null
            ? PartyRecovery.Forecast(world, transport!, Scenarios.Dragonsong.DragonsongFight.ForecastRaidwide)
            : LocalEncounter90 is { } encounter ? PartyRecovery.Forecast(world, transport!, encounter.ForecastRaidwide, encounter) : [];
        var reason = RecoveryReason.IncomingHit;
        if (patients.Length == 0)
        {
            if (fight?.NeedsTransitionRecovery(world) == true)
            {
                reason = RecoveryReason.Transition;
                patients = world.Party.ActiveMembers().Where(m => m.Health > 0 && m.Health < m.MaxHealth && !HasPendingHeal(source, m))
                    .OrderBy(m => (double)m.Health / m.MaxHealth).Select(m => new PartyRecovery.Risk(m, float.PositiveInfinity, 0)).ToArray();
            }
            else if (LocalEncounter90 is { } local && PartyRecovery.Priority == 0)
            {
                reason = RecoveryReason.Injury;
                patients = world.Party.ActiveMembers().Where(m => PartyRecovery.Critical(m) && !local.RecoveryCanWait(m) &&
                        !DirectHealArriving(m, local))
                    .OrderBy(m => HasDirectHealPlanned(source, m))
                    .ThenBy(m => (m.Health + (decimal)m.ConfirmedShieldHp) / m.MaxHealth)
                    .Select(m => new PartyRecovery.Risk(m, float.PositiveInfinity, 0)).ToArray();
            }
            else if (fight?.SourceOwnsActions == true || LocalEncounter90 != null)
            {
                if (timing != RoutineRecoveryTiming.BeforePlan) return false;
                return TryPrepareInjuryRecovery(source, model, rescue?.ReserveBenediction == true, out support);
            }
            else return false;
        }
        return TryPrepareRecovery(source, model, patients, reason, rescue?.ReserveBenediction == true, out support);
    }

    private bool TryPrepareInjuryRecovery(SimPartyNpc source, CombatJobModelBridge model, bool reserveBenediction,
        out PartySupportPlan? support)
    {
        var patients = PartyRecovery.Injuries(game.World, PartyRecovery.Priority, patient =>
            LocalEncounter90?.RecoveryCanWait(patient) == true || HasReleasedHeal(patient, 140) ||
            !PartyRecovery.Critical(patient) && HasPendingHeal(source, patient));
        return TryPrepareRecovery(source, model, patients, RecoveryReason.Injury, reserveBenediction, out support);
    }

    private bool TryPrepareRecovery(SimPartyNpc source, CombatJobModelBridge model, PartyRecovery.Risk[] patients,
        RecoveryReason reason, bool reserveBenediction, out PartySupportPlan? support)
    {
        support = null;
        CombatJobActionMetadata? Metadata(uint id) => NpcModelActionMetadata(source, id);
        foreach (var (action, target) in RecoveryActions(source, model, patients, reason, reserveBenediction, Metadata))
            if (BuildModelPlan(source, target, model, action, true, out var plan, observedGroupRecovery: true, rescueDeficit: true))
            {
                support = ModelSupport(plan!);
                return true;
            }
        return false;
    }
}
