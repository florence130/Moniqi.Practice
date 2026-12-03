#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed class CombatIncomingBatchPlan
{
    internal CombatIncomingBatchPlan(Guid owner, CombatIncomingBatchRequest request, ImmutableArray<CombatResolutionPlan> targets, ImmutableArray<CombatActorState> visualTargets)
    { Owner = owner; Request = request; Targets = targets; VisualTargets = visualTargets; }
    internal Guid Owner { get; }
    public CombatIncomingBatchRequest Request { get; }
    public ImmutableArray<CombatResolutionPlan> Targets { get; }
    public ImmutableArray<CombatActorState> VisualTargets { get; }
}

public sealed partial class CombatResolutionService
{
    private readonly Guid batchPlanOwner = Guid.NewGuid();
    private readonly Dictionary<Guid, CombatIncomingBatchResult> incomingBatches = [];

    private static string BatchFingerprint(CombatIncomingBatchRequest request) => "incoming-batch-v1:" + JsonSerializer.Serialize(request with
    { Targets = request.Targets.Select(target => target with { GlobalNumbers = target.GlobalNumbers?.ToImmutableSortedDictionary() ?? ImmutableSortedDictionary<uint, int>.Empty }).ToImmutableArray(), VisualTargets = (request.VisualTargets??[]).ToImmutableArray() });

    private static IEnumerable<IncomingDamageStageKind> IncomingStageRoles(IncomingDamageInput input)
    {
        IncomingDamageStageKind? previous = null;
        foreach (var stage in input.OrderedStages ?? [])
        {
            var kind = stage?.Kind ?? (IncomingDamageStageKind)(-1);
            if (kind != IncomingDamageStageKind.Mitigation || previous != kind) yield return kind;
            previous = kind;
        }
    }

    private bool TryKnownBatch(CombatIncomingBatchRequest request, out CombatIncomingBatchResult result)
    {
        if (!executed.TryGetValue(request.ExecutionId, out var retained))
        { result = new(request.ExecutionId, "unknown", "No retained batch execution.", 0, false, []); return false; }
        incomingBatches.TryGetValue(request.ExecutionId, out var batch);
        result = batch != null && retained.Fingerprint == BatchFingerprint(request) ? batch :
            new(request.ExecutionId, "conflict", "The parent execution id belongs to different input or a single-target execution; no response was repeated.",
                batch?.GlobalSequence ?? retained.Result.GlobalSequence, batch?.ResponseEmissionStarted ?? retained.Result.ResponseEmissionStarted,
                batch?.Targets ?? []);
        return true;
    }

