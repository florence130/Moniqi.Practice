#nullable enable
using System;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

internal readonly record struct DragoonRotationWindow(bool FinalUptime, bool PrioritizeDragonActions,
    bool PrioritizeDragonfire, double? FinisherIn, double MovementIn);

internal static class CombatDragoon90Rotation
{
    internal static CombatJobModelAction? Select(CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool> futureGcdAdmission, Func<CombatJobModelAction, bool> held,
        bool moving, bool movementRequired, DragoonRotationWindow timing)
    {
        if (!model.SourceCanAct) return null;
        var final = timing.FinalUptime;
        var deadline = timing.FinisherIn;
        var movementIn = timing.MovementIn;
        var remaining = CombatJobActionPolicy.GcdRemaining(model);
        // Leave the late slot available when another full weave may be lost to travel or expiry.
        var waitForFullLock = final && deadline == null && remaining > 0 && !moving && !movementRequired &&
            movementIn > remaining + 3 && CombatJobActionPolicy.ResourceRemaining(model, "LIFE_OF_THE_DRAGON") > remaining + 5;
        // Align a free Dragonfire with the next Lance Charge only while the current raid buffs
        // and movement forecast leave room to weave both. Never delay a ready GCD.
        bool Hold(CombatJobModelAction action) => held(action) ||
            final && action.Key == "DRAGONFIRE_DIVE" && deadline == null && remaining > 0 && !moving &&
            model.BossModWindow is { } window && model.SecondsToNextCharge("cd_LANCE_CHARGE") is > 0 and <= 2.5 and var lanceIn &&
            Math.Min(window.RaidBuffsLeft, Math.Min(window.DowntimeIn, movementIn)) > lanceIn + 5;
        var selected = CombatOffense90.Select(CombatOffense90.Profile90, model, target,
            metadata, admitted, Hold, moving, movementRequired, futureGcdAdmission,
            lateStardiver: !waitForFullLock, prioritizeDragonActions: timing.PrioritizeDragonActions);
        if (selected is { Kind: not "ability" })
        {
            // Commit only at the fork. Both weaponskills must land before the visual cast ends.
            if (selected.Key == "DISEMBOWEL" && deadline is { } left &&
                DirectFinish(left, selected.RecastSeconds, CombatJobActionPolicy.ResourceRemaining(model, "POWER_SURGE")) &&
                model.Resource("DRG_HEAVENS_COMBO_TRACKER") == 1)
                return model.Actions(78).FirstOrDefault(a => a is { Key: "VORPAL_THRUST", Ready: true, ComboReady: true,
                    Kind: "weaponskill" } && metadata(a.ActionId) != null && !held(a) && admitted(a)) ?? selected;
            return selected;
        }
        if (remaining <= 0 || selected?.Key is "LANCE_CHARGE" or "BATTLE_LITANY" or "GEIRSKOGUL" or "LIFE_SURGE")
            return selected;

        bool Fits(string key) => CombatWeave90.Fits("DRG", key, remaining);
        CombatJobModelAction? Weave(uint id, string key) => !Fits(key) ? null : model.Actions(id).FirstOrDefault(a =>
            a.Key == key && CombatPlannedNativeInput.IsOriginalInstantAbility(a) && metadata(id) != null && !Hold(a) && admitted(a));
        bool Expiring(string key) => CombatJobActionPolicy.ResourceRemaining(model, key) <= remaining + 2.5;
        if ((selected?.Key == "NASTROND" && Expiring("NASTROND_READY")) ||
            (selected?.Key == "MIRAGE_DIVE" && Expiring("DIVE_READY")) ||
            (selected?.Key == "STARDIVER" && Expiring("LIFE_OF_THE_DRAGON"))) return selected;

        // Spend two scales before the next Raiden Thrust, never in place of a ready weaponskill.
        if (selected?.Key != "WYRMWIND_THRUST" && model.Resource("FIRSTMINDS_FOCUS") == 2 &&
            (model.Resource("DRACONIAN_FIRE") > 0 || model.Resource("DRG_CHAOS_COMBO_TRACKER") == 4 ||
                model.Resource("DRG_HEAVENS_COMBO_TRACKER") == 4) &&
            Weave(25773, "WYRMWIND_THRUST") is { } wyrm) return wyrm;

        if (deadline is { } end && Fits("LIFE_SURGE") && model.Resource("LIFE_SURGE") == 0 &&
            CombatDragoonCombo.Select(model, target, metadata,
                a => held(a) || !futureGcdAdmission(a), requireReady: false) is { } next &&
            next.Key is ("HEAVENS_THRUST" or "DRAKESBANE") && end > remaining + (next.Key == "HEAVENS_THRUST" ? .71 : 1) + .05 &&
            SurgeCovers(model, remaining) && metadata(83) is { CanTargetSelf: true } &&
            Weave(83, "LIFE_SURGE") is { } surge) return surge;

        // Use a full jump slot first. Nastrond can still fit a shorter one.
        if (!movementRequired && waitForFullLock && selected?.Key == "NASTROND" &&
            Weave(16480, "STARDIVER") is { } star) return star;
        if (!movementRequired && (timing.PrioritizeDragonfire || final && model.Resource("LANCE_CHARGE") > 0) &&
            selected?.Key is ("HIGH_JUMP" or "MIRAGE_DIVE") &&
            Weave(96, "DRAGONFIRE_DIVE") is { } fire) return fire;
        return selected;
    }

    // Even a rear Chaotic Spring with two ticks trails the direct combo at level 90.
    // Keep an extra second clear between the visual cast and the next possible tick.
    internal static bool DirectFinish(double left, double recast, double powerLeft) =>
        recast > 0 && left > recast + .71 + .05 && left + 1 < recast + .45 + 2 * 3 && powerLeft >= left;

    private static bool SurgeCovers(CombatJobModelBridge model, double remaining)
    {
        var resource = model.Snapshot.GetProperty("resources").EnumerateArray()
            .FirstOrDefault(r => r.GetProperty("key").ValueEquals("LIFE_SURGE"));
        return resource.ValueKind == JsonValueKind.Object && resource.TryGetProperty("timeout", out var timeout) &&
            timeout.ValueKind == JsonValueKind.Number && timeout.GetDouble() > remaining + .05;
    }
}
