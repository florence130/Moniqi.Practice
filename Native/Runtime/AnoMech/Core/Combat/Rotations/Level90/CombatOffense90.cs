#nullable enable
using System;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

internal readonly record struct DragoonOpeningChoice(DragoonWeavePlan90 Plan, double PullTime,
    bool RaidBuffReady = false, Action<DragoonWeavePlan90.Entry>? OnChoice = null);

internal sealed class CombatOffense90(CombatJobModelBridge model, CombatActorToken target,
    Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
    Func<CombatJobModelAction, bool>? held, bool moving, bool movementRequired,
    Func<CombatJobModelAction, bool>? futureGcdAdmission, bool lateStardiver, bool ordinaryEncounter)
{
    public const string Profile90 = "cn-2026.10.06-dsr-p1-offense-admission90-v1";

    private readonly string job = model.JobKey;
    private bool PlannedReturn => model.BossModWindow is { HasMovementPlan: true, RaidBuffsIn: < float.MaxValue };

    internal static CombatJobModelAction? Select(string profile, CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held = null, bool moving = false, bool movementRequired = false,
        Func<CombatJobModelAction, bool>? futureGcdAdmission = null, DragoonOpeningChoice? opening = null,
        bool lateStardiver = false, bool prioritizeDragonActions = false, bool ordinaryEncounter = false)
    {
        if (profile != Profile90 || model.Level != 90)
            throw new InvalidOperationException("Offense admission requires its selected level90 contract.");
        if (!model.SourceCanAct) return null;
        var choice = new CombatOffense90(model, target, metadata, admitted, held, moving, movementRequired,
            futureGcdAdmission, lateStardiver, ordinaryEncounter);
        return choice.Choose(opening, prioritizeDragonActions);
    }

    private CombatJobModelAction? Choose(DragoonOpeningChoice? opening, bool prioritizeDragonActions)
    {
        if (!CombatWeave90.Supports(job)) return GeneralPriority() ?? RangedFallback();
        var gcd = SelectGcd() ?? RangedFallback();
        if (gcd != null) return gcd;

        var remaining = CombatJobActionPolicy.GcdRemaining(model);
        if (ordinaryEncounter && job == "WHM" && moving)
        {
            if (remaining <= 0 && CanCastAfterArrival()) return null;
            if (MovingWhiteMage(remaining) is { } instant) return instant;
        }
        if (job == "DRG")
        {
            if (ordinaryEncounter && remaining <= 0 && RangedTalon() is { } talon) return talon;
            if (opening is { } fixedPlan) return PlannedWeave(fixedPlan, remaining);
            if ((prioritizeDragonActions || ordinaryEncounter) && DragonBurst(remaining) is { } burst) return burst;
            if (futureGcdAdmission != null && CombatDragoonCombo.SelectLifeSurge(model, target, metadata,
                    admitted, held, futureGcdAdmission, remaining) is { } surge) return surge;
        }
        return SelectAbility(remaining);
    }

    private bool Denied(CombatJobModelAction action)
    {
        if (job == "DRG" && CombatDragoonCombo.BlocksMeleeChoice(action, false)) return true;
        if (held?.Invoke(action) == true) return true;
        if (ordinaryEncounter && job == "DRG" && SaveForSecondTarget(action.Key)) return true;
        if (ordinaryEncounter && job == "WHM" && model.BossModWindow is { } window && !window.CastFits(action.CastSeconds)) return true;
        if (job == "BRD" && action.Key == "APEX_ARROW" && model.Resource("SOUL_VOICE") < 80) return true;
        return !admitted(action);
    }

    private bool SaveForSecondTarget(string key)
    {
        if (model.BossModWindow is not { SecondTargetIn: > 0 and <= 21 and var opens, DowntimeIn: var until } ||
            !(until >= opens + 4)) return false;
        return key switch
        {
            "GEIRSKOGUL" => !PlannedReturn || opens > 14,
            "NASTROND" or "STARDIVER" => PlannedReturn && CombatJobActionPolicy.ResourceRemaining(model, "LIFE_OF_THE_DRAGON") > opens + 3,
            _ => false
        };
    }

    private CombatJobModelAction? GeneralPriority() => job == "BLM"
        ? CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model, target, metadata,
            Denied, actionQueryProfile: CombatJobModelBridge.PriorityQuery90, movementRequired: movementRequired, moving: moving)
        : CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, metadata, Denied, movementRequired);

    private CombatJobModelAction? SelectGcd()
    {
        bool Exclude(CombatJobModelAction action) => action.Kind == "ability" || Denied(action);
        return job switch
        {
            "DRG" => CombatDragoonCombo.Select(model, target, metadata, Denied, ordinaryEncounter: ordinaryEncounter),
            "WAR" => CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90, model, metadata, Exclude,
                movementRequired, ordinaryEncounter),
            _ => CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, metadata, Exclude, movementRequired)
        };
    }

    private CombatJobModelAction? SelectAbility(double remaining)
    {
        if (job == "WAR") return CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90, model, metadata,
            action => action.Kind != "ability" || Denied(action), movementRequired, ordinaryEncounter);
        var weave = CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, metadata,
            action => action.Kind != "ability" || Denied(action) ||
                remaining > 0 && !CombatWeave90.Fits(job, action.Key, remaining, lateStardiver), movementRequired);
        if (weave != null || job != "PLD" || !ordinaryEncounter && model.BossModWindow?.Plan.SafeMeleeWeave != true ||
            moving || movementRequired || remaining < .85 || model.BossModActor(model.SourceActor) is not { } paladin ||
            model.BossModActor(target) is not { } boss || metadata(9) is not { } melee ||
            Vector3.Distance(paladin.Position, boss.Position) > melee.EffectiveRange + paladin.HitboxRadius + boss.HitboxRadius)
            return weave;
        return model.Actions(16461).FirstOrDefault(a => a.Key == "INTERVENE" && a.Ready && !Denied(a));
    }

    private CombatJobModelAction? PlannedWeave(DragoonOpeningChoice opening, double remaining)
    {
        var planned = opening.Plan.Choose(opening.PullTime, target, metadata, admitted, held, futureGcdAdmission,
            movementRequired, opening.RaidBuffReady, out var entry);
        if (entry != null) opening.OnChoice?.Invoke(entry);
        if (planned != null || !opening.Plan.ReferenceEnded(opening.PullTime)) return planned;
        return CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, metadata,
            a => a.Kind != "ability" || a.Key == "BATTLE_LITANY" || Denied(a) ||
                !CombatWeave90.Fits(job, a.Key, remaining, lateStardiver), movementRequired);
    }

    private CombatJobModelAction? DragonBurst(double remaining)
    {
        CombatJobModelAction? Ready(uint id, string? key = null) => model.Actions(id).FirstOrDefault(a =>
            (key == null || a.Key == key) && a.Ready && CombatWeave90.Fits(job, a.Key, remaining,
                lateStardiver && key == "STARDIVER") && !Denied(a));
        CombatJobModelAction? Jump(uint id, string key) => movementRequired ? null : Ready(id, key);
        if (ordinaryEncounter && model.BossModWindow is { SecondTargetIn: 0 })
        {
            var area = Ready(3555, "GEIRSKOGUL") ?? Jump(16480, "STARDIVER");
            if (area != null) return area;
            if (PlannedReturn && (Ready(7400, "NASTROND") ?? Jump(96, "DRAGONFIRE_DIVE")) is { } followUp) return followUp;
        }
        return Ready(3557) ?? Ready(85) ?? Ready(3555, "GEIRSKOGUL") ?? Jump(16480, "STARDIVER") ??
            Jump(16478, "HIGH_JUMP") ?? Jump(96, "DRAGONFIRE_DIVE");
    }

    // A rejected melee combo cannot opt into a ranged weaponskill while in melee range.
    private CombatJobModelAction? RangedTalon()
    {
        if (model.BossModActor(model.SourceActor) is not { } dragoon || model.BossModActor(target) is not { } foe ||
            metadata(75) is not { } thrust || !(Vector3.Distance(dragoon.Position, foe.Position) >
                thrust.EffectiveRange + dragoon.HitboxRadius + foe.HitboxRadius)) return null;
        return model.Actions(90).FirstOrDefault(a => a.Key == "PIERCING_TALON" && a.Ready && held?.Invoke(a) != true && admitted(a));
    }

    private bool CanCastAfterArrival() => model.BossModWindow is { CastWindowAfterArrival: > 0 } stop &&
        model.Actions(25859).Any(a => a.Key == "GLARE_III" && a.Ready &&
            a.CastSeconds <= stop.CastWindowAfterArrival && a.CastSeconds + .55f < stop.DowntimeIn);

    private CombatJobModelAction? MovingWhiteMage(double remaining)
    {
        if (model.Resource("SWIFTCAST") == 0 && (remaining <= 0 || CombatWeave90.Fits(job, "SWIFTCAST", remaining)) &&
            model.Actions(7561).FirstOrDefault(a => a.Key == "SWIFTCAST" && a.Ready && !Denied(a)) is { } swift) return swift;
        return remaining <= 0 ? model.Actions(16532).FirstOrDefault(a => a.Key == "DIA" && a.Ready && !Denied(a)) : null;
    }

    private CombatJobModelAction? RangedFallback()
    {
        var fallback = job switch
        {
            "PLD" => 24u,
            "WAR" => 46u,
            "SCH" when moving => 17870u,
            _ => 0u
        };
        return fallback == 0 ? null : model.Actions(fallback).FirstOrDefault(action => action.ActionId == fallback && action.Ready &&
            action.ComboReady && action.DamagePotency > 0 && metadata(action.ActionId) != null && !Denied(action));
    }
}
