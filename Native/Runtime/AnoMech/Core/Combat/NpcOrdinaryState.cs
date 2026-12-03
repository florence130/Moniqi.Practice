using System;

namespace AnoMech.Core.Combat;
public enum NpcMonkForm { None, Opo, Raptor, Coeurl }

public sealed record NpcOrdinaryPlan(bool Supported, string Reason, long Revision,
    uint JobId, uint ActionId, CombatNumericProfile Profile, decimal DamageMultiplier,
    int ManaCost, int ManaOnApplication, int CastMilliseconds, int RecastMilliseconds,
    int NextIceStacks, NpcOrdinaryAction? ActionOverride = null, NpcMonkForm NextMonkForm = NpcMonkForm.None,
    bool NextOpoFury = false, double FormExpiresAt = 0, NpcBardPlan? BardPlan = null, double PreparedAt = 0,
    NpcComboPreview? ComboPlan = null, CombatPeriodicDefinition? PeriodicAction = null, NpcHealingAction? HealingAction = null)
{
    public uint ActiveComboActionId => ComboPlan?.ActiveComboActionId ?? 0;
}

/// <summary>Minimal successful-action state, not a job rotation. Own one instance per actor/run.</summary>
public sealed class NpcOrdinaryState
{
    public const string SourceRevision = "CN2026.10.06/Trait509+TraitTransient509; xivintheshell52d8a66e74cec15ed60137d8bfb41909cc516add/BLM.ts; baseline-only candidate, native unvalidated";
    public long Revision { get; private set; }
    public int IceStacks { get; private set; }
    public bool MonkActionUsed { get; private set; }
    public NpcMonkForm MonkForm { get; private set; }
    public bool OpoFury { get; private set; }
    public double FormExpiresAt { get; private set; }
    uint jobId;
    private readonly NpcBardRotation bard = new();
    private readonly NpcComboRotation combo = new();

