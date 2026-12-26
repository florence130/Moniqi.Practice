#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

internal sealed record CombatSelectedTargetRule(CombatEffectKind Kind, bool CanTargetHostile, bool CanTargetSelf,
    bool CanTargetParty, bool CanTargetAlly, float? Range)
{
    public string? Rejection(CombatActorState source, CombatActorState target)
    {
        static bool Finite(CombatActorState actor) => float.IsFinite(actor.Position.X) && float.IsFinite(actor.Position.Y) && float.IsFinite(actor.Position.Z)
            && float.IsFinite(actor.Rotation) && float.IsFinite(actor.HitboxRadius) && actor.HitboxRadius >= 0;
        if (!Finite(source) || !Finite(target)) return "Combatant position/hitbox data is invalid.";
        var self = source.Token == target.Token;
        var hostile = source.Hostile != target.Hostile;
        if (!self && !target.Targetable) return "The selected target is not currently targetable.";
        if (Kind == CombatEffectKind.Damage && (!hostile || !CanTargetHostile)) return "This damage action cannot target the selected relation.";
        if (Kind == CombatEffectKind.Heal && (hostile || self && !CanTargetSelf
            || !self && !(target.PartyMember && CanTargetParty) && !CanTargetAlly))
            return "Friendly-NPC, party or self healing permissions are unresolved for this target.";
        if (!self && (Range == null || !float.IsFinite(Range.Value) || Range < 0)) return "The action's dynamic range has not been resolved.";
        if (!self && Vector3.Distance(source.Position, target.Position) > Range + source.HitboxRadius + target.HitboxRadius)
            return "The selected target is out of range.";
        return null;
    }
}

public sealed class CombatResolutionPlan
{
    internal CombatResolutionPlan(CombatResolutionRequest request, CombatActorState source, CombatActorState target,
        CombatEffectKind kind, uint amount, string revision, bool nativeValidated, IReadOnlyDictionary<string, decimal> steps, CombatSelectedTargetRule targetRule,
        CombatOwnedShieldPlan? shield = null)
    { Request = request; Source = source; Target = target; Kind = kind; Amount = amount; FormulaRevision = revision; NativeValidated = nativeValidated; CalculationSteps = steps; TargetRule = targetRule; Shield = shield; }
    public CombatResolutionRequest Request { get; }
    public CombatActorState Source { get; }
    public CombatActorState Target { get; }
    public CombatEffectKind Kind { get; }
    public uint Amount { get; }
    public string FormulaRevision { get; }
    public bool NativeValidated { get; }
    public IReadOnlyDictionary<string, decimal> CalculationSteps { get; }
    public CombatOwnedShieldPlan? Shield { get; }
    public CombatDamageAdmissionQuote? DamageAdmission { get; internal set; }
    public CombatDeathDamageQuote? DeathProtection {get;internal set;}
    internal CombatSelectedTargetRule TargetRule { get; }
}

public sealed partial class CombatResolutionService(CombatActionCatalog catalog, ICombatResolutionTransport transport)
{
    private readonly Dictionary<Guid, (string Fingerprint, CombatResolutionResult Result)> executed = [];
    private readonly Dictionary<(Guid World, Guid Source, long Generation, ushort Sequence), Guid> playerSequences = [];
    public const int MaximumExecutions = 16384;

