#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public enum CombatPeriodicStatusState { Missing, Active, Expired, Removed }
public interface ICombatPeriodicTransport : ICombatResolutionTransport
{
    bool AddPeriodicStatus(CombatActorToken source, CombatActorToken target, ushort status, float duration);
    CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source, CombatActorToken target, ushort status);
    void RemovePeriodicStatus(CombatActorToken source, CombatActorToken target, ushort status);
    void PresentDirectDamage(CombatActorToken source, CombatActorToken target, uint action, uint amount, byte flags) { }
    void PresentPeriodicTick(CombatActorToken target, uint amount, bool healing);
}
public sealed record CombatPeriodicRequest(Guid ExecutionId, CombatActorToken Source, CombatActorToken Target,
    CombatPeriodicDefinition Definition, CombatNumericProfile Profile, int SpellSpeed, uint JobId,
    CombatModifierContext Modifiers, CombatDeliverySpec Delivery, double PhaseOrigin, ushort SourceSequence = 0);
public sealed class CombatPeriodicApplicationPlan
{
    internal CombatPeriodicApplicationPlan(object owner, CombatPeriodicRequest request, CombatActorState source, CombatActorState target,
        DirectCombatResult tick, uint initial)
    { Owner = owner; Request = request; Source = source; Target = target; Tick = tick with { Steps = tick.Steps.ToImmutableDictionary() }; InitialAmount = initial; }
    internal object Owner { get; }
    public CombatPeriodicRequest Request { get; }
    public CombatActorState Source { get; }
    public CombatActorState Target { get; }
    public DirectCombatResult Tick { get; }
    public uint InitialAmount { get; }
    public CombatDamageAdmissionQuote? DamageAdmission { get; internal set; }
}
public sealed class CombatPeriodicResolutionService(ICombatPeriodicTransport transport, Action<CombatResolutionResult>? completed = null) : IDisposable
{
    private readonly CombatPeriodicClock clock = new(256, 128);
    private readonly object owner = new();
    private readonly Dictionary<Guid, CombatPeriodicRequest> executedRequests = new();
    private readonly Dictionary<Guid, CombatResolutionResult> executed = new();
    private readonly Dictionary<(Guid, long, ushort), Guid> sequences = new();
    private readonly Dictionary<CombatPeriodicKey, CombatPeriodicApplicationPlan> active = new();
    private readonly Dictionary<CombatPeriodicKey, double> phases = new();
    private Guid? run; private long generation; private bool disposed;
    private double lastNow = double.NegativeInfinity;
    private static bool Bounds(CombatActorState actor) => actor.MaxHealth > 0 && actor.Health <= actor.MaxHealth;
    private static CombatPeriodicKey Key(CombatPeriodicRequest r) => new(r.Source.WorldId, r.Source.InstanceId, r.Target.InstanceId, r.Definition.StatusId);
    private static CombatSelectedTargetRule Rule(CombatPeriodicRequest r) => new(
        r.Definition.Kind == CombatPeriodicKind.Healing ? CombatEffectKind.Heal : CombatEffectKind.Damage,
        true, true, true, false, r.Definition.Range);
    private static CombatResolutionResult Result(CombatPeriodicRequest r, string state, string reason) =>
        new(r.ExecutionId, state, reason, ActionId: r.Definition.ActionId, SourceEntityId: r.Source.EntityId, TargetEntityId: r.Target.EntityId,
            Calibration: "reference-baseline-unvalidated");
    public CombatPeriodicApplicationPlan? Prepare(CombatPeriodicRequest request, out CombatResolutionResult result)
    {
        result = Result(request, "unsupported", "Periodic request failed admission.");
        if (executed.TryGetValue(request.ExecutionId, out var existing))
        {
            result = executedRequests[request.ExecutionId] == request ? existing : existing with { State = "conflict", Reason = "Execution id reused with different input." };
            return null;
        }
        if (request.SourceSequence != 0 && sequences.TryGetValue((request.Source.InstanceId, request.Source.Generation, request.SourceSequence), out var priorId))
        { result = executed[priorId]; return null; }
        if (disposed || executed.Count >= 16384 || !transport.Ready || !transport.IsFrameworkThread || request.ExecutionId == Guid.Empty ||
            !CombatPeriodicDefinitions.IsReviewed(request.Definition) || request.Definition.StatusId > ushort.MaxValue ||
            (!double.IsFinite(request.PhaseOrigin) || Math.Abs(request.PhaseOrigin) > 1e12) || request.Source.WorldId != request.Target.WorldId || request.Source.Generation != request.Target.Generation ||
            request.Modifiers is not { Complete: true, Critical: false, DirectHit: false, Variance: 1m, ExtraDamageMultiplier: 1m } ||
            string.IsNullOrWhiteSpace(request.Modifiers.Evidence) || string.IsNullOrWhiteSpace(request.Delivery.Evidence) ||
            !float.IsFinite(request.Delivery.AnimationLock) || request.Delivery.AnimationLock < 0 || request.Delivery.AnimationLock > 10 || request.Delivery.SpellId != request.Definition.ActionId || request.Delivery.ComboMarker != CombatComboMarker.None)
            return null;
        if (!transport.TryRead(request.Source, out var source, out var reason) || source == null ||
            !transport.TryRead(request.Target, out var target, out reason) || target == null || !source.Alive || !target.Alive || !Bounds(source) || !Bounds(target) ||
            source.Hostile || !source.PartyMember || Rule(request).Rejection(source, target) != null ||
            (source.LocalPlayer ? request.SourceSequence == 0 : request.SourceSequence != 0)) return null;
        if (run != null && (run != request.Source.WorldId || generation != request.Source.Generation))
        { result = Result(request, "stale", "Use a new service for a new owned world generation."); return null; }
        var tick = CombatPeriodicCalculator.Calculate(request.Definition, request.Profile, request.SpellSpeed, request.JobId);
        if (!tick.Supported) { result = Result(request, "unsupported", tick.Reason); return null; }
        uint initial = 0;
        if (request.Definition.InitialPotency > 0)
        {
            var calc = DirectCombatCalculator.Calculate(new(DirectFormula.CasterDamage, request.Definition.InitialPotency, request.Profile));
            if (!calc.Supported || calc.Amount > 0xFFFFFF || request.Delivery.AttackType is < 1 or > 6) return null;
            initial = calc.Amount;
        }
        var plan = new CombatPeriodicApplicationPlan(owner, request, source, target, tick, initial);
        if(request.Definition.Kind==CombatPeriodicKind.MagicalDamage)
            plan.DamageAdmission=CombatDamageAdmission.Quote(transport,request.Source,request.Target,request.Definition.ActionId,CombatDamageCategory.PeriodicApplication);
        result = Result(request, "planned", "Frozen source-reviewed periodic snapshot; reference timing and formula remain unvalidated.");
        return plan;
    }
    public CombatResolutionResult Apply(CombatPeriodicApplicationPlan plan, double now)
    {
        var r = plan.Request;
        if (executed.TryGetValue(r.ExecutionId, out var prior)) return executedRequests[r.ExecutionId] == r ? prior : prior with { State = "conflict", Reason = "Execution id reused with different input." };
        if (disposed || !ReferenceEquals(plan.Owner, owner) || executed.Count >= 16384 ||
            (!double.IsFinite(now) || Math.Abs(now) > 1e12) || now < lastNow || !transport.Ready || !transport.IsFrameworkThread ||
            active.Count >= 256 && !active.ContainsKey(Key(r))) return Result(r, "stale", "Invalid plan, time, capacity or owned context.");
        if (!transport.TryRead(r.Source, out var source, out _) || source == null || !source.Alive ||
            !transport.TryRead(r.Target, out var target, out _) || target == null || !target.Alive || !Bounds(source) || !Bounds(target) || Rule(r).Rejection(source, target) != null ||
            target.Health != plan.Target.Health || target.PracticeProtected != plan.Target.PracticeProtected)
            return Result(r, "stale", "Source/target changed before application.");
        var sequenceKey = (r.Source.InstanceId, r.Source.Generation, r.SourceSequence);
        if (source.LocalPlayer && sequences.TryGetValue(sequenceKey, out var priorId)) return executed[priorId];
        if (run == null) { run = r.Source.WorldId; generation = r.Source.Generation; clock.Reset(run.Value, generation); }
        if (run != r.Source.WorldId || generation != r.Source.Generation) return Result(r, "stale", "Wrong world generation.");
        executedRequests.Add(r.ExecutionId, r);
        executed.Add(r.ExecutionId, Result(r, "executing", "Reserved before emission."));
        if (source.LocalPlayer) sequences.Add(sequenceKey, r.ExecutionId);
        lastNow = now;
        uint sequence = 0, delta = 0; bool issued = false;
        CombatResolutionResult Finish(string state, string reason)
        {
            var result = Result(r, state, reason) with { NominalAmount = plan.InitialAmount, AppliedDelta = delta,
                HealthBefore = target.Health, HealthAfter = transport.TryRead(r.Target, out var read, out _) ? read!.Health : 0,
                GlobalSequence = sequence, ResponseEmissionStarted = issued, FormulaRevision = plan.Tick.FormulaRevision, CalculationSteps = plan.Tick.Steps };
            executed[r.ExecutionId] = result; Notify(result); return result;
        }
        try
        {
            var admission=r.Definition.Kind==CombatPeriodicKind.MagicalDamage?CombatDamageAdmission.Quote(transport,r.Source,r.Target,r.Definition.ActionId,CombatDamageCategory.PeriodicApplication):null;
            if(admission is{} blocked&&blocked.Decision.State!=CombatDamageAdmissionState.Allowed)
            {
                var acknowledgement=CombatBlockedDamage.Respond(transport,blocked,r.ExecutionId,r.SourceSequence);
                sequence=acknowledgement.GlobalSequence;issued=acknowledgement.ResponseEmissionStarted;
                return Finish(acknowledgement.State,acknowledgement.Reason);
            }
            var list = new List<ActionEffectEntry>();
            if (plan.InitialAmount > 0) list.Add(ActionEffectEntry.Damage(target.PracticeProtected ? 0 : plan.InitialAmount, r.Delivery.AttackType));
            list.Add(ActionEffectEntry.StatusGain((ushort)r.Definition.StatusId)); list.Add(ActionEffectEntry.ActionMarker(r.Definition.ActionId));
            var id = new GameObjectId { Id = r.Target.GameObjectId };
            issued = true;
            sequence = transport.Emit(r.Source, new(r.Definition.ActionId, ActionType.Action, r.Delivery.AnimationLock,
                r.Delivery.SpellId, r.Delivery.AnimationVariation, r.Delivery.Flags, source.Rotation, source.Position,
                AnimationTarget: id, Targets: [new(id, list)], SourceSequence: r.SourceSequence));
            if (sequence == 0) { issued = false; return Finish("failed", "No response sequence; no status or HP mutation."); }
            if (plan.InitialAmount > 0) delta = CombatDamageAdmission.Apply(transport,admission!,plan.InitialAmount,r.ExecutionId);
            var expected = target.PracticeProtected ? 0 : Math.Min(plan.InitialAmount, target.Health);
            if (delta != expected || !transport.TryRead(r.Target, out var after, out _) || after == null || after.Health != target.Health - expected)
                return Finish("partial", "Initial HP readback failed; never replay application.");
            if (!after.Alive) { transport.Confirm(r.Target, sequence, 0, after.Health); return Finish("applied", "Initial component killed target; no periodic status attached."); }
            if (!transport.AddPeriodicStatus(r.Source, r.Target, (ushort)r.Definition.StatusId, r.Definition.DurationSeconds))
                return Finish("partial", "Status attach failed after response; not replayed.");
            transport.Confirm(r.Target, sequence, 0, after.Health);
            if (!transport.TryRead(r.Target, out var confirmed, out _) || confirmed == null || confirmed.Health != after.Health)
            { transport.RemovePeriodicStatus(r.Source, r.Target, (ushort)r.Definition.StatusId); return Finish("partial", "Post-confirm ownership/HP mismatch."); }
            if (!clock.TryUpsert(Key(r), generation, now, CombatPeriodicDefinitions.ReferenceTickIntervalSeconds,
                phases.GetValueOrDefault(Key(r), r.PhaseOrigin),
                now + r.Definition.DurationSeconds, false, CombatPeriodicDefinitions.Evidence, out _))
            { transport.RemovePeriodicStatus(r.Source, r.Target, (ushort)r.Definition.StatusId); return Finish("partial", "Clock admission failed after response; not replayed."); }
            phases.TryAdd(Key(r), r.PhaseOrigin);
            active[Key(r)] = plan; expiries[Key(r)] = now + r.Definition.DurationSeconds;
            return Finish("applied", "One application response and source-aware status; explicit reference periodic clock installed.");
        }
        catch (Exception e) { Cancel(Key(r)); return Finish(issued ? "partial" : "failed", "Stopped without replay: " + e.Message); }
    }
    public bool NeedsRefresh(CombatActorToken source, CombatActorToken target, uint status, double now, double within = 0)
    {
        if (disposed || !double.IsFinite(now) || !double.IsFinite(within) || within < 0) return false;
        var key = new CombatPeriodicKey(source.WorldId, source.InstanceId, target.InstanceId, status);
        return !active.ContainsKey(key) || !expiries.TryGetValue(key, out var expiry) || expiry <= now + within ||
            transport.PeriodicStatusState(source, target, (ushort)status) != CombatPeriodicStatusState.Active;
    }
    private readonly Dictionary<CombatPeriodicKey, double> expiries = new();
    public void Tick(double now)
    {
        if (disposed || !transport.Ready || !transport.IsFrameworkThread || (!double.IsFinite(now) || Math.Abs(now) > 1e12) || now < lastNow) return;
        lastNow = now;
        foreach (var (key, plan) in active.ToArray())
        {
            var r = plan.Request;
            if (!transport.TryRead(r.Source, out var source, out _) || source is not { Alive: true } ||
                !transport.TryRead(r.Target, out var target, out _) || target is not { Alive: true } ||
                transport.PeriodicStatusState(r.Source, r.Target, (ushort)key.StatusId) is CombatPeriodicStatusState.Missing or CombatPeriodicStatusState.Removed)
                Cancel(key);
        }
        foreach (var ticket in clock.ReserveUntil(now, 128))
        {
            if (!active.TryGetValue(ticket.Effect.Key, out var plan) || !clock.TryConsume(ticket)) continue;
            var r = plan.Request; var healing = r.Definition.Kind == CombatPeriodicKind.Healing;
            var execution = Guid.NewGuid(); uint delta = 0; bool issued = false;
            var steps = plan.Tick.Steps.ToDictionary(p => p.Key, p => p.Value);
            steps["periodicTick"] = 1; steps["statusId"] = r.Definition.StatusId; steps["tickAt"] = (decimal)ticket.At; steps["ordinal"] = ticket.Ordinal;
            CombatResolutionResult Outcome(string state, string reason, uint before, uint after) => Result(r, state, reason) with {
                ExecutionId = execution, NominalAmount = plan.Tick.Amount, AppliedDelta = delta, HealthBefore = before, HealthAfter = after,
                ResponseEmissionStarted = issued, FormulaRevision = plan.Tick.FormulaRevision, CalculationSteps = steps.ToImmutableDictionary() };
            uint before = 0;
            try
            {
                if (!transport.TryRead(r.Source, out var source, out _) || source is not { Alive: true } ||
                    !transport.TryRead(r.Target, out var target, out _) || target is not { Alive: true } || !Bounds(source) || !Bounds(target) ||
                    transport.PeriodicStatusState(r.Source, r.Target, (ushort)r.Definition.StatusId) is CombatPeriodicStatusState.Missing or CombatPeriodicStatusState.Removed) { Cancel(ticket.Effect.Key); continue; }
                before = target.Health;
                var admission=healing?null:CombatDamageAdmission.Quote(transport,r.Source,r.Target,r.Definition.ActionId,CombatDamageCategory.PeriodicTick);
                if(admission is{} blocked&&blocked.Decision.State!=CombatDamageAdmissionState.Allowed)
                {Notify(Outcome(blocked.Decision.State==CombatDamageAdmissionState.Denied?"denied":"unsupported",blocked.Decision.Reason,before,before));continue;}
                delta = healing ? transport.ApplyHealing(r.Target, plan.Tick.Amount) : CombatDamageAdmission.Apply(transport,admission!,plan.Tick.Amount,execution);
                var expected = healing ? Math.Min(plan.Tick.Amount, target.MaxHealth - before) : target.PracticeProtected ? 0 : Math.Min(plan.Tick.Amount, before);
                var expectedHp = healing ? before + expected : before - expected;
                CombatActorState? after = null;
                if (delta != expected || !transport.TryRead(r.Target, out after, out _) || after == null || after.Health != expectedHp)
                { Cancel(ticket.Effect.Key); Notify(Outcome("partial", "Periodic HP readback mismatch; reservation consumed, not replayed.", before, after?.Health ?? 0)); continue; }
                issued = true; transport.PresentPeriodicTick(r.Target, !healing && target.PracticeProtected ? 0 : plan.Tick.Amount, healing);
                Notify(Outcome("tick-applied", "Confirmed simulated HP delta; reference floating text only, no ability replay.", before, after.Health));
            }
            catch (Exception e) { Cancel(ticket.Effect.Key); Notify(Outcome("partial", "Periodic execution stopped without replay: " + e.Message, before, 0)); }
        }
        foreach (var key in active.Keys.Where(k => expiries.GetValueOrDefault(k, double.PositiveInfinity) <= now).ToArray())
            if (!clock.HasPendingThrough(key, now)) Cancel(key);
    }
    private void Notify(CombatResolutionResult result) { try { completed?.Invoke(result); } catch { } }
    private void Cancel(CombatPeriodicKey key)
    {
        clock.Cancel(key); expiries.Remove(key); phases.Remove(key);
        if (!active.Remove(key, out var plan)) return;
        try { transport.RemovePeriodicStatus(plan.Request.Source, plan.Request.Target, (ushort)key.StatusId); } catch { }
    }
    public void Dispose() { if (disposed) return; foreach (var key in active.Keys.ToArray()) Cancel(key); disposed = true; }
}
