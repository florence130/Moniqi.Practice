#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatWarrior90Rotation
{
    public const string Profile90 = "cn-2026.10.06-dsr-war90-rotation-v1";
    private static readonly string[] Keys =
    [
        "INNER_RELEASE", "INFURIATE", "UPHEAVAL", "ONSLAUGHT", "INNER_CHAOS", "PRIMAL_REND", "FELL_CLEAVE",
        "STORMS_EYE", "STORMS_PATH", "MAIM", "HEAVY_SWING",
    ];

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool>? held = null,
        bool movementRequired = false, bool ordinaryEncounter = false)
    {
        var state = model.Snapshot;
        if (profile != Profile90 || state.GetProperty("job").GetString() != "WAR" || state.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("This rotation requires its selected level90 WAR contract.");
        if (!CombatDragonsong90ActionPolicy.SourceCanAct(model)) return null;
        var actions = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, Keys);
        CombatJobModelAction? Ready(string key) => actions.FirstOrDefault(a => a.Key == key && a.Ready && a.ComboReady &&
            metadata(a.ActionId) != null && held?.Invoke(a) != true);
        double Remaining(string key) => state.GetProperty("resources").EnumerateArray()
            .Where(r => r.GetProperty("key").GetString() == key && r.GetProperty("value").GetDecimal() > 0 &&
                r.GetProperty("remaining").ValueKind == System.Text.Json.JsonValueKind.Number)
            .Select(r => r.GetProperty("remaining").GetDouble()).FirstOrDefault();
        var tempest = Remaining("SURGING_TEMPEST");
        var combo = model.Resource("STORM_COMBO");
        var release = model.Resource("INNER_RELEASE");
        var chaos = model.Resource("NASCENT_CHAOS");
        var gauge = model.Resource("BEAST_GAUGE");
        var recast = actions.Single(a => a.Key == "HEAVY_SWING").RecastSeconds;
        var saveRend = ordinaryEncounter &&
            model.BossModWindow is { SecondTargetIn: > 0 and var opens, DowntimeIn: var until } &&
            until > opens + recast + 1.16 && Remaining("PRIMAL_REND_READY") > opens + recast;
        var carryTempest = model.BossModWindow is { UntargetableDuration: > 0 and var away, DowntimeIn: > 0 and var uptime } &&
            (ordinaryEncounter || model.BossModWindow.Phase == "P2") &&
            uptime <= 6 * recast && tempest < Math.Min(55, away + uptime + 3 * recast) &&
            Math.Min(60, tempest + 30) > uptime + away;
        CombatJobModelAction? gcd;
        if (ordinaryEncounter && model.BossModWindow is { SecondTargetIn: 0 } && tempest > 0 &&
            !movementRequired && (chaos == 0 || Remaining("NASCENT_CHAOS") > recast + .1) &&
            (release == 0 || Remaining("INNER_RELEASE") > (double)release * recast + .5) &&
            Ready("PRIMAL_REND") is { } cleave)
            return cleave;
        if (tempest <= 0)
            gcd = Ready(combo == 2 ? "STORMS_EYE" : combo == 1 ? "MAIM" : "HEAVY_SWING");
        else if (chaos > 0) gcd = Ready("INNER_CHAOS");
        else if (release > 0)
        {
            var canLand = ordinaryEncounter && !movementRequired && !saveRend &&
                Remaining("INNER_RELEASE") > (double)release * recast + .5;
            gcd = (canLand ? Ready("PRIMAL_REND") : null) ?? Ready("FELL_CLEAVE");
        }
        else if (combo == 2 && (tempest <= 6 * recast || carryTempest)) gcd = Ready("STORMS_EYE");
        else gcd = (saveRend ? null : Ready("PRIMAL_REND")) ?? (gauge >= 50 ? Ready("FELL_CLEAVE") : null) ??
            Ready(combo == 2 ? "STORMS_PATH" : combo == 1 ? "MAIM" : "HEAVY_SWING");
        if (gcd != null) return gcd;
        var remaining = CombatDragonsongP1Offense.GcdRemaining(model);
        if (!CombatDragonsongP1Offense.OriginalAbilityFits("WAR", "INNER_RELEASE", remaining)) return null;
        // Both Thordan returns can fit two Upheavals before he leaves again.
        if (model.BossModWindow is { Phase: "P2", UntargetableDuration: > 0, DowntimeIn: >= 30.7f and <= 37f } &&
            Ready("UPHEAVAL") is { } earlyUpheaval) return earlyUpheaval;
        var finishing = ordinaryEncounter && model.BossModWindow is { DowntimeIn: > 1f and <= 10f };
        if (finishing && Ready("UPHEAVAL") is { } finalUpheaval) return finalUpheaval;
        if (tempest > 0 && chaos == 0 && Ready("INNER_RELEASE") is { } burst) return burst;
        // Infuriate must not overwrite Nascent Chaos or fill the gauge while free Release GCDs consume its deadline.
        if (tempest > 0 && gauge <= 50 && chaos == 0 && release == 0 && Ready("INFURIATE") is { } infuriate) return infuriate;
        if (tempest <= 0) return null;
        if (Ready("UPHEAVAL") is { } upheaval) return upheaval;
        var charges = state.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_ONSLAUGHT");
        // Nidhogg is stationary during Revenge of the Horde. Spend the travel charge
        // in a legal weave while its hit can still resolve before the release.
        var reserved = finishing || model.BossModWindow is { Phase: "P3" or "P6", DowntimeIn: > 1f and <= 10f } ? 0 : 1;
        return !movementRequired && charges.GetProperty("stacks").GetInt32() > reserved &&
            CombatDragonsongP1Offense.OriginalAbilityFits("WAR", "ONSLAUGHT", remaining) ? Ready("ONSLAUGHT") : null;
    }
}