    public CombatResolutionPlan? Prepare(CombatResolutionRequest request, out CombatResolutionResult result)
    {
        if (TryKnown(request, out result)) return null;
        var prepared = BuildPlan(request); result = prepared.Result;
        if(prepared.Plan is {Kind:CombatEffectKind.Damage} plan&&request.Formula!=CombatResolutionFormula.IncomingDamage)
            plan.DamageAdmission=CombatDamageAdmission.Quote(transport,request.Source,request.Target,request.ActionId,CombatDamageCategory.Direct);
        return prepared.Plan;
    }
    private static string Fingerprint(CombatResolutionRequest request) => JsonSerializer.Serialize(request with { GlobalNumbers = request.GlobalNumbers?.ToImmutableSortedDictionary()! });
    private bool TryKnown(CombatResolutionRequest request, out CombatResolutionResult result)
    {
        if (executed.TryGetValue(request.ExecutionId, out var prior))
        {
            result = prior.Fingerprint == Fingerprint(request) ? prior.Result : prior.Result with { State = "conflict", Reason = "The execution id was reused with different input; nothing was repeated." };
            return true;
        }
        var key = (request.Source.WorldId, request.Source.InstanceId, request.Source.Generation, request.SourceSequence);
        if (request.SourceSequence != 0 && playerSequences.TryGetValue(key, out var earlier)) { result = executed[earlier].Result; return true; }
        result = new(request.ExecutionId, "unknown", "No retained execution.", ActionId: request.ActionId, SourceEntityId: request.Source.EntityId, TargetEntityId: request.Target.EntityId); return false;
    }
    private (CombatResolutionPlan? Plan, CombatResolutionResult Result) BuildPlan(CombatResolutionRequest request)
    {
        (CombatResolutionPlan?, CombatResolutionResult) Reject(string reason) => (null, new(request.ExecutionId, "unsupported", reason,
            ActionId: request.ActionId, SourceEntityId: request.Source.EntityId, TargetEntityId: request.Target.EntityId));
        if (!transport.IsFrameworkThread || !transport.Ready) return Reject("A ready owned world on the Framework thread is required.");
        if(request.ActualMnk100!=null&&request.Formula!=CombatResolutionFormula.IncomingDamage)return Reject("Actual MNK100 incoming context cannot be attached to another formula.");
        if (request.ExecutionId == Guid.Empty || !request.ExclusiveResponseOwnership) return Reject("An execution id and exclusive ownership of this action response are required.");
        if (request.ActionId == 0 || request.ActionId > ushort.MaxValue) return Reject("This ordinary release-marker contract requires a 16-bit action id.");
        if (!transport.TryRead(request.Source, out var source, out var reason) || source == null) return Reject(reason);
        if (!transport.TryRead(request.Target, out var target, out reason) || target == null) return Reject(reason);
        if (!source.Alive || !target.Alive || target.MaxHealth == 0 || target.Health > target.MaxHealth) return Reject("Dead, missing or inconsistent combatants are unsupported.");
        if (source.Token.WorldId != target.Token.WorldId || source.Token.Generation != target.Token.Generation) return Reject("Source and target belong to different world generations.");
        if (source.LocalPlayer && request.SourceSequence == 0) return Reject("The actual resolved player's SourceSequence is required.");
        if (request.Formula == CombatResolutionFormula.IncomingDamage || request.IncomingDamage != null)
            return BuildIncomingPlan(request, source, target);
        CombatActionSpec? action;
        if (request.NpcActionDefinition != null)
        {
            if (source.LocalPlayer) return Reject("The local player cannot supply an NPC action definition.");
            action = request.NpcActionDefinition;
            if (action.ActionId != request.ActionId) return Reject("The NPC definition belongs to another action.");
        }
        else if (!catalog.TryGet(request.ActionId, out action) || action == null) return Reject("No source-backed action definition is available.");
        if (action.CastType != 1 || action.EffectRange != 0 || action.Effects.Length != 1) return Reject("Only one ordinary selected-target direct effect is supported.");
        if (CombatSecondaryEffects.Rejection(action, request.CoveredSecondaryEffects) is { } secondaryRejection) return Reject(secondaryRejection);
        var effect = action.Effects[0];
        if (effect.Source.RowId != request.ActionId || string.IsNullOrWhiteSpace(effect.Source.Sheet) || string.IsNullOrWhiteSpace(effect.Source.Field)
            || string.IsNullOrWhiteSpace(effect.Source.RawExpression)) return Reject("The action effect has missing or mismatched source provenance.");
        if (effect.Kind is not (CombatEffectKind.Damage or CombatEffectKind.Heal) || effect.TargetRule != "selected") return Reject("Periodic, shield, area or unresolved target rules are unsupported.");
        if (request.Profile == null || request.Profile.GameVersion != effect.Source.GameVersion) return Reject("A matching, explicit numeric profile is required.");
        if (request.GlobalNumbers == null) return Reject("Missing explicit raw expression globals.");
        if (!effect.TryResolvePotency(request.GlobalNumbers, out var potency, out reason)) return Reject(reason);
        if (action.ComboActionId != 0 && effect.RequiredComboActionId == null) return Reject("Combo potency selection is unresolved for this action.");
        if (effect.RequiredComboActionId is { } required && request.ActiveComboActionId != required) return Reject("The required combo predecessor is not active.");
        var modifiers = request.Modifiers;
        if (modifiers is not { Complete: true } || string.IsNullOrWhiteSpace(modifiers.Evidence)) return Reject("Explicit modifier/trait/target context is required.");
        if (modifiers.Critical || modifiers.DirectHit || modifiers.Variance != 1) return Reject("Critical, direct-hit and sampled variance rules are not implemented by the ordinary baseline.");
        if (modifiers.ExtraDamageMultiplier <= 0 || modifiers.ExtraDamageMultiplier > 10
            || modifiers.ExtraDamageMultiplier != 1 && (effect.Kind != CombatEffectKind.Damage || string.IsNullOrWhiteSpace(modifiers.ExtraDamageMultiplierSource)))
            return Reject("A bounded, separately sourced damage multiplier is required.");
        if (modifiers.ExtraDamageMultiplier != 1 && potency < 100) return Reject("Extra damage multiplier order around the below-100-potency correction is unresolved.");
        if (request.Delivery == null || string.IsNullOrWhiteSpace(request.Delivery.Evidence) || request.Delivery.SpellId == 0
            || !float.IsFinite(request.Delivery.AnimationLock) || request.Delivery.AnimationLock is < 0 or > 10) return Reject("Explicit source-backed presentation fields are required.");
        var range = action.Range >= 0 ? action.Range : request.TargetRules is { Evidence.Length: > 0 } ? request.TargetRules.DynamicRange : null;
        var targetRule = new CombatSelectedTargetRule(effect.Kind, action.CanTargetHostile, action.CanTargetSelf, action.CanTargetParty,
            request.TargetRules is { CanTargetAlly: true, Evidence.Length: > 0 }, range);
        if (targetRule.Rejection(source, target) is { } targetRejection) return Reject(targetRejection);
        uint amount; string revision; bool validated; var steps = new Dictionary<string, decimal>();
        if (effect.Kind == CombatEffectKind.Heal && request.Formula == CombatResolutionFormula.Level90DirectHealing)
        {
            var calculated = Level90HealingCandidate.Calculate(potency, request.Profile);
            if (!calculated.Supported) return Reject(calculated.Reason);
            amount = calculated.Baseline; revision = Level90HealingCandidate.SourceRevision; validated = calculated.NativeValidated;
            steps["healingMultiplier"] = calculated.HealingMultiplier;
            steps["baseline"] = amount; steps["ordinaryMinimum"] = calculated.Minimum; steps["ordinaryMaximum"] = calculated.Maximum;
        }
        else
        {
            var formula = request.Formula switch
            { CombatResolutionFormula.PhysicalDamage => DirectFormula.PhysicalDamage, CombatResolutionFormula.CasterDamage => DirectFormula.CasterDamage,
                CombatResolutionFormula.HistoricalDirectHealing => DirectFormula.HistoricalDirectHealing, _ => (DirectFormula)(-1) };
            if (effect.Kind == CombatEffectKind.Damage && formula == DirectFormula.HistoricalDirectHealing
                || effect.Kind == CombatEffectKind.Heal && formula != DirectFormula.HistoricalDirectHealing) return Reject("The chosen formula does not match this effect kind.");
            var calculated = DirectCombatCalculator.Calculate(new(formula, potency, request.Profile));
            if (!calculated.Supported) return Reject(calculated.Reason);
            amount = calculated.Amount; revision = calculated.FormulaRevision; validated = calculated.NativeValidated;
            foreach (var step in calculated.Steps) steps.Add(step.Key, step.Value);
        }
        if (modifiers.ExtraDamageMultiplier != 1)
        {
            steps["baselineAfterTrait"] = amount; steps["extraDamageMultiplier"] = modifiers.ExtraDamageMultiplier;
            var scaled = decimal.Floor(amount * modifiers.ExtraDamageMultiplier);
            if (scaled is < 1 or > uint.MaxValue) return Reject("The separate damage multiplier produced an unsupported native amount.");
            amount = (uint)scaled; steps["afterExtraDamage"] = amount;
            revision += "+post-trait-extra-candidate-v1"; validated = false;
        }
        if (effect.Kind == CombatEffectKind.Damage && (request.Delivery.AttackType is < 1 or > 6 || amount > 0xFFFFFF)) return Reject("Damage attack type or native 24-bit amount is unsupported.");
        if (effect.Kind == CombatEffectKind.Heal && amount > 0xFFFFFF) return Reject("Healing exceeds the reviewed native 24-bit amount.");
        var definition = request.NpcActionDefinition == null ? null : action with
        { Effects = action.Effects.Select(e => e with { UnresolvedConditions = e.UnresolvedConditions?.ToArray() }).ToArray(),
            RemainingGaps = action.RemainingGaps.ToArray(), SecondaryEffects = action.SecondaryEffects?.ToArray() };
        var frozen = request with { GlobalNumbers = request.GlobalNumbers.ToImmutableSortedDictionary(), NpcActionDefinition = definition,
            CoveredSecondaryEffects = request.CoveredSecondaryEffects?.ToImmutableArray() };
        var immutableSteps = steps.ToImmutableDictionary();
        var plan = new CombatResolutionPlan(frozen, source, target, effect.Kind, amount, revision, validated, immutableSteps, targetRule);
        var result = new CombatResolutionResult(request.ExecutionId, "planned", "Source-backed ordinary reference baseline; inspect formula/calibration status.", amount,
            FormulaRevision: revision, Calibration: validated ? "native-validated" : "reference-baseline-unvalidated", NativeValidated: validated,
            ActionId: request.ActionId, SourceEntityId: request.Source.EntityId, TargetEntityId: request.Target.EntityId, CalculationSteps: immutableSteps);
        return (plan, result);
    }

