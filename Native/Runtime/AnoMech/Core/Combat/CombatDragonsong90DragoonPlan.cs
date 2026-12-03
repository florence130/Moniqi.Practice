#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed class CombatDragonsong90DragoonPlan
{
    public const string Profile = "cn-2026.10.06-dsr-opening-drg90-recovery-v2";
    public sealed record Step(string Id, string Key, uint Action, double ReferenceAt, double From, double Until);
    public enum State { Planned, Pending, CommandConfirmed, Missed, Invalidated }
    public sealed class Entry(Step step)
    {
        public Step Step { get; } = step;
        public State State { get; internal set; }
        public string? SourceSequence { get; internal set; }
        public double? SubmittedAt { get; internal set; }
        public double? ConfirmedAt { get; internal set; }
        public string Reason { get; internal set; } = "Awaiting fixed original opportunity";
        public string? LastSlot { get; internal set; }
        internal Func<bool>? Confirmed, Failed;
        internal Func<string?>? ReadSourceSequence;
    }

    private static readonly Step[] steps =
    [
        new("lance_charge-1", "LANCE_CHARGE", 85, 5.213, 3.056, 6.713),
        new("geirskogul-1", "GEIRSKOGUL", 3555, 8.289, 6.132, 9.789),
        new("high_jump-1", "HIGH_JUMP", 16478, 10.162, 8.005, 11.662),
        new("life_surge-1", "LIFE_SURGE", 83, 11.011, 8.700, 14.261),
        new("dragonfire_dive-1", "DRAGONFIRE_DIVE", 96, 12.657, 10.500, 14.157),
        new("nastrond-1", "NASTROND", 7400, 13.502, 15.450, 15.900),
        new("stardiver-1", "STARDIVER", 16480, 15.197, 13.040, 16.697),
        new("mirage_dive-1", "MIRAGE_DIVE", 7399, 17.648, 15.491, 19.148),
        new("life_surge-2", "LIFE_SURGE", 83, 18.272, 16.115, 21.522),
        new("wyrmwind_thrust-1", "WYRMWIND_THRUST", 25773, 27.718, 25.561, 29.218),
        new("high_jump-2", "HIGH_JUMP", 16478, 40.504, 38.347, 42.004),
        new("mirage_dive-2", "MIRAGE_DIVE", 7399, 42.864, 40.707, 44.364),
        new("wyrmwind_thrust-2", "WYRMWIND_THRUST", 25773, 56.136, 53.979, 57.636),
        new("lance_charge-2", "LANCE_CHARGE", 85, 67.100, 64.943, 68.600),
        new("geirskogul-2", "GEIRSKOGUL", 3555, 69.461, 67.304, 70.961),
        new("high_jump-3", "HIGH_JUMP", 16478, 71.958, 69.801, 73.458),
        new("life_surge-3", "LIFE_SURGE", 83, 72.848, 69.900, 76.098),
        new("stardiver-2", "STARDIVER", 16480, 74.541, 72.384, 76.041),
        new("nastrond-2", "NASTROND", 7400, 76.991, 74.834, 78.491),
        new("mirage_dive-3", "MIRAGE_DIVE", 7399, 77.611, 75.454, 79.111),
        new("wyrmwind_thrust-3", "WYRMWIND_THRUST", 25773, 81.978, 79.821, 83.478),
        new("high_jump-4", "HIGH_JUMP", 16478, 103.091, 100.934, 104.591),
        new("mirage_dive-4", "MIRAGE_DIVE", 7399, 105.542, 103.385, 107.042),
        new("wyrmwind_thrust-4", "WYRMWIND_THRUST", 25773, 108.037, 105.880, 109.537),
        new("lance_charge-3", "LANCE_CHARGE", 85, 127.282, 125.125, 128.782),
        new("geirskogul-3", "GEIRSKOGUL", 3555, 129.776, 127.619, 131.276),
        new("life_surge-4", "LIFE_SURGE", 83, 130.399, 128.242, 133.649),
        new("nastrond-3", "NASTROND", 7400, 132.311, 130.154, 133.811),
        new("high_jump-5", "HIGH_JUMP", 16478, 134.807, 132.650, 136.307),
        new("dragonfire_dive-2", "DRAGONFIRE_DIVE", 96, 137.659, 135.502, 139.159),
        new("mirage_dive-5", "MIRAGE_DIVE", 7399, 139.841, 137.684, 141.341),
        new("life_surge-5", "LIFE_SURGE", 83, 142.468, 140.311, 145.718),
        new("stardiver-3", "STARDIVER", 16480, 147.543, 145.386, 149.043),
        new("wyrmwind_thrust-5", "WYRMWIND_THRUST", 25773, 149.814, 147.657, 151.314),
    ];
    private readonly CombatJobModelBridge model;
    private readonly Func<bool> current;
    private double observedAt = double.NegativeInfinity;
    private bool retired;
    private CombatJobConfirmedAction? openingReceipt;
    private double? pendingMeleeInputAt;
    public double? FirstMeleeInputAt { get; private set; }
    public string? FirstMeleeSourceSequence { get; private set; }
    public double? PlanTime(double pullTime) => FirstMeleeInputAt is { } first ? pullTime - first : null;
    public IReadOnlyList<Entry> Entries { get; }
    public static IReadOnlyList<Step> Steps => steps;
    public static bool Owns(string key) => steps.Any(s => s.Key == key);
    internal double OpportunityEnd(Entry entry)
        => entry.Step.Key == "LIFE_SURGE" ? steps[^1].Until : steps.Where(s => s.Key == entry.Step.Key && s.From > entry.Step.From)
            .Select(s => s.From).DefaultIfEmpty(steps[^1].Until).Min();
    private bool InOpportunity(Entry entry, double time)
        => time >= (entry.Step.Key switch
        {
            "LIFE_SURGE" => steps.First(s => s.Key == "LIFE_SURGE").From,
            "STARDIVER" => steps.Last(s => s.Key == "GEIRSKOGUL" && s.ReferenceAt <= entry.Step.ReferenceAt).From,
            _ => entry.Step.From,
        }) && time < OpportunityEnd(entry);
    public bool ReferenceEnded(double now) => PlanTime(now) is { } time && double.IsFinite(time) && time > steps[^1].Until;
    public bool IsCurrent => !retired && current() && !model.Faulted && model.SourceDeathStateReason == null;

    public CombatDragonsong90DragoonPlan(CombatJobModelBridge model, Func<bool> current)
    {
        if (model.Snapshot.GetProperty("job").GetString() != "DRG" || model.Snapshot.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("The opening DRG plan requires its original selected level90 source.");
        this.model = model;
        this.current = current;
        Entries = steps.Select(s => new Entry(s)).ToArray();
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
            else if (entry.State == State.Planned && planTime >= OpportunityEnd(entry))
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
        foreach (var entry in Entries.Where(e => e.State == State.Planned && InOpportunity(e, planTime))
            .OrderBy(e => e.Step.Key switch { "LANCE_CHARGE" => 0, "GEIRSKOGUL" => 1, "HIGH_JUMP" when e.Step.Id == "high_jump-1" => 2, "STARDIVER" => 3, "LIFE_SURGE" => 4, _ => 5 }))
        {
            var action = Eligible(entry, now, target, metadata, admitted, held, futureGcdAdmission, movementRequired, openingRaidBuffReady);
            if (action == null) continue;
            chosen = entry;
            return action;
        }
        return null;
    }

    internal static bool FitsPlannedWeave(string key, double remaining)
        => key == "STARDIVER" ? double.IsFinite(remaining) && remaining >= 1.2
            : CombatDragonsongP1Offense.OriginalAbilityFits("DRG", key, remaining);

    internal CombatJobModelAction? Eligible(Entry entry, double now, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held, Func<CombatJobModelAction, bool>? futureGcdAdmission,
        bool movementRequired, bool openingRaidBuffReady)
    {
        Refresh(now);
        if (!IsCurrent || !Entries.Contains(entry) || entry.State is not (State.Planned or State.Pending) ||
            !double.IsFinite(now) || PlanTime(now) is not { } planTime || !InOpportunity(entry, planTime)) return null;
        var gcd = CombatDragonsongP1Offense.GcdRemaining(model);
        entry.LastSlot = $"chaos={model.Resource("DRG_CHAOS_COMBO_TRACKER")}; heavens={model.Resource("DRG_HEAVENS_COMBO_TRACKER")}; gcd={gcd:F3}; source={model.Snapshot.GetProperty("time").GetDouble():F3}";
        if (!CombatDragonsong90ActionPolicy.SourceCanAct(model) ||
            !FitsPlannedWeave(entry.Step.Key, gcd))
        { entry.Reason = "Original source lock or ready GCD leaves no complete weave"; return null; }
        if (movementRequired && entry.Step.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER")
        { entry.Reason = "Original jump held during required movement"; return null; }
        if (entry.Step.Id == "geirskogul-1" && planTime <= entry.Step.Until && !openingRaidBuffReady)
        { entry.Reason = "Awaiting actual opening Litany recipient coverage"; return null; }
        var next = futureGcdAdmission == null ? null : CombatDragonsongP1Offense.DragoonGcd(model, target, metadata,
            a => held?.Invoke(a) == true || !futureGcdAdmission(a), requireReady: false);
        entry.LastSlot = $"next={next?.Key ?? "unreachable-or-unknown"}; chaos={model.Resource("DRG_CHAOS_COMBO_TRACKER")}; heavens={model.Resource("DRG_HEAVENS_COMBO_TRACKER")}; gcd={CombatDragonsongP1Offense.GcdRemaining(model):F3}; source={model.Snapshot.GetProperty("time").GetDouble():F3}";
        bool Active(string key) => model.Snapshot.GetProperty("resources").EnumerateArray().Any(r =>
            r.GetProperty("key").GetString() == key && r.GetProperty("value").GetDecimal() > 0 && r.GetProperty("enabled").GetBoolean());
        var sustainedRanged = entry.Step.Key == "LANCE_CHARGE" && entry.Step.Id != "lance_charge-1" &&
            planTime >= entry.Step.ReferenceAt && futureGcdAdmission != null &&
            model.Actions(90).Any(a => a.Key == "PIERCING_TALON" && a.ComboReady && a.DamagePotency > 0 &&
                metadata(a.ActionId) != null && held?.Invoke(a) != true && futureGcdAdmission(a));
        if (entry.Step.Key is "LANCE_CHARGE" or "GEIRSKOGUL" && ((next == null && !sustainedRanged) || !Active("POWER_SURGE")))
        { entry.Reason = "Awaiting original Power Surge and reachable original damage"; return null; }
        if (entry.Step.Key == "GEIRSKOGUL" && planTime <= entry.Step.Until && !Active("LANCE_CHARGE"))
        { entry.Reason = "Awaiting original planned Lance Charge application"; return null; }
        if (entry.Step.Key == "LIFE_SURGE")
        {
            if (futureGcdAdmission == null || model.Resource("LIFE_SURGE") > 0) return null;
            if (next?.Key is not ("HEAVENS_THRUST" or "DRAKESBANE")) return null;
            var buff = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LIFE_SURGE");
            if (CombatDragonsongP1Offense.GcdRemaining(model) + .05 >= buff.GetProperty("timeout").GetDouble()) return null;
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
