#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

internal sealed class DragoonWeavePlan90
{
    public sealed record Step(string Id, string Key, uint Action, double ReferenceAt, double From, double Until,
        bool FirstJump = false, bool WaitForRaidBuff = false);
    public enum State { Planned, Pending, CommandConfirmed, Missed, Invalidated }
    public sealed class Entry(Step step)
    {
        public Step Step { get; } = step;
        internal double OpensAt { get; init; }
        internal double ClosesAt { get; init; }
        public State State { get; internal set; }
        public string? SourceSequence { get; internal set; }
        public double? SubmittedAt { get; internal set; }
        public double? ConfirmedAt { get; internal set; }
        public string Reason { get; internal set; } = "Awaiting fixed original opportunity";
        public string? LastSlot { get; internal set; }
        internal Func<bool>? Confirmed, Failed;
        internal Func<string?>? ReadSourceSequence;
    }

    private readonly ImmutableArray<Step> steps;
    private readonly CombatJobModelBridge model;
    private readonly Func<bool> current;
    private double observedAt = double.NegativeInfinity;
    private readonly Entry[] priorityOrder;
    private bool retired;
    private CombatJobConfirmedAction? openingReceipt;
    private double? pendingMeleeInputAt;
    public double? FirstMeleeInputAt { get; private set; }
    public string? FirstMeleeSourceSequence { get; private set; }
    public double? PlanTime(double pullTime) => FirstMeleeInputAt is { } first ? pullTime - first : null;
    public IReadOnlyList<Entry> Entries { get; }
    private static bool InOpportunity(Entry entry, double time) => time >= entry.OpensAt && time < entry.ClosesAt;

    private Entry CreateEntry(Step step)
    {
        var opens = step.Key switch
        {
            "LIFE_SURGE" => steps.First(s => s.Key == step.Key).From,
            "STARDIVER" => steps.Last(s => s.Key == "GEIRSKOGUL" && s.ReferenceAt <= step.ReferenceAt).From,
            _ => step.From
        };
        var end = step.Key == "LIFE_SURGE" ? steps[^1].Until : steps
            .Where(s => s.Key == step.Key && s.From > step.From).Select(s => s.From).DefaultIfEmpty(steps[^1].Until).Min();
        return new(step) { OpensAt = opens, ClosesAt = end };
    }

    public bool ReferenceEnded(double now) => PlanTime(now) is { } time && double.IsFinite(time) && time > steps[^1].Until;
    public bool IsCurrent => !retired && current() && !model.Faulted && model.SourceDeathStateReason == null;

    public DragoonWeavePlan90(CombatJobModelBridge model, Func<bool> current, ImmutableArray<Step> steps)
    {
        if (model.JobKey != "DRG" || model.Level != 90)
            throw new InvalidOperationException("The opening DRG plan requires its original selected level90 source.");
        if (steps.IsDefaultOrEmpty) throw new ArgumentException("An opening requires at least one action.", nameof(steps));
        this.steps = steps;
        this.model = model;
        this.current = current;
        Entries = steps.Select(CreateEntry).ToArray();
        priorityOrder = Entries.OrderBy(e => e.Step.Key switch
        {
            "LANCE_CHARGE" => 0,
            "GEIRSKOGUL" => 1,
            "HIGH_JUMP" when e.Step.FirstJump => 2,
            "STARDIVER" => 3,
            "LIFE_SURGE" => 4,
            _ => 5
        }).ToArray();
    }

    public void ObserveMeleeReceipt(CombatJobConfirmedAction receipt, double pullTimeAtDelivery)
    {
        if (!IsCurrent || FirstMeleeInputAt != null || openingReceipt != null || receipt.Caster != model.SourceActor ||
            receipt.ReceiptId == Guid.Empty || receipt.GlobalSequence == 0 || !receipt.DirectDamage ||
            receipt.Kind != "weaponskill" || receipt.CasterJob != 22 ||
            receipt.ActionId is not (75 or 87 or 78 or 3554 or 3556 or 16479 or 25771 or 25772 or 36952) ||
            !double.IsFinite(pullTimeAtDelivery) || !double.IsFinite(receipt.SourceClock) ||
            !double.IsFinite(receipt.InputConfirmTime)) return;
        var inputAt = pullTimeAtDelivery - receipt.SourceClock + receipt.InputConfirmTime;
        if (!double.IsFinite(inputAt) || inputAt < 0 || inputAt > pullTimeAtDelivery) return;
        openingReceipt = receipt;
        pendingMeleeInputAt = inputAt;
    }

