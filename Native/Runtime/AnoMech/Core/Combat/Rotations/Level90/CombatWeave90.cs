#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatWeave90
{
    internal static bool Supports(string job) => job is "WAR" or "PLD" or "WHM" or "SCH" or "DRG" or "BRD";

    // An explicitly allowed late Stardiver can clip the next GCD by up to 0.6 seconds.
    internal static double Lock(string job, string key, bool lateStardiver = false)
        => job == "WAR" && key == "ONSLAUGHT" ? .8 : job == "DRG" ? key switch
        {
            "JUMP" => .8,
            "STARDIVER" when lateStardiver => .9,
            "ELUSIVE_JUMP" => 1,
            _ => CombatNavigationActions.DragoonJumpLock(key) ?? .7,
        } : .7;

    internal static bool Fits(string job, string key, double remaining, bool lateStardiver = false)
        => Supports(job) &&
            CombatJobActionPolicy.WeaveFits(remaining, Lock(job, key, lateStardiver));

    internal static CombatJobModelAction? SelectUtility(CombatJobModelBridge model,
        CombatJobModelAction? offense, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool> admitted, Func<CombatJobModelAction, bool> offensiveGeometry,
        bool needLucid)
    {
        var job = model.JobKey;
        if (model.Level != 90 || !Supports(job) || !model.SourceCanAct ||
            offense != null) return null;
        var remaining = CombatJobActionPolicy.GcdRemaining(model);
        if (needLucid && model.Resource("MANA") < 6000 &&
            (Fits(job, "LUCID_DREAMING", remaining) || remaining == 0 &&
                ManaPreventsOffensiveGcd(model, metadata, offensiveGeometry)))
        {
            return model.Actions(7562).FirstOrDefault(a => a.Key == "LUCID_DREAMING" && a.Ready && admitted(a));
        }
        return null;
    }

    private static bool ManaPreventsOffensiveGcd(CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted)
    {
        var job = model.JobKey;
        var possible = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, CombatJobActionPolicy.Priority(job))
            .Where(a => a.Kind != "ability" && a.ComboReady && (a.ResolvedKey == null || a.ResolvedKey == a.Key) &&
                metadata(a.ActionId) is { } m && (a.DamagePotency > 0 ||
                    a.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean()) ||
                    m.CanTargetHostile && !m.CanTargetSelf && !m.CanTargetParty && !m.CanTargetAlly) && admitted(a)).ToArray();
        if (possible.Any(a => a.Ready)) return false;
        return possible.Any(a => a.Availability.GetProperty("status").GetProperty("unavailableReasons") is var reasons &&
            reasons.GetArrayLength() == 1 && reasons[0].GetString() == "not enough MP");
    }
}
