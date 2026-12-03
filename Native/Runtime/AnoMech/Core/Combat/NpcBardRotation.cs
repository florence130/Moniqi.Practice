using System;

namespace AnoMech.Core.Combat;

public sealed record NpcBardPlan(bool Supported, string Reason, NpcOrdinaryAction Action,
    double PreparedAt, long Revision, bool IsGlobalCooldown, float RecastSeconds);

public sealed class NpcBardRotation
{
    public const string Evidence = "Sources/Combat/cn-bard-basic-actions.json";
    public static readonly NpcOrdinaryAction BurstShot = new(16495, 200, DirectFormula.PhysicalDamage,
        0, 2500, 58, 0, 0, "CN level90 Burst Shot; Trait285 upgrades Heavy Shot at76; Trait668 potency220 is level94 and excluded; no proc simulation");
    public static readonly NpcOrdinaryAction Bloodletter = new(110, 130, DirectFormula.PhysicalDamage,
        0, 15000, 10, 0, 0, "CN Bloodletter; conservative single-use 15s lane; actual level90 three-charge stock/reset rules unsupported");
    public long Revision { get; private set; }
    public int SuccessfulGlobalActions { get; private set; }
    public int SuccessfulOffGlobalActions { get; private set; }
    public double GlobalReadyAt { get; private set; }
    public double OffGlobalReadyAt { get; private set; }
    private double lastStarted;
    private NpcBardPlan? pending;

    public NpcBardPlan Prepare(NpcCombatPreset preset, double elapsedSeconds)
    {
        NpcBardPlan Unsupported(string why) => new(false, why, BurstShot, elapsedSeconds, Revision, true, 0);
        if (pending != null) return Unsupported("A BRD action is still pending completion or cancellation.");
        if (preset.JobId != 23 || preset.Profile.Level != 90) return Unsupported("Only the source-reviewed CN level90 BRD branch is supported.");
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < lastStarted) return Unsupported("Invalid or reversed run clock.");
        var gcd = elapsedSeconds >= GlobalReadyAt;
        if (!gcd && elapsedSeconds < OffGlobalReadyAt) return Unsupported("Neither BRD lane is ready.");
        var action = gcd ? BurstShot : Bloodletter;
        var recast = gcd ? Level90DerivedStats.UnhastedTimeMilliseconds(action.BaseRecastMilliseconds, preset.SkillSpeed) : action.BaseRecastMilliseconds;
        if (recast <= 0) return Unsupported("Invalid recast derived from skill speed.");
        return new(true, "No proc, songs, DoT, Refulgent Arrow, charge stock or reset simulation; Range=-1 requires native range evidence.",
            action, elapsedSeconds, Revision, gcd, recast / 1000f);
    }

    public static bool TryGetSpec(NpcBardPlan plan, out CombatActionSpec? spec)
    {
        spec = null;
        if (!plan.Supported || plan.Action != (plan.IsGlobalCooldown ? BurstShot : Bloodletter)) return false;
        spec = new(plan.Action.ActionId, plan.IsGlobalCooldown ? "爆发射击" : "失血箭",
            new[] { new CombatEffectSpec(CombatEffectKind.Damage, plan.Action.Potency.ToString(System.Globalization.CultureInfo.InvariantCulture),
                CombatDataConfidence.ClientDescription, new("2026.10.06.0000.0000", "ActionTransient", plan.Action.ActionId,
                    "Description/direct damage clause at job23 level90", "Direct damage only; " + Evidence)) },
            -1, 1, 0, false, false, true, 0, false,
            new[] { "NPC-only direct component. Burst Shot proc, songs, DoT, Refulgent Arrow and Bloodletter charges/reset unsupported." });
        return true;
    }

    public bool MarkStarted(NpcBardPlan plan)
    {
        if (pending != null || !plan.Supported || plan.Revision != Revision || !double.IsFinite(plan.PreparedAt) || plan.PreparedAt < lastStarted
            || !float.IsFinite(plan.RecastSeconds) || plan.RecastSeconds <= 0
            || plan.Action != (plan.IsGlobalCooldown ? BurstShot : Bloodletter)
            || plan.PreparedAt < (plan.IsGlobalCooldown ? GlobalReadyAt : OffGlobalReadyAt)) return false;
        if (plan.IsGlobalCooldown) GlobalReadyAt = plan.PreparedAt + plan.RecastSeconds;
        else OffGlobalReadyAt = plan.PreparedAt + plan.RecastSeconds;
        lastStarted = plan.PreparedAt;
        pending = plan;
        Revision++;
        return true;
    }

    public bool Commit(NpcBardPlan plan)
    {
        if (!ReferenceEquals(pending, plan)) return false;
        if (plan.IsGlobalCooldown) SuccessfulGlobalActions++; else SuccessfulOffGlobalActions++;
        pending = null;
        return true;
    }

    public void Cancel(NpcBardPlan plan) { if (ReferenceEquals(pending, plan)) pending = null; }
    public void Reset()
    {
        Revision++;
        pending = null;
        GlobalReadyAt = OffGlobalReadyAt = lastStarted = 0;
        SuccessfulGlobalActions = SuccessfulOffGlobalActions = 0;
    }
}