    private (CombatResolutionPlan? Plan, CombatResolutionResult Result) BuildIncomingPlan(
        CombatResolutionRequest request, CombatActorState source, CombatActorState target)
    {
        (CombatResolutionPlan?, CombatResolutionResult) Reject(string reason) => (null, new(request.ExecutionId, "unsupported", reason,
            ActionId: request.ActionId, SourceEntityId: request.Source.EntityId, TargetEntityId: request.Target.EntityId));
        if (request.Formula != CombatResolutionFormula.IncomingDamage || request.IncomingDamage == null ||
            source.LocalPlayer || !source.Hostile || target.Hostile || request.SourceSequence != 0 || request.NpcActionDefinition != null ||
            request.Profile != null || request.Modifiers != null)
            return Reject("Incoming settlement requires an owned hostile NPC source, friendly target and its explicit incoming formula; player/NPC potency overrides cannot substitute.");
        var incoming = request.IncomingDamage;
        if (incoming.Base?.ActionId != request.ActionId || incoming.Target?.EntityId != target.Token.EntityId ||
            incoming.Target?.GameObjectId != target.Token.GameObjectId)
            return Reject("Incoming action or target profile identity does not match the owned snapshot.");
        var frozenInput = incoming with { OrderedStages = incoming.OrderedStages?.ToImmutableArray() };
        if(request.ActualMnk100 is{} actual&&(transport is not ICombatMnk100IncomingTransport actualTransport||!actualTransport.IsCurrentMnk100Incoming(target.Token,actual)))
            return Reject("Actual MNK100 incoming context is not the current owned native recipient.");
        var calculated = request.ActualMnk100 is{} mnk100?IncomingDamageCalculator.CalculateMnk100(frozenInput,mnk100):IncomingDamageCalculator.Calculate(frozenInput);
        if (!calculated.Supported) return Reject(calculated.Reason);
        CombatDeathDamageQuote? prevention=null;
        if(transport is ICombatDeathProtectionTransport early&&!target.PracticeProtected&&!early.TryPrepareIncomingPrevention(target.Token,calculated.BeforeShield,request.LethalProtection,out prevention,out var preventionReason))return Reject(preventionReason);
        var immune=prevention?.Immune==true;
        CombatOwnedShieldPlan? shield = null;
        if (transport is ICombatShieldTransport shields)
        {
            if (!shields.TryPrepareShield(target.Token, incoming.ShieldAmount, target.PracticeProtected||immune ? 0 : calculated.BeforeShield,
                out shield, out var shieldRejection)) return Reject(shieldRejection);
        }
        else if (incoming.ShieldAmount != 0)
            return Reject("Nonzero shields require an exact owned shield ledger and readback transport.");
        var delivery = request.Delivery;
        if (delivery == null || string.IsNullOrWhiteSpace(delivery.Evidence) || delivery.SpellId != request.ActionId ||
            !float.IsFinite(delivery.AnimationLock) || delivery.AnimationLock is < 0 or > 10 ||
            delivery.AttackType is < 1 or > 6 || (incoming.DamageType == IncomingDamageType.Magical ? delivery.AttackType != 5 : delivery.AttackType is < 1 or > 4))
            return Reject("Incoming delivery must explicitly match action identity and physical/magical damage type.");
        if (request.TargetRules is not { Evidence.Length: > 0, DynamicRange: >= 0 } rules)
            return Reject("Incoming selection requires explicit geometry/range context from the caller.");
        var targetRule = new CombatSelectedTargetRule(CombatEffectKind.Damage, true, false, false, false, rules.DynamicRange);
        if (targetRule.Rejection(source, target) is { } rejection) return Reject(rejection);
        if (!immune&&calculated.HealthDamage > 0xFFFFFF) return Reject("Incoming damage exceeds the supported native 24-bit effect encoding.");
        var frozen = request with { IncomingDamage = frozenInput, GlobalNumbers = request.GlobalNumbers?.ToImmutableSortedDictionary() ?? ImmutableSortedDictionary<uint, int>.Empty };
        var mutableSteps=calculated.Steps.ToDictionary(p=>p.Key,p=>p.Value);
        if(immune){mutableSteps["sourceImmunityBeforeShield"]=calculated.BeforeShield;mutableSteps["shieldAbsorbed"]=0;mutableSteps["healthDamage"]=0;}
        var steps = mutableSteps.ToImmutableDictionary();
        var plan = new CombatResolutionPlan(frozen, source, target, CombatEffectKind.Damage, immune?0:calculated.HealthDamage,
            calculated.FormulaRevision, false, steps, targetRule, shield);
        plan.DeathProtection=prevention;
        if(prevention==null&&transport is ICombatDeathProtectionTransport protection&&!target.PracticeProtected){if(!protection.TryPrepareDeathDamage(target.Token,plan.Amount,request.LethalProtection,out var quoted,out var protectionReason))return Reject(protectionReason);plan.DeathProtection=quoted;}
        return (plan, new(request.ExecutionId, "planned", calculated.Reason, immune?0:calculated.HealthDamage,
            FormulaRevision: calculated.FormulaRevision, Calibration: "reference-baseline-unvalidated", ActionId: request.ActionId,
            SourceEntityId: source.Token.EntityId, TargetEntityId: target.Token.EntityId, CalculationSteps: steps));
    }