    public NpcOrdinaryPlan Prepare(NpcCombatPreset preset, int maxMana = 10000, double elapsedSeconds = 0, bool? targetFlank = null,
        CombatPeriodicDefinition? periodicAction = null, NpcHealingAction? healingAction = null)
    {
        var action = preset.Action;
        var reason = jobId != 0 && jobId != preset.JobId ? "State belongs to another job" : "";
        var nextForm = MonkForm;
        var nextFury = OpoFury;
        var expires = FormExpiresAt;
        NpcBardPlan? bardPlan = null;
        NpcComboPreview? comboPlan = null;
        if (periodicAction != null)
        {
            if (!CombatPeriodicDefinitions.IsReviewed(periodicAction) || periodicAction.JobId != preset.JobId || preset.Profile.Level != 90)
                reason = "The selected periodic action does not match the reviewed NPC job/level.";
            else
                action = new(periodicAction.ActionId, periodicAction.InitialPotency, DirectFormula.CasterDamage,
                    periodicAction.BaseCastMilliseconds, periodicAction.BaseRecastMilliseconds, periodicAction.CooldownGroup,
                    periodicAction.PrimaryCostType, periodicAction.PrimaryCostValue, "Source-reviewed periodic application with independent tick snapshot");
        }
        if (healingAction != null)
        {
            if (periodicAction != null || !NpcHealingPolicy.IsReviewed(healingAction) || healingAction.JobId != preset.JobId ||
                preset.Profile.Level != 90 || !double.IsFinite(elapsedSeconds) || elapsedSeconds < 0)
                reason = "The selected direct healing action requires a reviewed matching level90 job and cannot also be periodic.";
            else
                action = new(healingAction.ActionId, healingAction.Potency, DirectFormula.HistoricalDirectHealing,
                    healingAction.BaseCastMilliseconds, healingAction.BaseRecastMilliseconds, healingAction.CooldownGroup,
                    healingAction.PrimaryCostType, healingAction.PrimaryCostValue, "Source-reviewed direct healing; actual formula and modifiers require shared service admission");
        }
        if (preset.JobId is 19 or 21 or 22)
        {
            comboPlan = combo.Preview(preset.JobId, preset.Profile.Level, elapsedSeconds, targetFlank);
            action = comboPlan.Action;
            if (!comboPlan.Supported) reason = comboPlan.Reason;
        }
        if (preset.JobId == 23)
        {
            bardPlan = bard.Prepare(preset, elapsedSeconds);
            action = bardPlan.Action;
            if (!bardPlan.Supported) reason = bardPlan.Reason;
        }
        if (preset.JobId == 20)
        {
            if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0) reason = "MNK requires finite run elapsed time";
            var form = elapsedSeconds >= FormExpiresAt ? NpcMonkForm.None : MonkForm;
            var id = form switch { NpcMonkForm.Raptor => 54u, NpcMonkForm.Coeurl => 56u, _ => 74u };
            if (id == 56 && !targetFlank.HasValue) reason = "Snap Punch requires actual target flank determination";
            var potency = id switch { 54 => 300, 56 => targetFlank == true ? 330 : 270, _ => 280 };
            action = new(id,potency,DirectFormula.PhysicalDamage,0,2500,58,0,0,
                "MNK90 Dragon Kick / True Strike without Raptor Fury / Snap Punch without Coeurl Fury; no forced critical action");
            nextForm = id switch { 74 => NpcMonkForm.Raptor, 54 => NpcMonkForm.Coeurl, _ => NpcMonkForm.Opo };
            nextFury |= id == 74 && form == NpcMonkForm.Opo;
            expires = elapsedSeconds + 30;
        }
        if (maxMana != 10000) reason = "Only explicit level90 10000 maximum MP is supported";
        var cost = action.PrimaryCostType == 3 ? action.PrimaryCostValue * maxMana / 100 : 0;
        var multiplier = 1m;
        var gain = 0;
        var nextIce = IceStacks;
        if (preset.JobId == 25)
        {
            if (action.ActionId != 142) reason = "Only neutral/UmbralIce Blizzard is modelled";
            cost = IceStacks > 0 ? 0 : cost;
            multiplier = IceStacks > 0 ? 1.22m : 1m;
            gain = IceStacks switch { 1 => 2500, 2 => 5000, 3 => 10000, _ => 0 };
            nextIce = Math.Min(3, IceStacks + 1);
        }
        var speed = healingAction != null || action.Formula == DirectFormula.CasterDamage ? preset.SpellSpeed : preset.SkillSpeed;
        var cast = Level90DerivedStats.UnhastedTimeMilliseconds(action.BaseCastMilliseconds, speed);
        var recast = action.CooldownGroup == 58
            ? Level90DerivedStats.UnhastedTimeMilliseconds(action.BaseRecastMilliseconds, speed)
            : action.BaseRecastMilliseconds;
        if (preset.JobId == 20)
        {
            // Apply trait haste before the final 10ms floor, not to an already rounded GCD.
            var factor = 1000m - Math.Floor(130m * (speed - 400) / 1900m);
            recast = (int)Math.Floor(Math.Floor(action.BaseRecastMilliseconds * factor / 1000m) * .8m / 10m) * 10;
        }
        return new(reason.Length == 0, reason, Revision, preset.JobId, action.ActionId, preset.Profile,
            multiplier, cost, gain, cast, recast, nextIce, healingAction != null || periodicAction != null || preset.JobId is 19 or 20 or 21 or 22 or 23 ? action : null,
            nextForm,nextFury,expires,bardPlan,elapsedSeconds,comboPlan,periodicAction,healingAction);
    }

    // Call only after successful action confirmation. MP-on-application remains a separate delayed effect.
    public bool Commit(NpcOrdinaryPlan plan, double? actualAppliedAt = null)
    {
        if (!plan.Supported || plan.Revision != Revision || (jobId != 0 && jobId != plan.JobId)) return false;
        if (plan.BardPlan != null && !bard.Commit(plan.BardPlan)) return false;
        if (plan.ComboPlan != null && !combo.Commit(plan.ComboPlan, actualAppliedAt ?? plan.PreparedAt)) return false;
        jobId = plan.JobId;
        IceStacks = plan.NextIceStacks;
        MonkActionUsed |= plan.JobId == 20;
        MonkForm = plan.NextMonkForm;
        OpoFury = plan.NextOpoFury;
        FormExpiresAt = plan.FormExpiresAt;
        Revision++;
        return true;
    }

    public bool MarkStarted(NpcOrdinaryPlan plan) => plan.Supported && plan.Revision == Revision &&
        (jobId == 0 || jobId == plan.JobId) && (plan.BardPlan == null || bard.MarkStarted(plan.BardPlan));
    public void CancelStarted(NpcOrdinaryPlan plan) { if (plan.BardPlan != null) bard.Cancel(plan.BardPlan); }
    public void Reset() { jobId = 0; IceStacks = 0; MonkActionUsed = false; MonkForm = NpcMonkForm.None; OpoFury = false; FormExpiresAt = 0; bard.Reset(); combo.Reset(); Revision++; }

    public static int ManaPerCombatTick(NpcCombatPreset preset) => preset.JobId is 24 or 28
        ? Level90DerivedStats.HealerManaPerTick(preset.Piety) : 200;

    // This narrow fallback is for the prepared NPC action only, never a global player catalog override.
    public static bool TryGetFallbackSpec(NpcOrdinaryPlan plan, out CombatActionSpec? spec, out string reason)
    {
        spec = null;
        if (!plan.Supported) { reason = plan.Reason; return false; }
        if (plan.ComboPlan != null)
        {
            var found = NpcComboRotation.TryGetSpec(plan.ComboPlan, out spec);
            reason = found ? "" : "The prepared combo has no reviewed direct component.";
            return found;
        }
        if (plan.BardPlan != null)
        {
            var found = NpcBardRotation.TryGetSpec(plan.BardPlan, out spec);
            reason = found ? "" : "The prepared BRD action has no reviewed direct component.";
            return found;
        }
        var potency = (plan.JobId, plan.ActionId) switch { (25,142) => 180, (23,110) => 130,
            (20,74) or (20,54) or (20,56) => plan.ActionOverride?.Potency ?? 0, _ => 0 };
        if (potency == 0) { reason = "No explicit fallback; use catalog or report missing effect"; return false; }
        var description = plan.JobId == 20 ? "CN level90 branch; no Raptor/Coeurl Fury; selected positional: " + potency
            : plan.ActionId == 142 ? "对目标发动冰属性魔法攻击　威力：180" : "对目标发动物理攻击　威力：130";
        var name = plan.ActionId switch { 142 => "冰结",110 => "失血箭",74 => "双龙脚",54 => "正拳",56 => "崩拳",_ => "" };
        spec = new(plan.ActionId, name,
            new[] { new CombatEffectSpec(CombatEffectKind.Damage, potency.ToString(System.Globalization.CultureInfo.InvariantCulture),
                CombatDataConfidence.ClientDescription, new("2026.10.06.0000.0000", "ActionTransient", plan.ActionId, "Description/direct damage clause", description)) },
            plan.ActionId == 142 ? 25 : -1, 1, 0, false, false, true, 0, false,
            new[] { "NPC-only prepared state required; proc/rotation/charges not fully modelled" });
        reason = "";
        return true;
    }

    public static int SharedManaTicks(double previousSeconds, double currentSeconds, double firstTickSeconds)
    {
        if (!double.IsFinite(previousSeconds) || !double.IsFinite(currentSeconds) || !double.IsFinite(firstTickSeconds)
            || currentSeconds < previousSeconds || firstTickSeconds < 0) throw new ArgumentOutOfRangeException(nameof(currentSeconds));
        int Count(double time) => time < firstTickSeconds ? 0 : checked((int)Math.Floor((time - firstTickSeconds) / 3d) + 1);
        return Count(currentSeconds) - Count(previousSeconds);
    }
}
