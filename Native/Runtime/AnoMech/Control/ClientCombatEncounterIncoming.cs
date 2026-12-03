#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime : IDsrEncounterIncomingResolver
{
    private const string EncounterIncomingRevision = "dsr-25300-explicit-reference-v1";
    private sealed record IncomingArm(DsrScenario Scenario, DamageEventContext Context, Guid Id);
    private IncomingArm? encounterIncomingArm;
    private CombatEncounterIncomingBridge? encounterIncomingBridge;
    private object? encounterIncomingValidation;
    private object EncounterIncomingSnapshot => new
    {
        Armed = encounterIncomingArm != null && game.ActiveScenario == encounterIncomingArm.Scenario &&
            game.World.DamageContext == encounterIncomingArm.Context,
        Validation = encounterIncomingValidation,
        Profile = CombatEncounterIncomingBridge.ReferenceProfile,
        RetailDamageCalibrated = false
    };

    public bool CanArmEncounterIncomingReference => !healingProbeReserved && transport?.Ready == true &&
        !game.GodMode && game.Mode == SessionMode.Local && ReferenceEquals(owner, game.LastRun) &&
        owner is { Ended: false, Paused: false } && game.ActiveScenario is DsrScenario
        { CurrentPhaseId: "P1Knights", Encounter.Time: < 8 };

    public object ArmEncounterIncomingReference()
    {
        if (!CanArmEncounterIncomingReference || !EnsureOwner() || game.ActiveScenario is not DsrScenario scenario)
            throw new InvalidOperationException("Arm once before the first unprotected P1 raidwide resolves.");
        healingProbeReserved = true;
        encounterIncomingArm = new(scenario, game.World.DamageContext, Guid.NewGuid());
        return encounterIncomingValidation = new
        {
            State = "armed", encounterIncomingArm.Id, encounterIncomingArm.Context,
            ActionId = 25300, Profile = CombatEncounterIncomingBridge.ReferenceProfile,
            Source = CombatHealingProbeDefinition.Source,
            RetailDamageCalibrated = false,
            Scope = "One existing25300 resolved hit on one actual owned full-health WAR; synthetic100000 pre-defense reference. Other actual hit recipients retain their original visual hit in the same response. No unlock, resource, cooldown or input override."
        };
    }

    public void PrepareEncounterIncoming(DsrScenario scenario, AnoMech.Scenarios.Dsr.Rules.Cue cue, EnemyActionContext context)
    {
        var arm = encounterIncomingArm;
        if (arm == null || arm.Scenario != scenario || arm.Context != game.World.DamageContext ||
            scenario.CurrentPhaseId != "P1Knights" || cue.ActionId != 25300 || cue.Kind != "CastStart") return;
        encounterIncomingArm = null;
        void Refuse(string reason) => encounterIncomingValidation = new
        { State = "unsupported", arm.Id, Reason = reason, RetailDamageCalibrated = false };
        if (game.GodMode || !EnsureOwner() || settlement == null || transport == null ||
            context.Action.Effects.Count != 1 || context.Action.Effects[0] is not DsrVisualHitEffect ||
            context.Caster is not SimEnemy { IsActive: true, Dead: false } source ||
            !transport.TryBind(source, out var from))
        { Refuse("The original current25300 source and unchanged pure visual hit effects are required."); return; }
        var targets = context.Hits.Distinct().ToArray();
        var recipient = targets.OfType<SimPartyNpc>().FirstOrDefault(actor => actor.ClassJob == 21 && !actor.Dead);
        if (recipient == null || !transport.TryBind(recipient, out var to))
        { Refuse("No actual resolved owned WAR recipient; the original response remains."); return; }
        var tokens = new List<CombatActorToken>();
        foreach (var actor in targets)
        {
            if (!transport.TryBind(actor, out var token))
            { Refuse("An original hit recipient is no longer owned; the original response remains."); return; }
            tokens.Add(token!);
        }
        if (!transport.TryBuildReviewedEncounterIncoming(from!, to!, 25300, out var quote, out var reason) || quote == null)
        { Refuse(reason); return; }
        encounterIncomingBridge ??= new(settlement, () => game.World.DamageContext, () => game.World.Events.Elapsed);
        var hit = new CombatEncounterIncomingHit(arm.Id, arm.Context, EncounterIncomingRevision,
            $"{cue.Sequence}:{cue.CastInstanceId}:{cue.Kind}", 25300, game.World.Events.Elapsed, from!, tokens);
        var authority = new CombatEncounterIncomingAuthority(CombatEncounterIncomingBridge.ReferenceProfile,
            CombatPeriodicDefinitions.GameVersion, EncounterIncomingRevision, arm.Context.Phase, 25300,
            "controlled-pre-target-defense-reference", true);
        var delivery = new CombatDeliverySpec(25300, context.Action.Cast.AnimationLock, 0, 0, 5,
            CombatHealingProbeDefinition.Source + "; existing actual raidwide cue, one release owner, explicit uncalibrated reference");
        var request = new CombatResolutionRequest(arm.Id, from!, to!, 25300, null, new Dictionary<uint, int>(),
            CombatResolutionFormula.IncomingDamage, null, delivery,
            new(false, 100, "Actual resolved cue membership; the100m fixture transport bound is not a replacement AoE."),
            ExclusiveResponseOwnership: true, IncomingDamage: quote.Input);
        var presentation = new CombatIncomingBatchPresentation(from!, source.Proxy!.Position, source.Proxy.Rotation,
            "Original25300self raidwide: actual source animation target and world transform; preserve existing native release presentation.");
        var plan = encounterIncomingBridge.Prepare(hit, authority, [request], quote.IsCurrent, out var result, presentation);
        if (plan == null) { Refuse(result.Reason); return; }
        encounterIncomingValidation = new
        { State = "prepared", arm.Id, hit, quote.Input, Result = result, RetailDamageCalibrated = false };
        var bridge = encounterIncomingBridge;
        context.RegisterExternalResponse(() =>
        {
            var applied = bridge.Release(plan);
            foreach (var outcome in applied.Targets) Retain(outcome.Result);
            encounterIncomingValidation = new
            { State = applied.State, arm.Id, hit, quote.Input, Result = applied, RetailDamageCalibrated = false };
            if (applied.State == "applied") return EnemyActionResponseDisposition.Owned;
            return applied.ResponseEmissionStarted ? EnemyActionResponseDisposition.Uncertain : EnemyActionResponseDisposition.Fallback;
        });
    }
}
