using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatReaperActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-rpr-rotation100-v1";

    internal static CombatJobModelAction? PrepareSoulsow90(CombatJobModelBridge model, float available)
    {
        if (model.BaseNumericProfile.Level != 90 || model.Resource("SOULSOW") > 0 ||
            model.Resource("SOUL_REAVER") > 0 || model.Resource("ENSHROUDED") > 0 ||
            CombatJobActionPolicy.GcdRemaining(model) > .05) return null;
        return model.Actions(24387).FirstOrDefault(a => a.Key == "SOULSOW" && a.Ready &&
            System.Math.Max(a.CastSeconds, a.RecastSeconds) + .1f <= available);
    }

    internal static bool CanSpendLastSoul(CombatJobModelBridge model, double? releaseIn)
    {
        if (model.JobRotationProfile != Level100 || releaseIn is not (> .54 and <= 3) || model.Resource("SOUL") < 50 ||
            model.Resource("ENSHROUDED") > 0 || model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0) return false;
        if (model.SecondsToNextCharge("cd_GLUTTONY") == 0) return releaseIn >= 1.06;
        return model.Resource("ENHANCED_GIBBET") > 0 || model.Resource("ENHANCED_GALLOWS") > 0 || releaseIn >= .89;
    }

    // These buttons can discard an unfinished cycle or erase its earned follow-up.
    internal static bool HoldsGenerator(uint action, bool enshrouded, bool perfectioReady) =>
        action is 24394 or 24385 && enshrouded || action == 24394 && perfectioReady;

    internal static uint EarnedStrike(CombatJobModelBridge model)
    {
        bool gallows = model.Resource("ENHANCED_GALLOWS") > 0;
        if (model.Resource("EXECUTIONER") > 0) return gallows ? 36971u : 36970u;
        return model.Resource("SOUL_REAVER") > 0 ? (gallows ? 24383u : 24382u) : 0;
    }

    // Read the mark on the enemy actually selected after a swap. A mark can wait
    // until after an earned Executioner/Reaver GCD while it still covers the hit.
    internal static CombatJobModelAction? MarkWeaponskill(CombatJobModelBridge model, uint planned,
        CombatActorToken target, double? targetableFor)
    {
        if (model.JobRotationProfile != Level100 || planned is not (24373 or 24374 or 24375 or 24378 or 24380 or 24395 or 24396))
            return null;
        double remaining = model.HostileEffectRemaining("DEATHS_DESIGN", target);
        var earned = EarnedStrike(model);
        if (planned == 24378 && model.Resource("ENSHROUDED") > 0 && model.Resource("LEMURE_SHROUD") > 0 &&
            (remaining >= 12 || targetableFor is > 0 && remaining >= targetableFor + .5))
        {
            uint shroudAttack = ShroudWeaponskill(model);
            return model.Actions(shroudAttack).FirstOrDefault(action => action.ActionId == shroudAttack && action.Ready);
        }
        if (planned == 24378 && earned == 0 && model.Resource("ENSHROUDED") == 0 &&
            (remaining >= 27 || targetableFor is > 0 && remaining >= targetableFor + .5))
        {
            uint combo = CombatJobActionPolicy.CurrentComboButton(model, 24373);
            return model.Actions(combo).FirstOrDefault(action => action.ActionId == combo && action.Ready && (!action.HasCombo || action.ComboReady));
        }
        if (planned == 24378)
            return earned != 0 && remaining > 6
                ? model.Actions(earned).FirstOrDefault(action => action.ActionId == earned && action.Ready) : null;
        if (earned != 0 || targetableFor is >= 0 and < 9 || remaining >= (model.Resource("ENSHROUDED") > 0 ? 2.5 : 6)) return null;
        return model.Actions(24378).FirstOrDefault(action => action.ActionId == 24378 && action.Ready);
    }

    internal static CombatJobModelAction? EarnedWeaponskill(CombatJobModelBridge model, uint planned)
    {
        if (model.Resource("ENSHROUDED") > 0 || planned is not (24373 or 24374 or 24375 or 24380 or
            24382 or 24383 or 24395 or 24396 or 24398 or 36970 or 36971)) return null;
        uint earned = EarnedStrike(model);
        return earned == 0 ? null : model.Actions(earned).FirstOrDefault(action => action.ActionId == earned && action.Ready);
    }

    private static uint ShroudWeaponskill(CombatJobModelBridge model) => model.Resource("LEMURE_SHROUD") == 1
        ? 24398u : model.Resource("ENHANCED_CROSS_REAPING") > 0 ? 24396u : 24395u;

    internal static uint ActiveShroudAction(CombatJobModelBridge model)
    {
        if (model.Resource("ENSHROUDED") <= 0 || model.Resource("LEMURE_SHROUD") <= 0) return 0;
        if (model.Resource("OBLATIO") > 0 && model.Actions(36969).Any(s => s.Ready)) return 36969;
        if (model.Resource("VOID_SHROUD") >= 2 && model.Actions(24399).Any(s => s.Ready)) return 24399;
        return ShroudWeaponskill(model);
    }

    internal static CombatJobModelAction? ResolveAttack(CombatJobModelBridge model, uint planned, CombatJobModelAction? available)
    {
        bool burstGcd = planned is 24395 or 24396 or 24398 or 24385 or 36973;
        bool soulSpender = planned is 24389 or 24390 or 24391;
        bool burstWeave = soulSpender || planned is 24399 or 36969 or 24393;
        var lemure = model.Resource("ENSHROUDED") > 0 ? model.Resource("LEMURE_SHROUD") : 0;
        if (lemure > 0 && planned is 24380 or 36970 or 36971 or 24382 or 24383 or 24373 or 24374 or 24375)
            burstGcd = true;
        if (!burstGcd && !burstWeave || planned == 24385 || planned == 24398 && lemure == 1) return null;
        IEnumerable<uint> Choices()
        {
            if (lemure > 0 && burstGcd)
            {
                yield return ShroudWeaponskill(model);
                yield break;
            }
            // Both buttons cost 50 Soul. The ready Gluttony grants two follow-ups;
            // finish any previously earned follow-up before replacing the basic spender.
            if (available != null && soulSpender && lemure == 0 && model.Resource("SOUL") >= 50 &&
                model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0)
                yield return 24393;
            if (available != null) { yield return planned; yield break; }
            if (burstWeave)
            {
                if (lemure > 0) { yield return 36969; yield return 24399; }
                else if (model.Resource("SOUL") >= 50 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0)
                { yield return 24393; yield return 24390; yield return 24391; yield return 24389; }
                yield break;
            }
            yield return 36973;
            yield return 24385;
            yield return 36970;
            yield return 36971;
            yield return 24382;
            yield return 24383;
            if (model.Resource("SOUL") <= 50) yield return 24380;
            yield return 24375;
            yield return 24374;
            yield return 24373;
        }
        foreach (uint id in Choices())
            if (model.Actions(id).FirstOrDefault(skill => skill.Ready && (!skill.HasCombo || skill.ComboReady)) is { } skill) return skill;
        return null;
    }
}