    public CombatResolutionResult Resolve(CombatResolutionRequest request)
    { var plan = Prepare(request, out var result); return plan == null ? result : Apply(plan); }

    public bool IsCurrent(CombatResolutionPlan plan,out string reason)
    {
        reason="The owned response is no longer ready.";
        if(!transport.IsFrameworkThread||!transport.Ready||executed.ContainsKey(plan.Request.ExecutionId)||
            !transport.TryRead(plan.Request.Source,out var source,out reason)||source==null||
            !transport.TryRead(plan.Request.Target,out var target,out reason)||target==null)return false;
        var rejection=PreEmissionRejection(plan,source,target);reason=rejection??"";return rejection==null;
    }

    public CombatResolutionResult Apply(CombatResolutionPlan plan)
    {
        var request = plan.Request;
        var fingerprint = Fingerprint(request);
        if (executed.TryGetValue(request.ExecutionId, out var prior))
            return prior.Fingerprint == fingerprint ? prior.Result : prior.Result with { State = "conflict", Reason = "The execution id was reused with different input; nothing was repeated." };
        var sequenceKey = (request.Source.WorldId, request.Source.InstanceId, request.Source.Generation, request.SourceSequence);
        if (plan.Source.LocalPlayer && playerSequences.TryGetValue(sequenceKey, out var earlier)) return executed[earlier].Result;
        CombatResolutionResult Result(string state, string reason, bool issued = false, uint sequence = 0, uint delta = 0, uint after = 0) =>
            new(request.ExecutionId, state, reason, plan.Amount, delta, plan.Target.Health, after, sequence, issued, plan.FormulaRevision,
                plan.NativeValidated ? "native-validated" : "reference-baseline-unvalidated", plan.NativeValidated,
                request.ActionId, request.Source.EntityId, request.Target.EntityId, plan.CalculationSteps,
                state == "applied" ? plan.Shield?.Preview.Absorbed ?? 0 : 0,
                state == "applied" ? plan.Shield?.Preview.Entries.Aggregate(0u, (sum, entry) => checked(sum + entry.After)) ?? 0 : 0);
        if (!transport.IsFrameworkThread || !transport.Ready) return Result("stale", "The owned world is no longer ready on the Framework thread.");
        if (executed.Count >= MaximumExecutions) return Result("capacity", "Execution retention is full; create a new service for a new world generation.");
        if (!transport.TryRead(request.Source, out var source, out var reason) || source == null
            || !transport.TryRead(request.Target, out var target, out reason) || target == null) return Result("stale", reason);
        if (PreEmissionRejection(plan, source, target) is { } targetRejection) return Result("stale", targetRejection);
        var pending = Result("executing", "Execution reserved before any response was emitted.");
        executed.Add(request.ExecutionId, (fingerprint, pending));
        if (source.LocalPlayer) playerSequences.Add(sequenceKey, request.ExecutionId);
        var issued = false; uint sequence = 0; uint applied = 0;
        CombatResolutionResult Finish(CombatResolutionResult result)
        {
            if (result.ResponseEmissionStarted && result.State != "applied" && plan.DeathProtection?.Immune!=true && plan.Shield != null && transport is ICombatShieldTransport shields)
                shields.MarkShieldUncertain(request.ExecutionId, plan.Shield);
            if(result.ResponseEmissionStarted&&result.State!="applied"&&plan.DeathProtection is{} death)((ICombatDeathProtectionTransport)transport).MarkDeathDamageUncertain(death,result.Reason);
            executed[request.ExecutionId] = (fingerprint, result); return result;
        }
        try
        {
            var admission=plan.Kind==CombatEffectKind.Damage&&request.Formula!=CombatResolutionFormula.IncomingDamage
                ?CombatDamageAdmission.Quote(transport,request.Source,request.Target,request.ActionId,CombatDamageCategory.Direct):null;
            if(admission is{} blocked&&blocked.Decision.State!=CombatDamageAdmissionState.Allowed)
                return Finish(CombatBlockedDamage.Respond(transport,blocked,request.ExecutionId,request.SourceSequence,
                    request.Delivery.ComboMarker==CombatComboMarker.Continuation));
            var shown = plan.Kind == CombatEffectKind.Damage && target.PracticeProtected ? 0 : plan.Amount;
            var effects = new List<ActionEffectEntry>
            { plan.Kind == CombatEffectKind.Damage ? plan.DeathProtection?.Immune==true?ActionEffectEntry.Invulnerable():ActionEffectEntry.Damage(shown, request.Delivery.AttackType) : ActionEffectEntry.Healing(shown) };
            effects.Add(ActionEffectEntry.ActionMarker(request.ActionId, request.Delivery.ComboMarker == CombatComboMarker.Continuation));
            issued = true;
            var targetId = new GameObjectId { Id = target.Token.GameObjectId };
            sequence = transport.Emit(source.Token, new(request.ActionId, ActionType.Action, request.Delivery.AnimationLock,
                request.Delivery.SpellId, request.Delivery.AnimationVariation, request.Delivery.Flags, source.Rotation, source.Position,
                AnimationTarget: targetId, Targets: [new(targetId, effects)], SourceSequence: request.SourceSequence));
            if (sequence == 0) return Finish(Result("failed", "No native response was emitted; HP was not changed."));
            if (plan.DeathProtection?.Immune!=true && plan.Shield != null && transport is ICombatShieldTransport shieldTransport &&
                !shieldTransport.ConsumeShield(request.ExecutionId, plan.Shield, out reason))
                return Finish(Result("partial", "Response emitted but exact shield consumption was not confirmed: " + reason, true, sequence));
            applied = plan.Kind == CombatEffectKind.Damage ? admission!=null?CombatDamageAdmission.Apply(transport,admission,plan.Amount,request.ExecutionId):
                plan.DeathProtection is{} death?((ICombatDeathProtectionTransport)transport).ApplyDeathDamage(request.Source,request.ActionId,request.ExecutionId,death):transport.ApplyDamage(request.Source, target.Token, plan.Amount, request.ActionId, request.ExecutionId) : transport.ApplyHealing(target.Token, plan.Amount);
            if (!transport.TryRead(target.Token, out var updated, out reason) || updated == null) return Finish(Result("partial", "Response emitted but post-apply actor ownership was lost: " + reason, true, sequence, applied));
            var expectedDelta = plan.Kind == CombatEffectKind.Damage
                ? target.PracticeProtected ? 0 : plan.DeathProtection?.AppliedDamage ?? target.BoundedDamage(plan.Amount)
                : Math.Min(plan.Amount, target.MaxHealth - target.Health);
            var expectedHealth = plan.Kind == CombatEffectKind.Damage ? target.Health - expectedDelta : target.Health + expectedDelta;
            if (applied != expectedDelta || updated.Health != expectedHealth) return Finish(Result("partial", "Response emitted but HP application did not match the planned bounded delta.", true, sequence, applied, updated.Health));
            transport.Confirm(target.Token, sequence, 0, updated.Health);
            if (!transport.TryRead(target.Token, out var confirmed, out reason) || confirmed == null || confirmed.Health != expectedHealth)
                return Finish(Result("partial", "Confirmation was issued but final owned HP readback did not match.", true, sequence, applied, updated.Health));
            if(plan.DeathProtection is{} protectedDamage)((ICombatDeathProtectionTransport)transport).ConfirmDeathDamage(protectedDamage,sequence,request.ExecutionId);
            if(plan.Kind==CombatEffectKind.Heal&&transport is ICombatHealingFeedbackTransport healed)healed.ConfirmHealing(Result("applied","Native healing confirmed",true,sequence,applied,confirmed.Health),request.Source,target.Token);
            if (plan.DeathProtection?.Immune!=true && plan.Shield != null && transport is ICombatShieldTransport confirmedShields)
                confirmedShields.ConfirmShieldConsumption(request.ExecutionId, plan.Shield);
            if(plan.DeathProtection?.Immune!=true&&request.Formula==CombatResolutionFormula.IncomingDamage&&transport is ICombatIncomingDamageFeedbackTransport incomingFeedback)
                incomingFeedback.ConfirmIncomingDamage(request.ExecutionId,request.Source,target.Token,request.ActionId,sequence,0,
                    target.Health,confirmed.Health,plan.Amount,plan.Shield?.Preview.Absorbed??0,target.PracticeProtected,request.IncomingDamage?.DamageType);
            return Finish(Result("applied", "One response, bounded HP application and target confirmation completed; formula calibration remains explicit.", true, sequence, applied, confirmed.Health));
        }
        catch (Exception error) { return Finish(Result(issued ? "partial" : "failed", "Execution stopped without replay: " + error.Message, issued, sequence, applied)); }
    }