    public void Refresh(double now)
    {
        if (!double.IsFinite(now) || now < 0 || now < observedAt - .01 || !IsCurrent)
        { Retire("Original run, source life, model or pull clock changed"); return; }
        observedAt = now;
        if (FirstMeleeInputAt == null && openingReceipt is { } receipt && model.HasConfirmedPlannedInput(receipt.InputSequence))
        {
            FirstMeleeInputAt = pendingMeleeInputAt;
            FirstMeleeSourceSequence = receipt.InputSequence;
        }
        if (PlanTime(now) is not { } planTime)
        {
            foreach (var waiting in Entries.Where(e => e.State == State.Planned))
                waiting.Reason = "Awaiting first original melee weaponskill and its matching native receipt";
            return;
        }
        foreach (var entry in Entries)
        {
            if (entry.State == State.Pending)
            {
                entry.SourceSequence ??= entry.ReadSourceSequence?.Invoke();
                if (entry.Failed?.Invoke() == true)
                { entry.State = State.Invalidated; entry.Reason = "Original input or native receipt failed; no replay"; }
                else if (entry.Confirmed?.Invoke() == true)
                { entry.State = State.CommandConfirmed; entry.ConfirmedAt = now; entry.Reason = "Matching native command confirmed; original effects remain separate"; }
                else if (entry.SubmittedAt is { } submitted && now > submitted + 3)
                { entry.State = State.Missed; entry.Reason = "Native command confirmation deadline missed; no replay"; }
            }
            else if (entry.State == State.Planned && planTime >= entry.ClosesAt)
            { entry.State = State.Missed; entry.Reason = "Recovery opportunity superseded without a legal original input; last slot: " + (entry.LastSlot ?? "no selection observed"); }
        }
    }

    public void Retire(string reason)
    {
        retired = true;
        foreach (var entry in Entries.Where(e => e.State is State.Planned or State.Pending))
        { entry.State = State.Invalidated; entry.Reason = reason; }
    }

    internal CombatJobModelAction? Choose(double now, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held, Func<CombatJobModelAction, bool>? futureGcdAdmission,
        bool movementRequired, bool openingRaidBuffReady, out Entry? chosen)
    {
        Refresh(now); chosen = null;
        if (!IsCurrent || PlanTime(now) is not { } planTime) return null;
        foreach (var entry in priorityOrder)
        {
            if (entry.State != State.Planned || !InOpportunity(entry, planTime)) continue;
            var action = Eligible(entry, now, target, metadata, admitted, held, futureGcdAdmission, movementRequired, openingRaidBuffReady);
            if (action == null) continue;
            chosen = entry;
            return action;
        }
        return null;
    }

    internal static bool FitsPlannedWeave(string key, double remaining)
        => key == "STARDIVER" ? double.IsFinite(remaining) && remaining >= 1.2
            : CombatWeave90.Fits("DRG", key, remaining);

