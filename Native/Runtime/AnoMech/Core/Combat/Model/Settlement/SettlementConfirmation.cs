#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void ApplyTick(SettlementEffect effect, in SettlementTarget item, ICombatPeriodicTransport ticks)
    {
        if (item.Blocked is { } blocked)
        {
            ReportBlockedDamage(blocked, item.Execution, health: item.Actor.Health);
            return;
        }
        var target = item.Actor.Token;
        try
        {
            var change = item.Apply(transport, "Periodic source HP application did not match its bounded delta.");
            ticks.PresentPeriodicTick(target, item.DisplayAmount, effect.Healing);
            var receipt = new CombatResolutionResult(item.Execution, "applied",
                "Source periodic tick updated HP and floating text without replaying the ability.", item.Amount,
                change.Delta, item.Actor.Health, change.Health, ResponseEmissionStarted: true, FormulaRevision: Revision,
                Calibration: "source-normalized-reference-unvalidated", ActionId: effect.ActionId,
                SourceEntityId: source.EntityId, TargetEntityId: target.EntityId, CalculationSteps: item.ReferenceSteps);
            receipt = WithHitEvidence(receipt, item.Hit, effect.Healing, effect.Periodic);
            if (effect.Healing && effect.ActionId == SeraphismAction && SeraphismEnabled100)
                receipt = receipt with { Calibration = $"{receipt.Calibration};{SeraphismProfile100}" };
            if (effect.Healing) ConfirmHealingFeedback(receipt, target);
            completed(receipt);
        }
        catch (Exception error)
        {
            completed(new(item.Execution, "partial", "Periodic source result stopped without replay: " + error.Message,
                ResponseEmissionStarted: true, FormulaRevision: Revision, ActionId: effect.ActionId,
                SourceEntityId: source.EntityId, TargetEntityId: target.EntityId));
            throw;
        }
    }

    private void ApplyRecipient(SettlementEffect effect, in SettlementTarget item, in NativeResponse response,
        byte index, CombatAiBonus bonus)
    {
        var target = item.Actor.Token;
        if (item.Blocked is { } blocked)
        {
            if (!CombatDamageAdmission.Current(transport, blocked) || !transport.TryRead(target, out var unchanged, out _) ||
                unchanged?.Health != item.Actor.Health)
                throw new InvalidOperationException("Blocked target policy or HP changed after emission.");
            if (!response.ImpactOnly) transport.Confirm(target, response.Sequence, index, item.Actor.Health);
            RecordAttack(effect, target, response.Sequence, blocked.Decision.State);
            ReportBlockedDamage(blocked, item.Execution, response.Sequence, item.Actor.Health);
            return;
        }
        var change = item.Apply(transport, "Native source HP application did not match its bounded target delta.");
        ConfirmImpact(effect, item, response, index, change.Health);
        var emitter = effect.Star?.Explosion is { Sequence: > 0 } visual ? visual.Emitter : effect.Emitter.Token.EntityId;
        var receipt = new CombatResolutionResult(item.Execution, "applied",
            "Source model event applied through the shared native execution chain.", item.Amount, change.Delta,
            item.Actor.Health, change.Health, response.Sequence, true, Revision, "source-normalized-reference-unvalidated",
            false, effect.ActionId, source.EntityId, target.EntityId, CalculationSteps: item.ReferenceSteps, NativeEmitterEntityId: emitter);
        receipt = WithHitEvidence(receipt, item.Hit, effect.Healing, isAuto: effect.Auto);
        if (effect.Auto) ConfirmAutoApplication(effect.Potency, target, receipt);
        if (effect.Healing) receipt = ConfirmHeal(effect, item, receipt);
        if (PublishConfirmedAction(effect.Potency, receipt, effect.Healing, effect.Periodic) is { } confirmed)
            receipt = receipt with { ConfirmedAction = confirmed };
        if (!effect.Healing) RecordAttack(effect, target, response.Sequence, CombatDamageAdmissionState.Allowed);
        completed(receipt);
        ApplyDependencies(effect, target, receipt, bonus);
    }

    private void RecordAttack(SettlementEffect effect, CombatActorToken target, uint sequence, CombatDamageAdmissionState state)
    {
        RecordHostileApplication(effect.Potency, target, sequence, state, effect.Periodic);
        if (effect.Origin != null && periodicDamageInputs.Contains(effect.Origin))
            RecordHostileApplication(effect.Potency, target, sequence, state, effect.Periodic, initialStatus: true);
    }

    private CombatResolutionResult ConfirmHeal(SettlementEffect effect, in SettlementTarget item, CombatResolutionResult receipt)
    {
        var target = item.Actor.Token;
        var galvanize = false;
        if (item.Barrier is { } plan)
        {
            var committed = ((ICombatHealerBarrierTransport)transport).CommitHealerBarrier(plan, receipt);
            BarrierReason = committed.Reason;
            if (committed.State == "registered")
            {
                AppliedBarriers += committed.Barriers.Count;
                RegisterSourceShields(plan, target, committed, effect.Origin);
                galvanize = effect.ActionId == 185 && (committed.Barriers.Any(b => b.Status == 297) ||
                    transport is OwnedWorldCombatTransport owner && owner.HasConfirmedShield(source, target, 297, 0));
            }
            else RejectedBarriers++;
            if (committed.State == "uncertain") throw new InvalidOperationException(committed.Reason);
            var steps = receipt.CalculationSteps == null ? new Dictionary<string, decimal>() : new(receipt.CalculationSteps);
            steps.Add("sourceCritical", plan.Amount.Critical ? 1 : 0);
            steps.Add("emergencyTactics", plan.Amount.EmergencyTactics ? 1 : 0);
            steps.Add("nominalHealingBeforeConversion", plan.Amount.NominalHealing);
            receipt = receipt with
            {
                ShieldRemaining = checked((uint)committed.Barriers.Sum(b => (long)b.Amount)),
                Reason = committed.Reason, CalculationSteps = steps
            };
        }
        if (effect.ActionId == 185 && !effect.Periodic) FinishAdloquium(effect.Origin, target, galvanize);
        ConfirmHealingFeedback(receipt, target);
        return ConfirmAreaHealingRecipient(effect.Potency, target, receipt);
    }

    private void ApplyDependencies(SettlementEffect effect, CombatActorToken target, CombatResolutionResult receipt, CombatAiBonus bonus)
    {
        if (effect.Periodic) return;
        if (effect.Healing)
        {
            if (effect.ActionId == 25830) AttachRekindle(target, receipt, effect.Numeric, bonus);
            ApplyConfirmedHealingDependency(effect.Potency, receipt, target);
            ApplyConfirmedLinkedHealing(effect.Potency, receipt, target);
        }
        else if (!effect.Auto)
        {
            ApplyConfirmedHitRecovery(effect.Potency, receipt, effect.Action.AttackType, target);
            ApplyConfirmedWeaponRecovery(effect.Potency, receipt, target);
        }
    }
}