    private string? PreEmissionRejection(CombatResolutionPlan plan, CombatActorState source, CombatActorState target)
    {
        if(plan.Request.ActualMnk100 is{} mnk100&&(transport is not ICombatMnk100IncomingTransport actual||!actual.IsCurrentMnk100Incoming(target.Token,mnk100)))
            return "Actual MNK100 incoming equipment/stat ownership changed after planning.";
        if (!source.Alive || !target.Alive || target.Health != plan.Target.Health || target.MaxHealth != plan.Target.MaxHealth
            || target.PracticeProtected != plan.Target.PracticeProtected || source.Token != plan.Source.Token || target.Token != plan.Target.Token)
            return "The source/target or HP/protection state changed after planning.";
        if(plan.DeathProtection is{} death&&(transport is not ICombatDeathProtectionTransport protection||!protection.DeathDamageCurrent(death)))return "Death protection context changed after planning.";
        if (plan.Shield != null && (transport is not ICombatShieldTransport shields || !shields.ShieldPlanCurrent(plan.Shield, out _)))
            return "Exact shield context changed after planning.";
        return plan.TargetRule.Rejection(source, target) is { } reason ? "Target validation failed before response emission: " + reason : null;
    }
}

public sealed partial class OwnedWorldCombatTransport(SimWorld world, Guid worldId, Func<long> generation, Func<bool> frameworkThread, Func<bool> activeOwnedWorld) : ICombatResolutionTransport
{
    private sealed record Binding(CombatActorToken Token, SimCharacter Actor, IBattleCharaProxy Proxy);
    private readonly Dictionary<Guid, Binding> bindings = [];
    private readonly Dictionary<SimCharacter, Binding> lastBinding = new(ReferenceEqualityComparer.Instance);
    public bool IsFrameworkThread => frameworkThread();
    public bool Ready => IsFrameworkThread && activeOwnedWorld() && world.Map.IsInInstance;
    private bool Contains(SimCharacter actor)
    {
        if (world.Party.ContainsActor(actor)) return true;
        foreach (var child in world.Children)
            if (ReferenceEquals(child, actor)) return true;
        return false;
    }