    internal CombatJobModelAction? Eligible(Entry entry, double now, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held, Func<CombatJobModelAction, bool>? futureGcdAdmission,
        bool movementRequired, bool openingRaidBuffReady)
    {
        Refresh(now);
        if (!IsCurrent || !Entries.Contains(entry) || entry.State is not (State.Planned or State.Pending) ||
            !double.IsFinite(now) || PlanTime(now) is not { } planTime || !InOpportunity(entry, planTime)) return null;
        var gcd = CombatJobActionPolicy.GcdRemaining(model);
        entry.LastSlot = $"chaos={model.Resource("DRG_CHAOS_COMBO_TRACKER")}; heavens={model.Resource("DRG_HEAVENS_COMBO_TRACKER")}; gcd={gcd:F3}; source={model.Snapshot.GetProperty("time").GetDouble():F3}";
        if (!model.SourceCanAct ||
            !FitsPlannedWeave(entry.Step.Key, gcd))
        { entry.Reason = "Original source lock or ready GCD leaves no complete weave"; return null; }
        if (movementRequired && entry.Step.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER")
        { entry.Reason = "Original jump held during required movement"; return null; }
        if (entry.Step.WaitForRaidBuff && planTime <= entry.Step.Until && !openingRaidBuffReady)
        { entry.Reason = "Awaiting actual opening Litany recipient coverage"; return null; }
        var next = futureGcdAdmission == null ? null : CombatDragoonCombo.Select(model, target, metadata,
            a => held?.Invoke(a) == true || !futureGcdAdmission(a), requireReady: false);
        entry.LastSlot = $"next={next?.Key ?? "unreachable-or-unknown"}; chaos={model.Resource("DRG_CHAOS_COMBO_TRACKER")}; heavens={model.Resource("DRG_HEAVENS_COMBO_TRACKER")}; gcd={CombatJobActionPolicy.GcdRemaining(model):F3}; source={model.Snapshot.GetProperty("time").GetDouble():F3}";
        bool Active(string key) => model.Snapshot.GetProperty("resources").EnumerateArray().Any(r =>
            r.GetProperty("key").GetString() == key && r.GetProperty("value").GetDecimal() > 0 && r.GetProperty("enabled").GetBoolean());
        if (entry.Step.Key is "LANCE_CHARGE" or "GEIRSKOGUL" && (next == null || !Active("POWER_SURGE")))
        { entry.Reason = "Awaiting original Power Surge and reachable original damage"; return null; }
        if (entry.Step.Key == "GEIRSKOGUL" && planTime <= entry.Step.Until && !Active("LANCE_CHARGE"))
        { entry.Reason = "Awaiting original planned Lance Charge application"; return null; }
        if (entry.Step.Key == "LIFE_SURGE")
        {
            if (futureGcdAdmission == null || model.Resource("LIFE_SURGE") > 0) return null;
            if (next?.Key is not ("HEAVENS_THRUST" or "DRAKESBANE")) return null;
            var buff = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LIFE_SURGE");
            if (CombatJobActionPolicy.GcdRemaining(model) + .05 >= buff.GetProperty("timeout").GetDouble()) return null;
        }
        var action = model.Actions(entry.Step.Action).FirstOrDefault(a => a.Key == entry.Step.Key);
        if (action == null || !CombatPlannedNativeInput.IsOriginalInstantAbility(action))
        {
            entry.Reason = "Original action unavailable: " + entry.Step.Key + "; " +
                (action?.Availability.GetProperty("status").GetProperty("unavailableReasons").GetRawText() ?? "missing original action");
            return null;
        }
        if (metadata(action.ActionId) == null || held?.Invoke(action) == true || !admitted(action))
        { entry.Reason = "Original metadata, caller hold or live target admission rejected the fixed input"; return null; }
        return action;
    }

    public bool Reserve(Entry entry, double now)
    {
        Refresh(now);
        if (!IsCurrent || !Entries.Contains(entry) || entry.State != State.Planned || PlanTime(now) is not { } planTime ||
            !InOpportunity(entry, planTime)) return false;
        entry.State = State.Pending; entry.SubmittedAt = now; entry.Reason = "Reserved; native input has not been confirmed";
        return true;
    }

    public void Submitted(Entry entry, string? sourceSequence, bool accepted, Func<bool> confirmed, Func<bool> failed, Func<string?>? readSourceSequence = null)
    {
        if (!Entries.Contains(entry) || entry.State != State.Pending) return;
        entry.SourceSequence = sourceSequence;
        entry.Confirmed = confirmed; entry.Failed = failed; entry.ReadSourceSequence = readSourceSequence;
        if (!accepted)
        { entry.State = State.Missed; entry.Reason = "Original submission rejected; no successful command claimed"; }
        else entry.Reason = "Input submitted; awaiting matching native command confirmation";
    }
}