    public CombatIncomingBatchPlan? PrepareIncomingBatch(CombatIncomingBatchRequest request, out CombatIncomingBatchResult result)
    {
        CombatIncomingBatchResult Reject(string reason, IReadOnlyList<CombatIncomingBatchTargetResult>? targets = null) =>
            new(request.ExecutionId, "unsupported", reason, 0, false, targets ?? []);
        result = Reject("A parent execution id, source, delivery and1..32 non-null incoming targets are required.");
        if (request.ExecutionId == Guid.Empty || request.Source == null || request.Delivery == null ||
            request.Targets == null || request.Targets.Count is < 1 or > 32 || request.Targets.Any(target => target == null || target.Target == null)) return null;
        if (TryKnownBatch(request, out var retained)) { result = retained; return null; }
        if (!transport.IsFrameworkThread || !transport.Ready)
        { result = Reject("A ready owned world on the Framework thread is required."); return null; }
        var instances = new HashSet<Guid>(); var nativeIds = new HashSet<ulong>(); var entityIds = new HashSet<uint>();
        var plans = ImmutableArray.CreateBuilder<CombatResolutionPlan>(request.Targets.Count);
        var outcomes = ImmutableArray.CreateBuilder<CombatIncomingBatchTargetResult>(request.Targets.Count);
        IncomingDamageInput? definition = null;
        for (var i = 0; i < request.Targets.Count; i++)
        {
            var target = request.Targets[i];
            if (target.ExecutionId != request.ExecutionId || target.Source != request.Source || target.ActionId != request.ActionId ||
                target.Delivery != request.Delivery || target.Formula != CombatResolutionFormula.IncomingDamage ||
                !instances.Add(target.Target.InstanceId) || !nativeIds.Add(target.Target.GameObjectId) || !entityIds.Add(target.Target.EntityId))
            { result = Reject("Batch targets must share parent/source/action/delivery and have unique owned target instances and native identities."); return null; }
            if (definition != null && (target.IncomingDamage == null || target.IncomingDamage.Base != definition.Base ||
                target.IncomingDamage.DamageType != definition.DamageType || target.IncomingDamage.OrderSource != definition.OrderSource ||
                !IncomingStageRoles(target.IncomingDamage).SequenceEqual(IncomingStageRoles(definition))))
            { result = Reject("Mixed incoming base definitions, damage types or order policies cannot share one response."); return null; }
            var prepared = BuildPlan(target);
            outcomes.Add(new((byte)i, target.Target, prepared.Result));
            if (prepared.Plan == null)
            { result = Reject("Target" + i + " rejected before batch emission: " + prepared.Result.Reason, outcomes.ToImmutable()); return null; }
            if (plans.Count != 0 && prepared.Plan.Source != plans[0].Source)
            { result = Reject("The source snapshot changed while preparing the batch."); return null; }
            plans.Add(prepared.Plan); definition ??= target.IncomingDamage;
        }
        var visual = ImmutableArray.CreateBuilder<CombatActorState>();
        foreach(var token in request.VisualTargets??[])
        {
            if(token==null||plans.Count+visual.Count>=32||!instances.Add(token.InstanceId)||!nativeIds.Add(token.GameObjectId)||!entityIds.Add(token.EntityId)||
                !transport.TryRead(token,out var actor,out var why)||actor is not{Alive:true,Hostile:false})
            {result=Reject("Visual-only targets require unique current living friendly ownership and total native capacity32.");return null;}
            visual.Add(actor);
        }
        if(request.Presentation is{} presentation)
        {
            var p=presentation.Position;var source=plans[0].Source;
            if(presentation.AnimationTarget==null||string.IsNullOrWhiteSpace(presentation.Evidence)||
                !float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||!float.IsFinite(presentation.Rotation)||
                p!=source.Position||presentation.Rotation!=source.Rotation||
                (presentation.AnimationTarget!=source.Token&&!request.Targets.Any(t=>t.Target==presentation.AnimationTarget)&&!visual.Any(t=>t.Token==presentation.AnimationTarget)))
            {result=Reject("Explicit native presentation must retain a known animation target and its frozen source transform.");return null;}
        }
        var frozenPlans = plans.MoveToImmutable();
        var frozenRequest = request with { Targets = frozenPlans.Select(plan => plan.Request).ToImmutableArray(), VisualTargets = visual.Select(a=>a.Token).ToImmutableArray() };
        result = new(request.ExecutionId, "planned", "All incoming targets validated; nothing emitted or applied.", 0, false, outcomes.MoveToImmutable());
        return new(batchPlanOwner, frozenRequest, frozenPlans, visual.ToImmutable());
    }

    public CombatIncomingBatchResult ResolveIncomingBatch(CombatIncomingBatchRequest request)
    { var plan = PrepareIncomingBatch(request, out var result); return plan == null ? result : ApplyIncomingBatch(plan); }