    private static bool Matches(Binding binding, IBattleCharaProxy proxy, long currentGeneration) =>
        ReferenceEquals(binding.Proxy, proxy) && binding.Token.Generation == currentGeneration &&
        binding.Token.EntityId == proxy.EntityId && binding.Token.GameObjectId == proxy.GameObjectId.Id;

    public bool TryBind(SimCharacter actor, out CombatActorToken? token)
    {
        token = null;
        if (!Ready || !Contains(actor) || actor.Proxy is not { Exists: true } proxy || proxy.EntityId is 0 or 0xE0000000 || proxy.GameObjectId.Type != 0) return false;
        var currentGeneration = generation();
        if (lastBinding.TryGetValue(actor, out var latest))
        {
            if (Matches(latest, proxy, currentGeneration)) { token = latest.Token; return true; }
            // A previously seen proxy may return. Preserve its original token.
            foreach (var binding in bindings.Values)
                if (ReferenceEquals(binding.Actor, actor) && Matches(binding, proxy, currentGeneration))
                {
                    lastBinding[actor] = binding;
                    token = binding.Token;
                    return true;
                }
        }
        token = new(worldId, currentGeneration, Guid.NewGuid(), proxy.EntityId, proxy.GameObjectId.Id);
        bindings.Add(token.InstanceId, lastBinding[actor] = new(token, actor, proxy));
        return true;
    }
    private Binding? CurrentProxyBinding(CombatActorToken token) =>
        bindings.TryGetValue(token.InstanceId, out var binding) && binding.Token == token &&
        ReferenceEquals(binding.Actor.Proxy, binding.Proxy) && binding.Proxy.Exists &&
        binding.Proxy.EntityId == token.EntityId && binding.Proxy.GameObjectId.Id == token.GameObjectId ? binding : null;

