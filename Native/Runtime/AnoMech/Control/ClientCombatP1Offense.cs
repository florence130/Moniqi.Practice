#nullable enable
using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static bool HoldsP1Displacement(bool positionAction, float? time)
        => positionAction && time is (>= 38.6f and < 68.8f) or (>= 81.2f and < 89f);

    private bool HoldsP1Displacement(uint actionId, float? time)
        => HoldsP1Displacement(true, time) && Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>()
            .TryGetRow(actionId, out var row) && row.AffectsPosition;

    private float? P1PositionClock(int level)
        => level == 90 && Fight.Of(game.World) is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } fight
            ? fight.LogTime(game.World) : null;

    private bool UsesP1Offense(NpcCombatPreset preset)
    {
        var fight = Fight.Of(game.World);
        return CombatDragonsongP1Offense.Selected(fight?.Phase, fight?.SourceOwnsActions == true,
            fight?.SourceOwnsP1Support == true, preset.Profile.Level);
    }

    private CombatJobModelAction? SelectP1NpcOffense(SimPartyNpc source, CombatJobModelBridge model,
        CombatActorToken target, Func<CombatJobModelAction, bool>? held, bool p1 = true)
    {
        var enemy = game.World.Children.OfType<SimEnemy>().FirstOrDefault(candidate =>
            candidate.IsActive && !candidate.Dead && candidate.Targetable && candidate.EntityId == target.EntityId &&
            transport!.TryBind(candidate, out var current) && current == target);
        if (enemy == null) return null;
        var mobileCast = CombatCastMovement.CanWalkDuringCast(source);
        var encounter = LocalEncounter90;
        var moving = !mobileCast && source.MoveDestination is { } destination && Vector3.DistanceSquared(source.Position, destination) > .01f &&
            !(encounter != null && source.CastMoveDeadline.HasValue && source.CastMoveBudget(game.World.Events.Elapsed) >= 1.1f);
        bool Geometry(CombatJobModelAction action)=>model.IsSelectedLeyLines(action,NpcModelActionMetadata(source,action.ActionId)) ||
            !(encounter != null && CombatNavigationActions.BlocksTargetedGapCloser(action.ActionId,
                Scenarios.Dragonsong.DragonsongPartyCombat.MeleeOrTank(source), source.Position, source.HitboxRadius,
                enemy.Position, enemy.HitboxRadius, source.MoveDestination, source.IsForcedMoving || source.MovementLocked ||
                moving || encounter.HoldsPosition(source, enemy), AiDepartureAt(source, action.ActionId), game.World.Events.Elapsed)) &&
            CombatDragonsongP1Offense.CanSubmit(action,
            NpcModelActionMetadata(source,action.ActionId),source.Position,source.HitboxRadius,
            enemy.Position,enemy.HitboxRadius,moving);
        bool FutureGcd(CombatJobModelAction action)=>enemy.IsAlive()&&enemy.Targetable&&
            enemy.Health>(game.World.Numbers?.HealthFloor(enemy.BNpcBaseId)??0)&&
            (encounter?.QuoteDamage(source, enemy) ?? Fight.QuoteOutgoingDamage(game.World,source,enemy,CombatDamageCategory.Direct))
                .State==CombatDamageAdmissionState.Allowed&&Geometry(action);
        if (encounter?.Sync.IsLevel80() == true)
            return CombatJobActionPolicy.Select80(model, target, id => NpcModelActionMetadata(source, id),
                action => held?.Invoke(action) == true || !Geometry(action), moving);
        if(p1&&UsesP1ReferenceHealer(source,model))return P1ReferenceFiller(source,model,Geometry,moving);
        var prioritizeDragon = !p1 && Fight.Of(game.World) is { Phase: "P2" or "P3" or "P6", SourceOwnsActions: true, SourceOwnsP1Support: true };
        var chosen = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => NpcModelActionMetadata(source, id), Geometry,
            action=>held?.Invoke(action)==true||p1&&Fight.Of(game.World)?.HoldsP1Axis(game.World,source,model,action)==true,
            moving,!mobileCast&&source.MoveDestination!=null,futureGcdAdmission:FutureGcd,lateStardiver:!p1,
            prioritizeThordanDragonActions:prioritizeDragon, ordinaryEncounter:encounter != null);
        return p1 && chosen != null ? SelectP1Cleave(source, enemy, model, chosen, held, Geometry) : chosen;
    }

    private CombatJobModelAction SelectP1Cleave(SimPartyNpc source, SimEnemy enemy, CombatJobModelBridge model,
        CombatJobModelAction chosen, Func<CombatJobModelAction, bool>? held, Func<CombatJobModelAction, bool> geometry)
    {
        // Compare only actions spending the same charge or proc. Barrage's three single-target hits have their own value.
        var (areaId, totalPotencyFactor) = (source.ClassJob, chosen.ActionId) switch
        {
            (25, 16507) => (7422u, 1.75m),
            (23, 110) => (117u, 2m),
            (23, 7409) when model.Resource("BARRAGE") == 0 => (16494u, 2m),
            _ => (0u, 0m),
        };
        if (areaId != 0 && model.Actions(areaId).FirstOrDefault(a => a.ActionId == areaId && a.Ready && a.ComboReady && a.CastSeconds == 0) is { } alternate &&
            alternate.DamagePotency * totalPotencyFactor > chosen.DamagePotency && held?.Invoke(alternate) != true &&
            Fight.Of(game.World)?.HoldsP1Axis(game.World, source, model, alternate) != true && geometry(alternate) &&
            NpcModelActionMetadata(source, areaId) is { CastType: 2 } area &&
            SelectEncounterAreaTargets(game.World, source, enemy, area, 0).Count >= 2) return alternate;
        return chosen;
    }

    // The player AI's counterpart of UsesDragonsongWeave (same jobs and phases).
    private bool UsesPlayerDragonsongWeave()
    {
        var fight = Fight.Of(game.World);
        return fight is { SourceOwnsActions: true } && fight.Phase != "P1" && playerModel != null &&
            playerModel.Snapshot.GetProperty("level").GetInt32() == 90 && playerModelJob is 21 or 19 or 22 or 23;
    }

    // P2-P7 used the ability-first priority (any ready oGCD before a ready GCD): in the opener and each 2-min
    // window the bots fired every buff back to back and pushed their GCDs (WAR's first GCD at 11.3s, BRD's at
    // 12.7s; P2 0-30s dealt 57% of the logged kill, game run 2026-11-14 12:03). The P1 weave policy (GCD
    // first, then only an oGCD whose original lock fits before the next GCD) is phase-neutral; P1's reference
    // healer filler and axis holds stay P1-only.
    private bool UsesDragonsongWeave(SimPartyNpc source, NpcCombatPreset preset, CombatJobModelBridge model)
    {
        var fight = Fight.Of(game.World);
        // Healers keep the old order: their planned support (P6 windows, Soil/Lustrate reservations) was tuned on it
        // (GCD-first moved SCH's P6 Broils 0.7s and Expedient + Consolation then shared one window), and their
        // offensive oGCDs are a small share of the burst gap.
        return fight is { SourceOwnsActions: true } && fight.Phase != "P1" && preset.Profile.Level == 90 &&
            model.Snapshot.GetProperty("job").GetString() is "WAR" or "PLD" or "DRG" or "BRD";
    }
}