    public CombatIncomingBatchResult ApplyIncomingBatch(CombatIncomingBatchPlan plan)
    {
        var request = plan.Request;
        CombatIncomingBatchResult Early(string state, string reason) => new(request.ExecutionId, state, reason, 0, false, []);
        if (plan.Owner != batchPlanOwner) return Early("unsupported", "The batch plan belongs to another service/transport owner.");
        if (TryKnownBatch(request, out var retained)) return retained;
        if (!transport.IsFrameworkThread || !transport.Ready) return Early("stale", "The owned world is no longer ready on the Framework thread.");
        if (executed.Count >= MaximumExecutions) return Early("capacity", "Execution retention is full; a new world generation requires a new service.");
        if (!transport.TryRead(request.Source, out var source, out var reason) || source == null) return Early("stale", reason);
        if (source.LocalPlayer || !source.Hostile) return Early("stale", "The incoming source no longer has its owned hostile NPC role.");
        foreach (var targetPlan in plan.Targets)
        {
            if (!transport.TryRead(targetPlan.Request.Target, out var target, out reason) || target == null) return Early("stale", reason);
            var rejection = PreEmissionRejection(targetPlan, source, target);
            if (target.Hostile || rejection != null)
                return Early("stale", target.Hostile ? "The incoming target is no longer friendly." : rejection!);
        }
        foreach(var visual in plan.VisualTargets)
            if(!transport.TryRead(visual.Token,out var current,out _)||current is not{Alive:true,Hostile:false}||current.Token!=visual.Token)
                return Early("stale","A frozen visual-only recipient changed before the exclusive response.");
        if(request.Presentation is{} presentation&&(presentation.Position!=source.Position||presentation.Rotation!=source.Rotation))
            return Early("stale","The original native release transform changed after its presentation snapshot.");
        var fingerprint = BatchFingerprint(request);
        var outcomes = plan.Targets.Select((target, i) => TargetResult(target, (byte)i, "reserved", "Reserved before batch emission.", false, 0)).ToArray();
        CombatIncomingBatchResult Save(string state, string why, bool issued, uint sequence)
        {
            var result = new CombatIncomingBatchResult(request.ExecutionId, state, why, sequence, issued, outcomes.ToImmutableArray());
            var aggregate = new CombatResolutionResult(request.ExecutionId, state, why,
                checked((uint)outcomes.Sum(target => (long)target.Result.NominalAmount)),
                checked((uint)outcomes.Sum(target => (long)target.Result.AppliedDelta)), GlobalSequence: sequence, ResponseEmissionStarted: issued,
                FormulaRevision: IncomingDamageCalculator.Revision, Calibration: "reference-baseline-unvalidated",
                ActionId: request.ActionId, SourceEntityId: request.Source.EntityId);
            executed[request.ExecutionId] = (fingerprint, aggregate); incomingBatches[request.ExecutionId] = result; return result;
        }
        Save("executing", "Parent reserved before any batch response emission.", false, 0);
        var issued = false; uint sequence = 0;
        try
        {
            var targets = plan.Targets.Select(target => new ActionEffectTarget(new GameObjectId { Id = target.Target.Token.GameObjectId },
                new[] { target.DeathProtection?.Immune==true?ActionEffectEntry.Invulnerable():ActionEffectEntry.Damage(target.Target.PracticeProtected ? 0 : target.Amount, request.Delivery.AttackType),
                    ActionEffectEntry.ActionMarker(request.ActionId, request.Delivery.ComboMarker == CombatComboMarker.Continuation) }))
                .Concat(plan.VisualTargets.Select(target=>new ActionEffectTarget(new GameObjectId{Id=target.Token.GameObjectId},new[]{ActionEffectEntry.ActionMarker(request.ActionId)}))).ToImmutableArray();
            issued = true;
            for (var i = 0; i < outcomes.Length; i++) outcomes[i] = TargetResult(plan.Targets[i], (byte)i, "uncertain", "Native emission has begun; no target application is yet established.", true, 0);
            Save("executing", "Batch emission has begun; the parent cannot be replayed.", true, 0);
            sequence = transport.Emit(source.Token, new(request.ActionId, ActionType.Action, request.Delivery.AnimationLock,
                request.Delivery.SpellId, request.Delivery.AnimationVariation, request.Delivery.Flags, request.Presentation?.Rotation??source.Rotation, request.Presentation?.Position??source.Position,
                AnimationTarget: request.Presentation is{} p?new GameObjectId{Id=p.AnimationTarget.GameObjectId}:targets[0].Id, Targets: targets, SourceSequence: 0));
            if (sequence == 0)
            {
                for (var i = 0; i < outcomes.Length; i++) outcomes[i] = TargetResult(plan.Targets[i], (byte)i, "not-emitted", "No native batch response was emitted; HP was not changed.", false, 0);
                return Save("failed", "No native batch response was emitted; every target HP is untouched.", false, 0);
            }
            for (var i = 0; i < outcomes.Length; i++) outcomes[i] = TargetResult(plan.Targets[i], (byte)i, "queued", "Shared response emitted; this indexed target is awaiting HP application and confirmation.", true, sequence);
            Save("executing", "Shared response emitted; all target entries retain the common global sequence.", true, sequence);
            for (var i = 0; i < plan.Targets.Length; i++)
            {
                var targetPlan = plan.Targets[i]; uint applied = 0; uint after = 0;
                try
                {
                    if (!transport.IsFrameworkThread || !transport.Ready ||
                        !transport.TryRead(targetPlan.Target.Token, out var target, out reason) || target == null ||
                        target.Token != targetPlan.Target.Token || target.Health != targetPlan.Target.Health || target.MaxHealth != targetPlan.Target.MaxHealth ||
                        target.PracticeProtected != targetPlan.Target.PracticeProtected)
                    { outcomes[i] = TargetResult(targetPlan, (byte)i, "partial", "Response queued, but target ownership/HP/protection changed before its application.", true, sequence); continue; }
                    if (targetPlan.DeathProtection?.Immune!=true && targetPlan.Shield != null && transport is ICombatShieldTransport shields &&
                        !shields.ConsumeShield(request.ExecutionId, targetPlan.Shield, out reason))
                    { outcomes[i] = TargetResult(targetPlan, (byte)i, "partial", "Response queued, but exact shield consumption did not confirm: " + reason, true, sequence); continue; }
                    applied = targetPlan.DeathProtection is{} death?((ICombatDeathProtectionTransport)transport).ApplyDeathDamage(request.Source,request.ActionId,request.ExecutionId,death):transport.ApplyDamage(request.Source, target.Token, targetPlan.Amount, request.ActionId, request.ExecutionId);
                    var expectedDelta = target.PracticeProtected ? 0 : targetPlan.DeathProtection?.AppliedDamage??Math.Min(targetPlan.Amount, target.Health);
                    var expectedHealth = target.Health - expectedDelta;
                    if (!transport.TryRead(target.Token, out var updated, out reason) || updated == null ||
                        applied != expectedDelta || updated.Health != expectedHealth)
                    { outcomes[i] = TargetResult(targetPlan, (byte)i, "partial", "Response queued, but bounded HP application/readback did not match.", true, sequence, applied, updated?.Health ?? 0); continue; }
                    after = updated.Health;
                    transport.Confirm(target.Token, sequence, (byte)i, after);
                    if (!transport.TryRead(target.Token, out var confirmed, out reason) || confirmed == null || confirmed.Health != expectedHealth)
                    { outcomes[i] = TargetResult(targetPlan, (byte)i, "partial", "Confirmation issued, but final owned HP readback did not match.", true, sequence, applied, after); continue; }
                    if(targetPlan.DeathProtection is{} protectedDamage)((ICombatDeathProtectionTransport)transport).ConfirmDeathDamage(protectedDamage,sequence,request.ExecutionId);
                    if (targetPlan.DeathProtection?.Immune!=true && targetPlan.Shield != null && transport is ICombatShieldTransport confirmedShields)
                        confirmedShields.ConfirmShieldConsumption(request.ExecutionId, targetPlan.Shield);
                    if(targetPlan.DeathProtection?.Immune!=true&&transport is ICombatIncomingDamageFeedbackTransport incomingFeedback)
                        incomingFeedback.ConfirmIncomingDamage(request.ExecutionId,request.Source,target.Token,request.ActionId,sequence,(byte)i,
                            target.Health,confirmed.Health,targetPlan.Amount,targetPlan.Shield?.Preview.Absorbed??0,target.PracticeProtected,targetPlan.Request.IncomingDamage?.DamageType);
                    outcomes[i] = TargetResult(targetPlan, (byte)i, "applied", "Shared response, bounded HP application and indexed target confirmation completed.", true, sequence, applied, confirmed.Health);
                }
                catch (Exception error)
                { outcomes[i] = TargetResult(targetPlan, (byte)i, "partial", "This queued target stopped without replay: " + error.Message, true, sequence, applied, after); }
                finally { Save("executing", "Shared response emitted; per-target application is in progress.", true, sequence); }
            }
            BlockUncertainShields();
            return Save(outcomes.All(target => target.Result.State == "applied") ? "applied" : "partial",
                "One shared response completed; inspect every indexed target outcome. No failed target is replayed.", true, sequence);
        }
        catch (Exception error)
        { BlockUncertainShields(); return Save(issued ? "partial" : "failed", "Batch stopped without replay: " + error.Message, issued, sequence); }

        void BlockUncertainShields()
        {
            if(issued&&transport is ICombatDeathProtectionTransport death)for(var index=0;index<outcomes.Length;index++)if(outcomes[index].Result.State!="applied"&&plan.Targets[index].DeathProtection is{} protection)death.MarkDeathDamageUncertain(protection,outcomes[index].Result.Reason);
            if (!issued || transport is not ICombatShieldTransport shields) return;
            for (var i = 0; i < outcomes.Length; i++)
                if (outcomes[i].Result.State != "applied" && plan.Targets[i].DeathProtection?.Immune!=true && plan.Targets[i].Shield is { } shield)
                    shields.MarkShieldUncertain(request.ExecutionId, shield);
        }
    }

    private static CombatIncomingBatchTargetResult TargetResult(CombatResolutionPlan plan, byte index, string state, string reason,
        bool issued, uint sequence, uint applied = 0, uint after = 0) => new(index, plan.Target.Token,
        new(plan.Request.ExecutionId, state, reason, plan.Amount, applied, plan.Target.Health, after, sequence, issued,
            plan.FormulaRevision, "reference-baseline-unvalidated", false, plan.Request.ActionId, plan.Source.Token.EntityId,
            plan.Target.Token.EntityId, plan.CalculationSteps,
            state == "applied" ? plan.Shield?.Preview.Absorbed ?? 0 : 0,
            state == "applied" ? plan.Shield?.Preview.Entries.Aggregate(0u, (sum, entry) => checked(sum + entry.After)) ?? 0 : 0));
}
