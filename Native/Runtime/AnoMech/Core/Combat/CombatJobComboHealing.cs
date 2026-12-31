#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public string? CompositeHealingReason { get; private set; }
    public CombatShieldCopyAssessment? ShieldCopyAssessment { get; private set; }
    private (CombatShieldTransferRule Rule, CombatActorToken Target, Guid Original, string Origin)? pendingShieldCopy;

    private void AssessShieldCopy(uint action, CombatActorToken target)
    {
        if (job != "GNB" || CombatComboHealingRules.Embedded.Transfers.SingleOrDefault(r => r.Action == action) is not { } rule)
            return;
        pendingShieldCopy = null;
        if (target == source)
        {
            ShieldCopyAssessment = null;
            return;
        }
        ShieldCopyAssessment = transport is ICombatShieldCopyAssessmentTransport copy
            ? copy.AssessShieldCopy(source, target, action, profile.Level)
            : new("unsupported", "Native exact source-instance assessment is unavailable.", null, null, null);
        BarrierReason = ShieldCopyAssessment.Reason;
        if (ShieldCopyAssessment is not { State: "ready", OriginalBarrierExecution: Guid original }) return;

        // Only a unique, completed input that has not yet issued a response can copy this shield.
        var origin = ShieldCopyOrigin(rule, target);
        if (origin != null) pendingShieldCopy = (rule, target, original, origin);
        else ShieldCopyAssessment = ShieldCopyAssessment with { State = "rejected", Reason = "No unique completed shield copy input." };
    }

    private string? ShieldCopyOrigin(CombatShieldTransferRule rule, CombatActorToken target)
    {
        string? candidate = null;
        foreach (var (origin, action) in inputActions)
        {
            if (action != rule.ActionKey || !sequences.TryGetValue(origin, out var input) || !input.Accepted ||
                pendingInputs.Contains(origin) || cancelledInputs.Contains(origin) || nativeInputGlobals.ContainsKey(origin)) continue;
            var matches = rule.Action == 25758
                ? conditionalInputs.TryGetValue(origin, out var pending) && pending.Rule.ActionId == rule.Action && pending.Target == target
                : friendlySequences.TryGetValue(origin, out var recipients) && recipients.Length == 1 && recipients[0] == target;
            if (!matches) continue;
            if (candidate != null) return null;
            candidate = origin;
        }
        return candidate;
    }

    private void ApplyConfirmedShieldCopy()
    {
        if (pendingShieldCopy is not { } pending || transport is not ICombatShieldCopyAssessmentTransport copy) return;
        var origin = pending.Origin;
        if (!confirmedInputs.Contains(origin) || !nativeInputGlobals.ContainsKey(origin) || cancelledInputs.Contains(origin)) return;
        // Corundum requires the conditional binding. Stone can receive its grant in a separate zero-delay event.
        if (pending.Rule.Action == 25758)
        {
            if (!conditionalBindings.Values.Any(b => b.Origin == origin && b.Rule.ActionId == pending.Rule.Action &&
                b.Target == pending.Target)) return;
        }
        else if (!ShieldCopyResourceActive(pending.Rule.ActionKey)) return;

        pendingShieldCopy = null;
        ShieldCopyAssessment = copy.CommitShieldCopy(source, pending.Target, pending.Rule.Action, profile.Level, pending.Original);
        BarrierReason = ShieldCopyAssessment.Reason;
        if (ShieldCopyAssessment.State == "registered") AppliedBarriers++;
        else RejectedBarriers++;
    }

    private bool ShieldCopyResourceActive(string key)
    {
        foreach (var row in snapshot.GetProperty("resources").EnumerateArray())
            if (row.GetProperty("key").ValueEquals(key) && row.GetProperty("enabled").GetBoolean() &&
                row.GetProperty("value").GetDecimal() > 0 && row.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } timer &&
                timer.GetDouble() > 0) return true;
        return false;
    }

    private readonly record struct ComboInput(string Origin, uint Action, JsonElement Potency, JsonElement Healing,
        CombatActorState Actor, CombatJobActionMetadata Native, CombatComboHealingRule Rule, bool Continuation,
        CombatAiBonus Bonus);

    private readonly record struct ComboImpact(CombatActorToken Target, CombatActorState Actor,
        CombatDamageAdmissionQuote Admission, uint Amount, CombatHitResult? Hit)
    {
        internal bool Allowed => Admission.Decision.State == CombatDamageAdmissionState.Allowed;
    }

    private readonly record struct ComboRecovery(uint Amount, IReadOnlyDictionary<string, decimal>? Steps,
        CombatNativeHealerBarrierPlan? Barrier);

    private bool ApplyComboHealing(JsonElement emitted)
    {
        var potency = emitted.GetProperty("args")[0];
        var action = potency.GetProperty("actionId").GetUInt32();
        var origin = Origin(emitted) ?? throw new InvalidOperationException("Composite input lost its sequence.");
        // A separately presented cast has already sent its response. Its later impact still owns settlement.
        var impactOnly = presentedActions.TryGetValue((origin, action), out var sequence) && transport is ICombatPeriodicTransport;
        if (confirmedInputs.Contains(origin) || releasedSequences.Contains(origin) && !impactOnly) return false;

        var input = ReadComboInput(origin, action, potency);
        var numeric = NumericProfileAt(potency, out var primaryPercent);
        var impacts = CollectComboImpacts(input, numeric, primaryPercent, out var allowed, out var healingBaseline);
        if (impacts.Count == 0) return false;
        var execution = Guid.NewGuid();
        var heal = !input.Rule.RequireAllowedApplication || allowed;
        CompositeHealingReason = heal ? "One source-derived recovery follows its original native application." :
            "Self recovery on entirely denied or unresolved applications is not established by this version profile.";
        ComboRecovery? recovery = heal ? PrepareComboRecovery(input, healingBaseline, execution) : null;
        ActionEffectData? response = impactOnly ? null : ComboResponse(input, impacts, recovery);
        try
        {
            releasedSequences.Add(origin);
            if (response is { } effect) sequence = EmitInputEffect(origin, source, effect);
            if (sequence == 0) throw new InvalidOperationException("Composite input emitted no native response.");
            var hits = new List<(CombatResolutionResult Receipt, CombatActorToken Target)>(impacts.Count);
            for (byte index = 0; index < impacts.Count; ++index)
            {
                var impact = impacts[index];
                var receipt = ConfirmComboImpact(input, impact, sequence, index, impactOnly);
                if (receipt != null) hits.Add((receipt, impact.Target));
            }
            if (recovery is { } self)
                ConfirmComboRecovery(input, self, execution, sequence, checked((byte)impacts.Count), impactOnly);
            ConfirmNativeInput(origin);
            foreach (var hit in hits) ApplyConfirmedWeaponRecovery(potency, hit.Receipt, hit.Target);
            return true;
        }
        catch (Exception error)
        {
            completed(new(execution, "partial", "Composite response stopped without replay: " + error.Message,
                GlobalSequence: sequence, ResponseEmissionStarted: sequence != 0, ActionId: action,
                SourceEntityId: source.EntityId, TargetEntityId: source.EntityId));
            throw;
        }
    }

    private ComboInput ReadComboInput(string origin, uint action, JsonElement potency)
    {
        var attached = potency.GetProperty("comboHealing");
        var rule = CombatComboHealingRules.Embedded.Find(job, action, profile.Level);
        var continuation = comboContinuations.Contains(origin);
        if (rule == null || !attached.GetProperty("profile").ValueEquals(CombatComboHealingRules.Profile) ||
            attached.GetProperty("base").GetInt32() != rule.HealingPotency || !attached.GetProperty("trigger").ValueEquals(rule.Trigger) ||
            rule.Trigger == "combo" && !continuation || !transport.TryRead(source, out var actor, out _) ||
            actor is not { Alive: true, PartyMember: true } || actor.LocalPlayer != localPlayer || metadata(action) is not { } native ||
            !float.IsFinite(native.Range) || native.Range < 0 || native.AttackType is < 1 or > 6)
            throw new InvalidOperationException("Composite healing lost its accepted original combo or native source.");
        var count = potency.GetProperty("perTarget").GetArrayLength();
        if (count is < 1 or > 16 || rule.Trigger == "combo" && count != 1)
            throw new InvalidOperationException("Composite recovery exceeds its original hostile target contract.");
        return new(origin, action, potency, attached, actor, native, rule, continuation, BonusForInput(origin));
    }

    private bool UsesComboHitSettlement()
    {
        if (UsesLevel80JobRules) return true;
        if (UsesLevel100JobRules && NumericProfileId == CombatHitSettlement.Level100 && job is "PLD" or "DRK") return true;
        if (NumericProfileId != CombatHitSettlement.Level90) return false;
        return transport is OwnedWorldCombatTransport { JobSync: CombatJobSync.Level90Item635V1 } ||
            job is "WAR" or "PLD" && profile.Source.StartsWith(CombatConfiguredPartyAttributes.NpcContract90 + ";", StringComparison.Ordinal);
    }

    private List<ComboImpact> CollectComboImpacts(in ComboInput input, CombatNumericProfile numeric, int primaryPercent,
        out bool allowed, out uint healingBaseline)
    {
        var potency = input.Potency;
        var entries = potency.GetProperty("perTarget");
        var damageBase = potency.GetProperty("base").GetInt32();
        var settle = UsesComboHitSettlement();
        var rolls = settle ? DirectHitInputs(potency, false, false, false, false, false) : null;
        var damage = DirectCombatCalculator.Calculate(new(damageFormula, damageBase, numeric));
        var healing = CombatSourceHealingCalculator.Calculate(input.Rule.HealingPotency, numeric);
        if (!damage.Supported || !healing.Supported) throw new InvalidOperationException(damage.Supported ? healing.Reason : damage.Reason);
        healingBaseline = healing.Baseline;
        var frozen = directTargetSnapshots.GetValueOrDefault(input.Origin);
        var selected = new List<ComboImpact>(entries.GetArrayLength());
        allowed = false;
        foreach (var entry in entries.EnumerateArray())
        {
            var index = entry.GetProperty("target").GetInt32();
            var target = frozen != null ? frozen.Targets.GetValueOrDefault(index) : enemies.GetValueOrDefault(index);
            if (target == null || !transport.TryRead(target, out var enemy, out _) || enemy is not { Alive: true, Targetable: true, Hostile: true } ||
                frozen is not { Confirmed: true } && System.Numerics.Vector3.Distance(input.Actor.Position, enemy.Position) >
                    input.Native.EffectiveRange + input.Actor.HitboxRadius + enemy.HitboxRadius)
            {
                CancelledTargets++;
                continue;
            }
            var admission = CombatDamageAdmission.Quote(transport, source, target, input.Action, CombatDamageCategory.Direct);
            var permitted = admission.Decision.State == CombatDamageAdmissionState.Allowed;
            allowed |= permitted;
            CombatHitResult? hit = null;
            if (settle && permitted)
            {
                if (rolls == null || !rolls.TryGetValue(index, out var roll))
                    throw new InvalidOperationException("Missing the configured tank's direct damage snapshot.");
                hit = CombatHitSettlement.Direct(numeric, damageFormula, roll, hitSettlement!.Roll(), MedicineAt(roll), primaryPercent);
                if (hit != null) hit = input.Bonus.Apply(admission.Decision.Adjust(hit));
            }
            var amount = hit?.Amount ?? input.Bonus.Damage(admission.Decision.Adjust(
                ComboAmount(damage.Amount, entry.GetProperty("potency").GetDecimal(), damageBase)));
            selected.Add(new(target, enemy, admission, amount, hit));
        }
        // Validate after all rolls, in the same order as the source. At most sixteen entries, usually one.
        for (var i = 1; i < selected.Count; ++i)
            for (var j = 0; j < i; ++j)
                if (selected[i].Target == selected[j].Target)
                    throw new InvalidOperationException("Composite recovery contains repeated hostile recipients.");
        return selected;
    }

    private static uint ComboAmount(uint baseline, decimal normalized, int raw)
    {
        var value = decimal.Floor(baseline * normalized / raw);
        return value is > 0 and <= 0xFFFFFF ? (uint)value :
            throw new InvalidOperationException("Composite amount exceeds the reviewed native encoding.");
    }

    private ComboRecovery PrepareComboRecovery(in ComboInput input, uint baseline, Guid execution)
    {
        var critical = input.Healing.GetProperty("critical").GetBoolean();
        var (amount, steps) = input.Bonus.Apply(ComboAmount(baseline,
            input.Healing.GetProperty("healingPotency").GetDecimal(), input.Rule.HealingPotency), healing: true,
            original: new Dictionary<string, decimal> { ["sourceCritical"] = critical ? 1 : 0 });
        CombatNativeHealerBarrierPlan? barrier = null;
        if (input.Healing.GetProperty("shield").GetBoolean())
        {
            var reason = "Exact composite barrier transport is unavailable.";
            barrier = (transport as ICombatComboBarrierTransport)?.PrepareComboBarrier(source, input.Action,
                profile.Level, amount, critical, execution, out reason);
            if (barrier == null)
            {
                RejectedBarriers++;
                BarrierReason = reason;
            }
        }
        return new(amount, steps, barrier);
    }

    private ActionEffectData ComboResponse(in ComboInput input, List<ComboImpact> impacts, ComboRecovery? recovery)
    {
        var targets = new List<ActionEffectTarget>(impacts.Count + (recovery.HasValue ? 1 : 0));
        foreach (var impact in impacts)
        {
            var id = new GameObjectId { Id = impact.Target.GameObjectId };
            targets.Add(new(id, !impact.Allowed ? CombatBlockedDamage.Effects(impact.Admission, input.Continuation) :
                [WithHitFlags(ActionEffectEntry.Damage(impact.Actor.PracticeProtected ? 0 : impact.Amount, input.Native.AttackType), impact.Hit),
                    ActionEffectEntry.ActionMarker(input.Action, input.Continuation)]));
        }
        if (recovery is { } self) targets.Add(new(new GameObjectId { Id = source.GameObjectId }, [ActionEffectEntry.Healing(self.Amount)]));
        return new(input.Action, ActionType.Action, 0, (ushort)input.Action, 0, 0, input.Actor.Rotation, input.Actor.Position,
            AnimationTarget: targets[0].Id, Targets: targets,
            SourceSequence: localPlayer && nativeSequences.TryGetValue(input.Origin, out var sequence) ? sequence : (ushort)0);
    }

    private CombatResolutionResult? ConfirmComboImpact(in ComboInput input, in ComboImpact impact, uint sequence, byte index, bool impactOnly)
    {
        var execution = Guid.NewGuid();
        if (!CombatDamageAdmission.Current(transport, impact.Admission))
            throw new InvalidOperationException("Composite damage admission changed after emission.");
        var delta = impact.Allowed ? CombatDamageAdmission.Apply(transport, impact.Admission, impact.Amount, execution) : 0;
        var expected = impact.Allowed ? impact.Actor.BoundedDamage(impact.Amount) : 0;
        var after = impact.Actor.Health - expected;
        if (delta != expected) throw new InvalidOperationException("Composite damage delta differs from its native receipt.");
        if (!impactOnly) transport.Confirm(impact.Target, sequence, index, after);
        else if (impact.Allowed && !impact.Actor.PracticeProtected)
            ((ICombatPeriodicTransport)transport).PresentDirectDamage(source, impact.Target, input.Action, impact.Amount, impact.Hit?.EffectFlags ?? 0);
        if (!transport.TryRead(impact.Target, out var current, out _) || current?.Health != after)
            throw new InvalidOperationException("Composite damage confirmation failed readback.");
        RecordHostileApplication(input.Potency, impact.Target, sequence, impact.Admission.Decision.State, false);
        if (!impact.Allowed)
        {
            ReportBlockedDamage(impact.Admission, execution, sequence, after);
            return null;
        }
        var result = new CombatResolutionResult(execution, "applied", "Original damage and derived self recovery share one native release.",
            impact.Amount, delta, impact.Actor.Health, after, sequence, true, Revision, "source-composite-reference-unvalidated",
            false, input.Action, source.EntityId, impact.Target.EntityId);
        result = WithHitEvidence(result, impact.Hit, false);
        PublishConfirmedAction(input.Potency, result, false, false);
        completed(result);
        return result;
    }

    private void ConfirmComboRecovery(in ComboInput input, in ComboRecovery recovery, Guid execution, uint sequence, byte index, bool impactOnly)
    {
        var actor = input.Actor;
        if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true } ||
            owner.Health != actor.Health || owner.MaxHealth != actor.MaxHealth)
            throw new InvalidOperationException("Composite recovery source changed after its damage confirmation.");
        var delta = transport.ApplyHealing(source, recovery.Amount);
        var expected = Math.Min(recovery.Amount, actor.MaxHealth - actor.Health);
        var after = actor.Health + expected;
        if (delta != expected) throw new InvalidOperationException("Composite healing delta differs from its native receipt.");
        if (!impactOnly) transport.Confirm(source, sequence, index, after);
        else ((ICombatPeriodicTransport)transport).PresentPeriodicTick(source, recovery.Amount, true);
        if (!transport.TryRead(source, out var current, out _) || current?.Health != after)
            throw new InvalidOperationException("Composite healing confirmation failed readback.");
        var result = new CombatResolutionResult(execution, "applied", "Derived self healing confirmed with the source-frozen critical result.",
            recovery.Amount, delta, actor.Health, after, sequence, true, Revision, "source-composite-reference-unvalidated",
            false, input.Action, source.EntityId, source.EntityId, CalculationSteps: recovery.Steps);
        if (recovery.Barrier is { } plan) result = CommitComboBarrier(input.Origin, plan, result);
        ConfirmHealingFeedback(result, source);
        completed(result);
    }

    private CombatResolutionResult CommitComboBarrier(string origin, CombatNativeHealerBarrierPlan plan, CombatResolutionResult result)
    {
        var committed = ((ICombatHealerBarrierTransport)transport).CommitHealerBarrier(plan, result);
        BarrierReason = committed.Reason;
        if (committed.State == "registered")
        {
            AppliedBarriers += committed.Barriers.Count;
            foreach (var shield in committed.Barriers)
                RegisterSourceShield(plan.Execution, source, shield.Status, shield.Amount, shield.Duration, origin);
        }
        else RejectedBarriers++;
        if (committed.State == "uncertain") throw new InvalidOperationException(committed.Reason);
        return result with { ShieldRemaining = checked((uint)committed.Barriers.Sum(b => (long)b.Amount)), Reason = committed.Reason };
    }
}