    private Binding Get(CombatActorToken token)
    {
        if (!Ready || token.WorldId != worldId || token.Generation != generation() ||
            CurrentProxyBinding(token) is not { } binding || !Contains(binding.Actor))
            throw new InvalidOperationException("The combatant no longer belongs to this owned world generation.");
        return binding;
    }
    public bool TryRead(CombatActorToken token, out CombatActorState? actor, out string reason)
    {
        actor = null;
        try
        {
            var b = Get(token); var who = b.Actor; var proxy = b.Proxy;
            actor = new(token, who is SimPlayer, who is ISimPartyMember, who is SimEnemy enemy && enemy.SpawnConfig.IsHostile,
                !who.Dead && proxy.Health > 0, who is not SimEnemy npc || npc.Targetable, who.PracticeProtected || who.ResurrectionActionLocked,
                proxy.Health, proxy.MaxHealth, proxy.Position, proxy.Rotation, proxy.HitboxRadius)
                { HealthFloor = who is SimEnemy bounded ? Math.Min(proxy.Health, bounded.HealthFloor) : 0,
                  TimersHeld = who.TimersHeld };
            reason = ""; return true;
        }
        catch (Exception error) { reason = error.Message; return false; }
    }
    public uint Emit(CombatActorToken source, ActionEffectData action)
    {
        var b = Get(source);
        foreach (var target in action.Targets ?? [])
            if (!bindings.Values.Any(t => t.Token.GameObjectId == target.Id.Id && TryRead(t.Token, out _, out _))) throw new InvalidOperationException("Unowned response target.");
        var sequence = b.Proxy.ReceiveActionEffect(action);
        if (sequence != 0 && ForwardRoomPetAction != null) ObserveRoomPetAction(source, action);
        return sequence;
    }
    public uint ApplyDamage(CombatActorToken target, uint amount, uint actionId)
    {
        if(DamageAdmissionPolicy!=null)throw new InvalidOperationException("Encounter damage requires an explicit source-bound admission quote.");
        return Get(target).Actor.ApplyDamage(amount, actionId);
    }
    public uint ApplyDamage(CombatActorToken source, CombatActorToken target, uint amount, uint actionId, Guid executionId)
        => ApplyAdmittedDamage(QuoteDamage(source,target,actionId,CombatDamageCategory.Direct),amount,executionId);
    internal Func<SimCharacter, int>? EncounterHealingPercent { get; set; }
    internal int HealingPercent(CombatActorToken target) =>
        Math.Clamp(EncounterHealingPercent?.Invoke(Get(target).Actor) ?? 100, 0, 100);
    public uint ApplyHealing(CombatActorToken target, uint amount) => Get(target).Actor.ApplyHealing(amount);
    public void Confirm(CombatActorToken target, uint sequence, byte targetIndex, uint health) => Get(target).Proxy.ReceiveEffectResult(sequence, targetIndex, health);
}

