using System;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatDarkKnightActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-drk-rotation100-v1";

    // The filler combo resets the Delirium combo tracker. Use the upgraded Bloodspiller
    // button in the next ordinary melee slot while a stack can still be spent.
    internal static CombatJobModelAction? DeliriumWeaponskill(CombatJobModelBridge model, uint planned)
    {
        if (model.JobRotationProfile != Level100 || planned is not (3617 or 3623 or 3632 or 7392 or 36928 or 36929 or 36930) ||
            model.Resource("DELIRIUM") <= 0) return null;
        uint button = model.Resource("DRK_DELIRIUM_COMBO_TRACKER") switch { 1 => 36929u, 2 => 36930u, _ => 36928u };
        return model.Actions(button).FirstOrDefault(action => action.ActionId == button && action.Ready);
    }

    internal const int DeliriumDurationMs = 15000;

    // The first strike can start as soon as melee returns. Only two more GCD intervals
    // must fit before the third stack expires. Starting later also delays the next use.
    internal static bool CanStartDelirium(CombatJobModelBridge model, bool inMelee, double nextMeleeIn)
    {
        if (model.JobRotationProfile != Level100) return false;
        if (inMelee) return true;
        return double.IsFinite(nextMeleeIn) && nextMeleeIn >= 0 &&
            model.Actions(3617).Any(a => a.ActionId == 3617 && a.RecastSeconds > 0 &&
                nextMeleeIn + 2 * a.RecastSeconds + .1 < DeliriumDurationMs / 1000d);
    }
}
