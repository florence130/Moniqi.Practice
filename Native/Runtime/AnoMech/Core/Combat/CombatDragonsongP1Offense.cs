#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public static class CombatDragonsongP1Offense
{
    private static readonly uint[] DragoonBurstBuffs = [3557, 85];
    public const string Profile90 = "cn-2026.10.06-dsr-p1-offense-admission90-v1";

    public static bool Selected(string? phase, bool sourceOwned, bool selectedNumerical, int level)
        => phase == "P1" && sourceOwned && selectedNumerical && level == 90;

    public static bool CanSubmit(CombatJobModelAction action, CombatJobActionMetadata? metadata,
        Vector3 source, float sourceRadius, Vector3 target, float targetRadius, bool moving) =>
        CombatAttackTarget.CanSubmit(action, metadata, source, sourceRadius, target, targetRadius, moving);

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held = null, bool moving = false, bool movementRequired = false,
        Func<CombatJobModelAction, bool>? futureGcdAdmission = null,
        CombatDragonsong90DragoonPlan? fixedDragoonPlan = null, double pullTime = 0, bool openingRaidBuffReady = false,
        Action<CombatDragonsong90DragoonPlan.Entry>? plannedChoice = null, bool lateStardiver = false,
        bool prioritizeThordanDragonActions = false, bool ordinaryEncounter = false)
    {
        if (profile != Profile90 || model.Snapshot.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("P1 offense admission requires its selected level90 contract.");
        if (!CombatDragonsong90ActionPolicy.SourceCanAct(model)) return null;
        var job = model.Snapshot.GetProperty("job").GetString()!;
        var plannedReturn = model.BossModWindow is { HasMovementPlan: true, RaidBuffsIn: < float.MaxValue };
        var prepareDragon = ordinaryEncounter && job == "DRG" &&
            model.BossModWindow is { SecondTargetIn: > 0 and <= 21 and var opens, DowntimeIn: var until } &&
            until >= opens + 4;
        bool Denied(CombatJobModelAction action) => job == "DRG" && (action.ActionId == 90 || action.Key == "PIERCING_TALON") || held?.Invoke(action) == true ||
            prepareDragon && action.Key switch
            {
                "GEIRSKOGUL" => !plannedReturn || model.BossModWindow!.SecondTargetIn > 14,
                "NASTROND" or "STARDIVER" => plannedReturn && CombatJobActionPolicy.ResourceRemaining(model, "LIFE_OF_THE_DRAGON") >
                    model.BossModWindow!.SecondTargetIn + 3,
                _ => false
            } ||
            ordinaryEncounter && job == "WHM" && model.BossModWindow is { } window &&
            !window.CastFits(action.CastSeconds) ||
            job == "BRD" && action.Key == "APEX_ARROW" && model.Resource("SOUL_VOICE") < 80 || !admitted(action);
        if (UsesOriginalWeavePolicy(job))
        {
            var gcd = job == "DRG"
                ? DragoonGcd(model, target, metadata, Denied, ordinaryEncounter: ordinaryEncounter)
                : job == "WAR" ? CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90,
                    model, metadata, action => action.Kind == "ability" || Denied(action), movementRequired, ordinaryEncounter)
                : CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                    model, target, metadata, action => action.Kind == "ability" || Denied(action), movementRequired);
            gcd ??= RangedFallback(job, model, metadata, Denied, moving);
            if (gcd != null) return gcd;
            var remaining = GcdRemaining(model);
            // A rejected combo at melee range must never loop into Piercing Talon.
            // Use the ranged weaponskill only while physically outside the hitbox.
            if (ordinaryEncounter && job == "DRG" && remaining <= 0 &&
                model.BossModActor(model.SourceActor) is { } dragoon && model.BossModActor(target) is { } foe &&
                metadata(75) is { } thrust &&
                Vector3.Distance(dragoon.Position, foe.Position) > thrust.EffectiveRange + dragoon.HitboxRadius + foe.HitboxRadius &&
                model.Actions(90).FirstOrDefault(a => a.Key == "PIERCING_TALON" && a.Ready &&
                    held?.Invoke(a) != true && admitted(a)) is { } talon) return talon;
            // Reapplying an active Dia sacrifices the stronger direct hit.
            // Finish a short step if the next Glare fits at the stop.
            if (ordinaryEncounter && job == "WHM" && moving && remaining <= 0 &&
                model.BossModWindow is { CastWindowAfterArrival: > 0 } stop &&
                model.Actions(25859).Any(a => a.Key == "GLARE_III" && a.Ready &&
                    a.CastSeconds <= stop.CastWindowAfterArrival && a.CastSeconds + .55f < stop.DowntimeIn))
                return null;
            if (ordinaryEncounter && job == "WHM" && moving && model.Resource("SWIFTCAST") == 0 &&
                (remaining <= 0 || OriginalAbilityFits(job, "SWIFTCAST", remaining)) &&
                model.Actions(7561).FirstOrDefault(a => a.Key == "SWIFTCAST" && a.Ready && !Denied(a)) is { } swift)
                return swift;
            // A forced run can outlast a whole recast. A lily, a ready Misery
            // or Swiftcast already had first choice. Dia also deals direct damage.
            if (ordinaryEncounter && job == "WHM" && moving && remaining <= 0 &&
                model.Actions(16532).FirstOrDefault(a => a.Key == "DIA" && a.Ready && !Denied(a)) is { } dia)
                return dia;
            if (job == "DRG" && fixedDragoonPlan != null)
            {
                var planned = fixedDragoonPlan.Choose(pullTime, target, metadata, admitted, held, futureGcdAdmission,
                    movementRequired, openingRaidBuffReady, out var entry);
                if (entry != null) plannedChoice?.Invoke(entry);
                if (planned != null || !fixedDragoonPlan.ReferenceEnded(pullTime)) return planned;
                return CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                    model, target, metadata, a => a.Kind != "ability" || a.Key == "BATTLE_LITANY" || Denied(a) ||
                        !OriginalAbilityFits(job, a.Key, remaining, lateStardiver), movementRequired);
            }
            if ((prioritizeThordanDragonActions || ordinaryEncounter) && job == "DRG")
            {
                if (ordinaryEncounter && model.BossModWindow is { SecondTargetIn: 0 })
                {
                    if (model.Actions(3555).FirstOrDefault(a => a.Key == "GEIRSKOGUL" && a.Ready &&
                        OriginalAbilityFits(job, a.Key, remaining) && !Denied(a)) is { } line) return line;
                    if (!movementRequired && model.Actions(16480).FirstOrDefault(a => a.Key == "STARDIVER" && a.Ready &&
                        OriginalAbilityFits(job, a.Key, remaining, lateStardiver) && !Denied(a)) is { } burst) return burst;
                    if (plannedReturn && model.Actions(7400).FirstOrDefault(a => a.Key == "NASTROND" && a.Ready &&
                        OriginalAbilityFits(job, a.Key, remaining) && !Denied(a)) is { } nastrond) return nastrond;
                    if (plannedReturn && !movementRequired && model.Actions(96).FirstOrDefault(a => a.Key == "DRAGONFIRE_DIVE" && a.Ready &&
                        OriginalAbilityFits(job, a.Key, remaining) && !Denied(a)) is { } fire) return fire;
                }
                // Buff the party and the following jumps while their original slots are open.
                // Both buffs are instant self actions, so a coming movement does not suppress them.
                foreach (var buffId in DragoonBurstBuffs)
                    if (model.Actions(buffId).FirstOrDefault(a => a.Ready && OriginalAbilityFits(job, a.Key, remaining) && !Denied(a)) is { } buff)
                        return buff;
                var dragon = model.Actions(3555).FirstOrDefault(a => a.Key == "GEIRSKOGUL" && a.Ready &&
                    OriginalAbilityFits(job, a.Key, remaining) && !Denied(a));
                if (dragon != null) return dragon;
                if (!movementRequired && model.Actions(16480).FirstOrDefault(a => a.Key == "STARDIVER" && a.Ready &&
                    OriginalAbilityFits(job, a.Key, remaining, lateStardiver) && !Denied(a)) is { } dive) return dive;
                if (!movementRequired && model.Actions(16478).FirstOrDefault(a => a.Key == "HIGH_JUMP" && a.Ready &&
                    OriginalAbilityFits(job, a.Key, remaining) && !Denied(a)) is { } jump) return jump;
                if (!movementRequired && model.Actions(96).FirstOrDefault(a => a.Key == "DRAGONFIRE_DIVE" && a.Ready &&
                    OriginalAbilityFits(job, a.Key, remaining) && !Denied(a)) is { } dragonfire) return dragonfire;
            }
            if (job == "DRG" && futureGcdAdmission != null &&
                SelectLifeSurge(model, target, metadata, admitted, held, futureGcdAdmission, remaining) is { } surge) return surge;
            if (job == "WAR") return CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90,
                model, metadata, action => action.Kind != "ability" || Denied(action), movementRequired, ordinaryEncounter);
            // A ready but unusable GCD may need an original resource preparation input.
            // Otherwise the complete original lock must fit before the next GCD.
            var weave = CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, metadata, action => action.Kind != "ability" || Denied(action) ||
                    remaining > 0 && !OriginalAbilityFits(job, action.Key, remaining, lateStardiver), movementRequired);
            if (weave != null || job != "PLD" || !ordinaryEncounter && model.BossModWindow?.Phase is not ("P2" or "P3") ||
                moving || movementRequired || remaining < .85 || model.BossModActor(model.SourceActor) is not { } paladin ||
                model.BossModActor(target) is not { } boss || metadata(9) is not { } melee ||
                Vector3.Distance(paladin.Position, boss.Position) > melee.EffectiveRange + paladin.HitboxRadius + boss.HitboxRadius)
                return weave;
            return model.Actions(16461).FirstOrDefault(a => a.Key == "INTERVENE" && a.Ready && !Denied(a));
        }
        var selected = job == "BLM"
            ? CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model, target, metadata,
                Denied, actionQueryProfile: CombatJobModelBridge.PriorityQuery90, movementRequired: movementRequired, moving: moving)
            : CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,
                model, target, metadata, Denied, movementRequired);
        return selected ?? RangedFallback(job, model, metadata, Denied, moving);
    }

    internal static bool UsesOriginalWeavePolicy(string job) => job is "WAR" or "PLD" or "WHM" or "SCH" or "DRG" or "BRD";

    // lateStardiver (P2-P7 only; P1 keeps the pinned original 1.5 s): the bots decide only once their last action is
    // no longer pending, ~0.9 s after a GCD, so at most ~1.5 s of it is left and Stardiver (1.5 s lock) almost never
    // fitted: 1 use in P2 against the kills' 3 (game run 2026-11-14 20:23), 720 potency each against the ~75 a 0.55 s
    // GCD clip costs. It now starts with 0.9 s left; the next GCD may slip by up to ~0.6 s.
    internal static double OriginalAbilityLock(string job, string key, bool lateStardiver = false)
        => job == "WAR" && key == "ONSLAUGHT" ? .8 : job == "DRG" ? key switch
        {
            "JUMP" => .8,
            "STARDIVER" when lateStardiver => .9,
            "ELUSIVE_JUMP" => 1,
            _ => CombatNavigationActions.DragoonJumpLock(key) ?? .7,
        } : .7;

    internal static bool OriginalAbilityFits(string job, string key, double remaining, bool lateStardiver = false)
        => UsesOriginalWeavePolicy(job) &&
            CombatJobActionPolicy.WeaveFits(remaining, OriginalAbilityLock(job, key, lateStardiver));

    internal static double GcdRemaining(CombatJobModelBridge model) => CombatJobActionPolicy.GcdRemaining(model);

    internal static CombatJobModelAction? DragoonGcd(CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> denied, bool requireReady = true,
        bool ordinaryEncounter = false)
    {
        var actions = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, CombatJobActionPolicy.Priority("DRG"));
        CombatJobModelAction? Ready(params string[] keys) => keys.Select(key =>
            actions.FirstOrDefault(a => a.Key == key && (!requireReady || a.Ready) && a.ComboReady && a.Kind != "ability" &&
                metadata(a.ActionId) != null && !denied(a))).FirstOrDefault(a => a != null);
        var chaos = model.Resource("DRG_CHAOS_COMBO_TRACKER");
        var heavens = model.Resource("DRG_HEAVENS_COMBO_TRACKER");
        // A refused Drakesbane (the client's own combo disagreeing) restarts the chain; returning null fell
        // through to Piercing Talon, which keeps the combo, so the player AI repeated Talon in melee range.
        if (chaos == 4 || heavens == 4) return Ready("DRAKESBANE") ?? Ready("RAIDEN_THRUST", "TRUE_THRUST");
        if (chaos == 3) return Ready("WHEELING_THRUST");
        if (heavens == 3) return Ready("FANG_AND_CLAW");
        if (chaos == 2) return Ready("CHAOTIC_SPRING");
        if (heavens == 2) return Ready("HEAVENS_THRUST");
        if (chaos == 1 || heavens == 1)
        {
            var recast = actions.First(a => a.Key == "TRUE_THRUST").RecastSeconds;
            var refresh = RefreshDragoonBranch(model, target, recast, out var powerLeft);
            if (model.BossModWindow is { DowntimeIn: > 0 and var available } window && (ordinaryEncounter || window.Phase == "P2") &&
                powerLeft >= available && available < recast + .45 + 3 * 3)
                refresh = false;
            return Ready(refresh ? "DISEMBOWEL" : "VORPAL_THRUST");
        }
        return Ready("RAIDEN_THRUST", "TRUE_THRUST");
    }

    internal static bool RefreshDragoonBranch(CombatJobModelBridge model, CombatActorToken target, double recast) =>
        RefreshDragoonBranch(model, target, recast, out _);

    private static bool RefreshDragoonBranch(CombatJobModelBridge model, CombatActorToken target, double recast, out double powerLeft)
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

    internal static CombatJobModelAction? SelectUtility(CombatJobModelBridge model,
        CombatJobModelAction? offense, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool> admitted, Func<CombatJobModelAction, bool> offensiveGeometry,
        bool needLucid)
    {
        var job = model.Snapshot.GetProperty("job").GetString()!;
        if (model.Snapshot.GetProperty("level").GetInt32() != 90 || !UsesOriginalWeavePolicy(job) || !CombatDragonsong90ActionPolicy.SourceCanAct(model) ||
            offense != null) return null;
        var remaining = GcdRemaining(model);
        if (needLucid && model.Resource("MANA") < 6000 &&
            (OriginalAbilityFits(job, "LUCID_DREAMING", remaining) || remaining == 0 &&
                ManaPreventsOffensiveGcd(model, metadata, offensiveGeometry)))
        {
            return model.Actions(7562).FirstOrDefault(a => a.Key == "LUCID_DREAMING" && a.Ready && admitted(a));
        }
        return null;
    }

    private static bool ManaPreventsOffensiveGcd(CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted)
    {
        var job = model.Snapshot.GetProperty("job").GetString()!;
        var possible = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, CombatJobActionPolicy.Priority(job))
            .Where(a => a.Kind != "ability" && a.ComboReady && (a.ResolvedKey == null || a.ResolvedKey == a.Key) &&
                metadata(a.ActionId) is { } m && (a.DamagePotency > 0 ||
                    a.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean()) ||
                    m.CanTargetHostile && !m.CanTargetSelf && !m.CanTargetParty && !m.CanTargetAlly) && admitted(a)).ToArray();
        if (possible.Any(a => a.Ready)) return false;
        return possible.Any(a => a.Availability.GetProperty("status").GetProperty("unavailableReasons") is var reasons &&
            reasons.GetArrayLength() == 1 && reasons[0].GetString() == "not enough MP");
    }

    private static CombatJobModelAction? SelectLifeSurge(CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held, Func<CombatJobModelAction, bool> futureGcdAdmission, double remaining)
    {
        if (!OriginalAbilityFits("DRG", "LIFE_SURGE", remaining) || model.Resource("LIFE_SURGE") > 0) return null;
        var buff = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LIFE_SURGE");
        if (buff.GetProperty("timeout").ValueKind != JsonValueKind.Number ||
            remaining + .05 >= buff.GetProperty("timeout").GetDouble()) return null;
        var next = DragoonGcd(model, target, metadata,
            a => held?.Invoke(a) == true || !futureGcdAdmission(a), requireReady: false);
        if (next?.Key is not ("HEAVENS_THRUST" or "DRAKESBANE")) return null;
        var charges = model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_LIFE_SURGE");
        var lance = model.Snapshot.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "LANCE_CHARGE");
        var lanceCovers = lance.GetProperty("value").GetDecimal() > 0 && lance.GetProperty("enabled").GetBoolean() &&
            lance.GetProperty("remaining").ValueKind == JsonValueKind.Number && lance.GetProperty("remaining").GetDouble() > remaining + .05;
        if (charges.GetProperty("stacks").GetInt32() < charges.GetProperty("maxStacks").GetInt32() && !lanceCovers) return null;
        return model.Actions(83).FirstOrDefault(a => a.Key == "LIFE_SURGE" && a.Ready && a.Kind == "ability" &&
            a.CastSeconds == 0 && a.CooldownKey != "cd_GCD" && a.SecondaryCooldownKey != "cd_GCD" &&
            metadata(a.ActionId) is { CanTargetSelf: true } && held?.Invoke(a) != true && admitted(a));
    }

    private static CombatJobModelAction? RangedFallback(string job, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> denied, bool moving)
    {
        var fallback = job switch
        {
            "PLD" => 24u,
            "WAR" => 46u,
            "SCH" when moving => 17870u,
            _ => 0u,
        };
        if (fallback == 0) return null;
        return model.Actions(fallback).FirstOrDefault(action => action.ActionId == fallback && action.Ready &&
            action.ComboReady && action.DamagePotency > 0 && metadata(action.ActionId) != null && !denied(action));
    }
}
