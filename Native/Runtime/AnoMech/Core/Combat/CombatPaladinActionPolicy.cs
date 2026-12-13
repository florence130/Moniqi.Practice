#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatPaladinActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-pld-rotation100-v1";

    internal static CombatJobModelAction? SelectWeaponskill(CombatJobModelBridge model, uint planned,
        CombatJobModelAction? recorded, Func<uint, bool> inRange)
    {
        if (model.JobRotationProfile != Level100 || planned is not (9 or 15 or 3539 or 7384 or 16460 or 36918 or 36919 or
            16459 or 25748 or 25749 or 25750 or 3538)) return null;

        CombatJobModelAction? Ready(uint id) => inRange(id) ? model.Actions(id).FirstOrDefault(s =>
            s.Ready && s.ActionId == id && (!s.HasCombo || s.ComboReady)) : null;
        if (model.Resource("PLD_CONFITEOR_COMBO_TRACKER") is >= 1 and <= 3 and var step)
            return Ready(25747u + (uint)step);
        if (model.Resource("CONFITEOR_READY") > 0 && Ready(16459) is { } confiteor) return confiteor;
        if (recorded is { Ready: true } && planned is 3538 or 16460 or 36918 or 36919 && inRange(planned)) return recorded;
        // Royal Authority renews Atonement and Divine Might. Spend them before the renewal.
        if (model.Resource("PLD_COMBO_TRACKER") == 2 || recorded == null || !inRange(planned))
        {
            if (model.Resource("SEPULCHRE_READY") > 0 && Ready(36919) is { } sepulchre) return sepulchre;
            if (model.Resource("SUPPLICATION_READY") > 0 && Ready(36918) is { } supplication) return supplication;
            if (model.Resource("ATONEMENT_READY") > 0 && Ready(16460) is { } atonement) return atonement;
            if (model.Resource("DIVINE_MIGHT") > 0 && Ready(7384) is { } spirit) return spirit;
        }
        if (planned == 7384 && recorded is { Ready: true } && inRange(planned)) return recorded;
        if (Ready(3538) is { } goring) return goring;
        return Ready(model.Resource("PLD_COMBO_TRACKER") switch { 1 => 15u, 2 => 3539u, _ => 9u });
    }
}
