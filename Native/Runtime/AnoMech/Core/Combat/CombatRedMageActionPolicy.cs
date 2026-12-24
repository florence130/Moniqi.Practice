using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

internal static class CombatRedMageActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-rdm-rotation100-v1";

    internal static bool IsAttackGcd(uint action) => action is 7510 or 7511 or >= 7524 and <= 7529 or
        16528 or 16530 or 25855 or 25856 or 25858 or 37004 or 37006 or >= 45960 and <= 45962;

    internal static bool HasInstantSpellGrant(CombatJobModelBridge model) =>
        model.Resource("DUALCAST") > 0 || model.Resource("SWIFTCAST") > 0 || model.Resource("ACCELERATION") > 0;

    internal static bool RequiresMeleeTarget(CombatJobModelBridge model) =>
        model.Resource("RDM_MELEE_COUNTER") > 0 &&
        !(model.JobRotationProfile == Level100 && model.Resource("MANAFICATION") > 0);

    internal static bool ChooseWhiteLongSpell(decimal white, decimal black, bool verstoneReady, bool verfireReady) =>
        white < black || white == black && !verstoneReady && verfireReady;

    internal static bool ChooseVerholy(decimal white, decimal black, bool verstoneReady, bool verfireReady) =>
        white < black || white == black && !verstoneReady && verfireReady;

    internal static bool CanPrimeAcceleration(CombatJobModelBridge model) =>
        !HasInstantSpellGrant(model) &&
        model.Resource("RDM_MELEE_COUNTER") == 0 &&
        model.Resource("RDM_AOE_COUNTER") == 0 &&
        model.Resource("RDM_FINISHER_COUNTER") == 0 &&
        model.Resource("MANA_STACKS") < 3 &&
        model.Resource("GRAND_IMPACT_READY") == 0;

    // These follow-ups belong to the actual buffs, including a fresh checkpoint opener.
    internal static uint[] OffensiveWeaves(CombatJobModelBridge model)
    {
        if (model.Resource("PREFULGENCE_READY") > 0) return [37007, 7517, 7519];
        if (model.Resource("THORNED_FLOURISH") > 0) return [37005, 7517, 7519];
        return [7517, 7519];
    }

    // Allow the remaining sword hits and three spell finishers to reach a free weave.
    internal const int ManaficationReservationMs = 14000;

    internal static bool ManaficationBreaksCombo(CombatJobModelBridge model) =>
        model.Resource("PREFULGENCE_READY") == 0 &&
        (model.Resource("RDM_MELEE_COUNTER") > 0 || model.Resource("RDM_FINISHER_COUNTER") > 0 || model.Resource("RDM_AOE_COUNTER") > 0);

    // Two short swords, Redoublement, two spell recasts and Resolution's application.
    internal static bool CanFinishSwordChain(double? targetableFor, double spellRecast) =>
        targetableFor == null || targetableFor > 1.5 + 1.5 + 2.2 + 2 * spellRecast + 1.56;

    // Offer the earned sword and spell finishers first. Never fall through from an active
    // sword step to a combo-breaking spell unless a mechanic stations the caster >5.5y away,
    // and never burn Dualcast on a short spell or Riposte.
    internal static IEnumerable<uint> AttackButtons(CombatJobModelBridge model, uint planned, double? targetableFor = null, double? observedLifetime = null, bool strandedBeyondMelee = false)
    {
        if (CombatJobActionPolicy.GcdRemaining(model) > 0) yield break;
        var white = model.Resource("WHITE_MANA");
        var black = model.Resource("BLACK_MANA");
        var verstone = model.Resource("VERSTONE_READY") > 0;
        var verfire = model.Resource("VERFIRE_READY") > 0;
        var finisher = model.Resource("RDM_FINISHER_COUNTER");
        if (finisher == 1) { yield return 16530; yield break; }
        if (finisher == 2) { yield return 25858; yield break; }
        var stacks = model.Resource("MANA_STACKS");
        if (stacks == 3)
        {
            var holy = ChooseVerholy(white, black, verstone, verfire);
            yield return holy ? 7526u : 7525u;
            yield return holy ? 7525u : 7526u;
            yield break;
        }
        var rangedManaficationSwords = model.JobRotationProfile == Level100 && model.Resource("MANAFICATION") > 0;
        uint first = rangedManaficationSwords ? 45960u : 7527u;
        var sword = model.Resource("RDM_MELEE_COUNTER");
        if (sword == 1)
        {
            yield return first + 1;
            if (!strandedBeyondMelee || rangedManaficationSwords) yield break;
        }
        if (sword == 2)
        {
            yield return first + 2;
            if (!strandedBeyondMelee || rangedManaficationSwords) yield break;
        }
        if (HasInstantSpellGrant(model))
        {
            var aero = ChooseWhiteLongSpell(white, black, verstone, verfire);
            yield return aero ? 25856u : 25855u;
            yield return aero ? 25855u : 25856u;
            yield break;
        }
        if (sword == 0 && CombatJobActionPolicy.CanFundRedMageCombo(white, black, model.Resource("MAGICKED_SWORDPLAY")))
        {
            if (model.Resource("MAGICKED_SWORDPLAY") == 0 && observedLifetime is { } seconds)
                targetableFor = Math.Min(targetableFor ?? double.PositiveInfinity, seconds);
            if (model.Resource("GRAND_IMPACT_READY") > 0 && model.Resource("MAGICKED_SWORDPLAY") == 0)
                yield return 37006;
            if (targetableFor == null || CanFinishSwordChain(targetableFor, 2.5) ||
                model.Actions(37004).FirstOrDefault(spell => spell.ActionId == 37004) is { } filler &&
                CanFinishSwordChain(targetableFor, filler.RecastSeconds)) yield return first;
        }
        if (model.Resource("GRAND_IMPACT_READY") > 0) yield return 37006;
        yield return white <= black ? 7511u : 7510u;
        yield return white <= black ? 7510u : 7511u;
        if (planned is 25855 or 25856) yield return planned;
        yield return 37004;
        if (planned == 16528 && sword == 0 && stacks == 0 && finisher == 0) yield return planned;
    }

    internal static bool ViableSharedAction(CombatJobModelBridge model, CombatJobModelAction action,
        double? targetHorizon, bool moving, CombatActorState? caster, CombatActorState? enemy,
        Func<uint, CombatJobActionMetadata?> metadata, bool accelerationReady)
    {
        var key = action.ResolvedKey ?? action.Key;
        var finisher = model.Resource("RDM_FINISHER_COUNTER");
        var stacks = model.Resource("MANA_STACKS");
        var sword = model.Resource("RDM_MELEE_COUNTER");
        var instantGrant = HasInstantSpellGrant(model);
        if (action.Kind == "ability")
        {
            return key switch
            {
                "MANAFICATION" => !instantGrant && stacks < 3 && model.Resource("MAGICKED_SWORDPLAY") == 0 &&
                    !ManaficationBreaksCombo(model),
                "ACCELERATION" => CanPrimeAcceleration(model),
                "SWIFTCAST" => CanPrimeAcceleration(model) && !accelerationReady,
                "CORPS_A_CORPS" => !moving || sword > 0,
                _ => true,
            };
        }
        if (finisher == 2) return key == "RESOLUTION";
        if (finisher == 1) return key == "SCORCH";
        if (stacks == 3) return key is "VERHOLY" or "VERFLARE";
        var rangedManaficationSwords = model.JobRotationProfile == Level100 && model.Resource("MANAFICATION") > 0;
        var strandedBeyondMelee = !rangedManaficationSwords && sword > 0 && !moving &&
            caster != null && enemy != null &&
            Vector3.Distance(caster.Position, enemy.Position) - caster.HitboxRadius - enemy.HitboxRadius > 5.5f;
        if (sword == 2 && !strandedBeyondMelee) return key == "ENCHANTED_REDOUBLEMENT";
        if (sword == 1 && !strandedBeyondMelee) return key == "ENCHANTED_ZWERCHHAU";
        var longSpell = key is "VERAERO" or "VERTHUNDER" or "VERAERO_III" or "VERTHUNDER_III";
        if (instantGrant || longSpell) return instantGrant && longSpell;
        if (key == "ENCHANTED_RIPOSTE")
        {
            var white = model.Resource("WHITE_MANA");
            var black = model.Resource("BLACK_MANA");
            var swordplay = model.Resource("MAGICKED_SWORDPLAY");
            if (!CombatJobActionPolicy.CanFundRedMageCombo(white, black, swordplay)) return false;
            if (swordplay == 0 && targetHorizon is { } horizon && double.IsFinite(horizon) &&
                !CanFinishSwordChain(horizon, action.RecastSeconds)) return false;
            if (caster != null && enemy != null && metadata(action.ActionId) is { EffectiveRange: <= 4 } melee)
            {
                var margin = moving ? .25f : .08f;
                if (Vector3.Distance(caster.Position, enemy.Position) >
                    Math.Max(1.5f, melee.EffectiveRange - margin) + caster.HitboxRadius + enemy.HitboxRadius)
                    return false;
            }
            return true;
        }
        return true;
    }

    internal static int SharedGcdPriority(CombatJobModelBridge model, string key)
    {
        var white = model.Resource("WHITE_MANA");
        var black = model.Resource("BLACK_MANA");
        var verstone = model.Resource("VERSTONE_READY") > 0;
        var verfire = model.Resource("VERFIRE_READY") > 0;
        var holy = ChooseVerholy(white, black, verstone, verfire);
        var aero = ChooseWhiteLongSpell(white, black, verstone, verfire);
        var spendGrandFirst = model.Resource("GRAND_IMPACT_READY") > 0 && model.Resource("MAGICKED_SWORDPLAY") == 0;
        return key switch
        {
            "RESOLUTION" => 11,
            "SCORCH" => 10,
            "VERHOLY" => holy ? 9 : 8,
            "VERFLARE" => holy ? 8 : 9,
            "ENCHANTED_REDOUBLEMENT" or "ENCHANTED_ZWERCHHAU" => 7,
            "GRAND_IMPACT" when spendGrandFirst => 6,
            "ENCHANTED_RIPOSTE" => 5,
            "VERAERO" or "VERAERO_III" => aero ? 5 : 4,
            "VERTHUNDER" or "VERTHUNDER_III" => aero ? 4 : 5,
            "GRAND_IMPACT" => 4,
            "VERSTONE" => white <= black ? 3 : 2,
            "VERFIRE" => white <= black ? 2 : 3,
            "JOLT_III" or "JOLT_II" => 1,
            _ => 0,
        };
    }
}
