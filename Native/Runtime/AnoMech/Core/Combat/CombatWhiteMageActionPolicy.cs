using System;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatWhiteMageActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-whm-rotation100-v1";

    // Below the cost of Glare III there may be no next cast to open a weave.
    // An available charge still has to be pressed and applied by the source model.
    internal static bool NeedsThinAir90(decimal mana, decimal active, double gcd, bool finalPlan = false) =>
        active == 0 && (mana < 400 && gcd <= 0 || mana < (finalPlan ? 7500 : 2500) && gcd >= .75);

    internal static CombatJobModelAction? ThinAir90(CombatJobModelBridge model, bool finalPlan)
    {
        if (model.BaseNumericProfile.Level != 90 || !model.Snapshot.GetProperty("job").ValueEquals("WHM") ||
            !model.SourceCanAct || model.AwaitingInputResponse ||
            !NeedsThinAir90(model.Resource("MANA"), model.Resource("THIN_AIR"), CombatJobActionPolicy.GcdRemaining(model), finalPlan))
            return null;
        return model.Actions(7430).FirstOrDefault(a => a.Key == "THIN_AIR" && a.Ready);
    }

    internal static uint RescueButton(CombatJobModelBridge model, uint health, uint maximum, uint shield, uint incoming)
    {
        if (model.JobRotationProfile != Level100 || health == 0 || health >= maximum || (ulong)health + shield > incoming) return 0;
        foreach (uint button in RescuePriority)
            if (model.Actions(button).Any(a => a.ActionId == button && a.Ready)) return button;
        return 0;
    }

    private static readonly uint[] RescuePriority = [140, 3570, 16531, 135];

    internal static bool CanBloomForMisery(CombatJobModelBridge model) =>
        model.JobRotationProfile == Level100 && model.Resource("BLOOD_LILY") == 2 && model.Resource("LILLIES") > 0 &&
        model.Actions(16534).Any(action => action.ActionId == 16534 && action.Ready);

    // Only for discretionary casts. Urgent and scheduled heals choose their own action first.
    internal static CombatJobModelAction? OptionalLily90(CombatJobModelBridge model, bool moving,
        float? targetableFor, float? returnsIn, float? secondTargetIn = null)
    {
        if (!model.SourceCanAct || model.AwaitingInputResponse ||
            !model.Snapshot.GetProperty("job").ValueEquals("WHM") || model.Snapshot.GetProperty("level").GetInt32() != 90)
            return null;
        var lilies = (int)model.Resource("LILLIES");
        var needed = 3 - (int)model.Resource("BLOOD_LILY");
        var finishBeforeCleave = needed == 1 && secondTargetIn is > 0 and <= 7.5f && targetableFor > secondTargetIn;
        if (needed <= 0 || lilies <= 0 || targetableFor != null && !moving && lilies < 3 && !finishBeforeCleave ||
            model.Actions(16534).FirstOrDefault(a => a.Key == "AFFLATUS_RAPTURE" && a.Ready) is not { } heal)
            return null;
        if (targetableFor is not { } left)
            return returnsIn is { } gap && float.IsFinite(gap) && gap > heal.RecastSeconds ? heal : null;

        // The source grants one lily per 20s. The last Rapture must leave a
        // whole GCD for Misery and its 0.58s application before the deadline.
        var lastHeal = (needed - 1) * (double)heal.RecastSeconds;
        if (needed > lilies)
        {
            var next = CombatJobActionPolicy.ResourceRemaining(model, "LILY_TIMER");
            if (next <= 0) return null;
            lastHeal = Math.Max(lastHeal, next + (needed - lilies - 1) * 20);
        }
        return lastHeal + heal.RecastSeconds + .58 < left ? heal : null;
    }

    internal static uint AttackButton(CombatJobModelBridge model, uint planned)
    {
        if (model.JobRotationProfile != Level100 || planned is not (25859 or 37009)) return planned;
        if (model.Resource("BLOOD_LILY") == 3 && model.Actions(16535).Any(a => a.ActionId == 16535 && a.Ready)) return 16535;
        // Presence grants three Glare IV casts. The job model owns their duration and consumption.
        if (model.Resource("SACRED_SIGHT") <= 0) return 25859;
        return model.Actions(37009).Any(action => action.ActionId == 37009 && action.Ready) ? 37009u : planned;
    }
}
