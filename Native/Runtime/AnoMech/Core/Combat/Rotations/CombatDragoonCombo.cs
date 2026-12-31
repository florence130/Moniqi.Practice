#nullable enable
using System;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

internal static class CombatDragoonCombo
{
    internal static bool BlocksMeleeChoice(CombatJobModelAction action, bool mustTravel) =>
        action.ActionId == 90 || action.Key == "PIERCING_TALON" ||
        mustTravel && action.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER";

    internal static CombatJobModelAction? Select(CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> denied, bool requireReady = true,
        bool ordinaryEncounter = false)
    {
        var actions = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, CombatJobActionPolicy.Priority("DRG"));
        CombatJobModelAction? Ready(string key) => actions.FirstOrDefault(a => a.Key == key &&
            (!requireReady || a.Ready) && a.ComboReady && a.Kind != "ability" && metadata(a.ActionId) != null && !denied(a));
        CombatJobModelAction? Restart() => Ready("RAIDEN_THRUST") ?? Ready("TRUE_THRUST");
        var chaos = model.Resource("DRG_CHAOS_COMBO_TRACKER");
        var heavens = model.Resource("DRG_HEAVENS_COMBO_TRACKER");
        // A refused Drakesbane (the client's own combo disagreeing) restarts the chain; returning null fell
        // through to Piercing Talon, which keeps the combo, so the player AI repeated Talon in melee range.
        if (chaos == 4 || heavens == 4) return Ready("DRAKESBANE") ?? Restart();
        if (chaos == 3) return Ready("WHEELING_THRUST");
        if (heavens == 3) return Ready("FANG_AND_CLAW");
        if (chaos == 2) return Ready("CHAOTIC_SPRING");
        if (heavens == 2) return Ready("HEAVENS_THRUST");
        if (chaos == 1 || heavens == 1)
        {
            var recast = actions.First(a => a.Key == "TRUE_THRUST").RecastSeconds;
            var refresh = ShouldRefresh(model, target, recast, out var powerLeft);
            if (model.BossModWindow is { DowntimeIn: > 0 and var available } window && (ordinaryEncounter || window.Plan.TargetReturns) &&
                powerLeft >= available && available < recast + .45 + 3 * 3)
                refresh = false;
            return Ready(refresh ? "DISEMBOWEL" : "VORPAL_THRUST");
        }
        return Restart();
    }

    internal static bool ShouldRefresh(CombatJobModelBridge model, CombatActorToken target, double recast) =>
        ShouldRefresh(model, target, recast, out _);

    private static bool ShouldRefresh(CombatJobModelBridge model, CombatActorToken target, double recast, out double powerLeft)
    {
        var power = model.Snapshot.GetProperty("resources").EnumerateArray()
            .First(r => r.GetProperty("key").GetString() == "POWER_SURGE");
        powerLeft = power.GetProperty("value").GetDecimal() > 0 && power.GetProperty("remaining").ValueKind == JsonValueKind.Number
            ? power.GetProperty("remaining").GetDouble() : 0;
        var dotLeft = model.HostileEffectRemaining(model.NumericProfileId == CombatHitSettlement.Level80
            ? "CHAOS_THRUST_DOT" : "CHAOTIC_SPRING_DOT", target);
        // Decide before entering the branch. Once entered, its real combo wins over a
        // still-active DoT on a newly selected target; restarting would discard the chain.
        return powerLeft <= 5 * recast || dotLeft <= 2 * recast;
    }

    internal static CombatJobModelAction? SelectLifeSurge(CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held, Func<CombatJobModelAction, bool> futureGcdAdmission, double remaining)
    {
        if (!CombatWeave90.Fits("DRG", "LIFE_SURGE", remaining) || model.Resource("LIFE_SURGE") > 0) return null;
        var buff = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LIFE_SURGE");
        if (buff.GetProperty("timeout").ValueKind != JsonValueKind.Number ||
            remaining + .05 >= buff.GetProperty("timeout").GetDouble()) return null;
        var next = Select(model, target, metadata,
            a => held?.Invoke(a) == true || !futureGcdAdmission(a), requireReady: false);
        if (next?.Key is not ("HEAVENS_THRUST" or "DRAKESBANE")) return null;
        var charges = model.Cooldowns.Require("cd_LIFE_SURGE");
        var lance = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LANCE_CHARGE");
        var lanceCovers = lance.GetProperty("value").GetDecimal() > 0 && lance.GetProperty("enabled").GetBoolean() &&
            lance.GetProperty("remaining").ValueKind == JsonValueKind.Number && lance.GetProperty("remaining").GetDouble() > remaining + .05;
        if (charges.Charges < charges.MaxCharges && !lanceCovers) return null;
        return model.Actions(83).FirstOrDefault(a => a.Key == "LIFE_SURGE" && a.Ready && a.Kind == "ability" &&
            a.CastSeconds == 0 && a.CooldownKey != "cd_GCD" && a.SecondaryCooldownKey != "cd_GCD" &&
            metadata(a.ActionId) is { CanTargetSelf: true } && held?.Invoke(a) != true && admitted(a));
    }
}