public sealed class CombatPlayerResponseResolver(CombatResolutionService service, Func<PlayerAction, CombatResolutionRequest?> request,
    Action<CombatResolutionResult>? completed = null) : IPlayerActionResponseResolver
{
    public IPreparedPlayerActionResponse? Prepare(PlayerAction action)
    {
        if (action.Step != PlayerActionStep.Resolved || action.ActionType != ActionType.Action) return null;
        var input = request(action);
        if (input == null || input.ActionId != action.ActionId || input.SourceSequence != action.SourceSequence || input.Target.GameObjectId != action.TargetId) return null;
        var plan = service.Prepare(input, out var result);
        if (plan == null)
        {
            completed?.Invoke(result);
            return result.ResponseEmissionStarted ? new Retained(result.State is "applied" or "denied" or "unsupported" ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain) : null;
        }
        return new Prepared(service, plan, completed);
    }
    private sealed class Retained(PlayerActionResponseDisposition disposition) : IPreparedPlayerActionResponse
    { public PlayerActionResponseDisposition Commit() => disposition; }
    private sealed class Prepared(CombatResolutionService service, CombatResolutionPlan plan, Action<CombatResolutionResult>? completed) : IPreparedPlayerActionResponse
    {
        private PlayerActionResponseDisposition? disposition;
        public PlayerActionResponseDisposition Commit()
        {
            if (disposition is { } known) return known;
            var result = service.Apply(plan);
            disposition = result.ResponseEmissionStarted ? result.State is "applied" or "denied" or "unsupported" ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain : PlayerActionResponseDisposition.Fallback;
            completed?.Invoke(result); return disposition.Value;
        }
    }
}
