#nullable enable
using System;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private unsafe void TickEdenDragoon(FruPartyCombat eden)
    {
        if (game.Player is not { Proxy: { Exists: true } } player || game.LastRun is not { Ended: false, Paused: false } ||
            Plugin.ObjectTable.LocalPlayer is not { } local || local.EntityId != player.EntityId || !FruDragoonPlayer.Supports(local.ClassJob.RowId, local.Level)) return;
        var manager = ActionManager.Instance();
        if (manager == null) return;
        var ready = CombatAutomaticInput.ControlsReady(player.Casting.IsBusy, manager->ActionQueued, manager->AnimationLock,
            manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed, manager->AreaTargetingActionId != 0);
        var acceptedBefore = eden.DragoonInputs.Accepted;
        eden.DragoonInputs.Tick(game.Events.Elapsed, ready && manager->LastUsedActionSequence == manager->LastHandledActionSequence, () =>
        {
            if (eden.MedicineLocksDragoon || eden.DragoonTarget(player) is not { } target) return null;
            var distance = FruDragoonPlayer.DistanceToHitbox(player, target);
            bool Has(ushort status) => player.FindStatus(status, player.GameObjectId) is { IsActive: true };
            var combo = manager->Combo.Timer > 0 ? manager->Combo.Action : 0;
            var gcd = FruDragoonPlayer.Weaponskill(combo, Has(1863),
                target.FindStatus(2719, player.GameObjectId)?.RemainingTime ?? 0);
            // The ordinary action status and range checks in SubmitPlayerPartyAbility are authoritative.
            // The timer length alone cannot establish whether a new weaponskill is available.
            if (distance <= 3 && SubmitPlayerPartyAbility(gcd, player, target) is { } press) return press;
            var remaining = manager->GetRecastTime(ActionType.Action, gcd) - manager->GetRecastTimeElapsed(ActionType.Action, gcd);
            if (!float.IsFinite(remaining)) return null;
            if (distance > 15) return null;

            if (remaining < .7f) return null;
            (bool Accepted, ushort Before, ushort After)? Use(uint id, bool self = false) => SubmitPlayerPartyAbility(id, player, self ? player : target);
            (bool Accepted, ushort Before, ushort After)? Planned(uint id, double recast, double duration, bool self = false)
            {
                if (ReadPlayerGcdRemaining(id) is > .05 || !eden.PlayerBurstWindowOpen(id, recast, duration, .8)) return null;
                var result = Use(id, self);
                if (result is { Accepted: true } accepted && accepted.Before != accepted.After) eden.PlayerBurstInputAccepted(id);
                return result;
            }
            if (remaining >= 1.1f && eden.TryDragoonMedicine(player)) return null;
            if (Has(2720))
            {
                if (Planned(85, 60, 20, true) is { } lance) return lance;
                if (Planned(3557, 120, 20, true) is { } litany) return litany;
            }
            // The CN openers use High Jump before the raid buffs and keep Dragonfire Dive
            // and its follow-up inside them. Only spend a movement lock while stationary.
            bool CanJump(string key) => distance <= 3 && remaining >= .9f && !PlayerMustTravel(player) &&
                !CombatNavigationActions.DragoonJumpCrossesDeparture(key, player.PlannedDepartureAt, game.Events.Elapsed);
            if (CanJump("HIGH_JUMP") && Use(16478) is { } jump) return jump;
            if (gcd is 25771 or 36952 && !Has(116) && Use(83, true) is { } surge) return surge;
            var gauge = JobGaugeManager.Instance();
            if (gauge == null || gauge->ClassJobId != 22) return null;
            if (Has(2720) && Planned(3555, 60, 20) is { } geirskogul) return geirskogul;
            if (CanJump("DRAGONFIRE_DIVE") && Planned(96, 120, 0) is { } dive) return dive;
            if (CanJump("STARDIVER") && remaining >= 1.6f && gauge->Dragoon.LotdTimer > 0 && Use(16480) is { } star) return star;
            if (Has(3846) && Use(36956) is { } cross) return cross;
            if (Has(3845) && Use(36953) is { } rise) return rise;
            if (Has(3844) && Use(7400) is { } nastrond) return nastrond;
            if (Has(1243) && Use(7399) is { } mirage) return mirage;
            if (gauge->Dragoon.FirstmindsFocusCount >= 2 && Use(25773) is { } focus) return focus;
            return null;
        });
        if (acceptedBefore == eden.DragoonInputs.Accepted && eden.DragoonTarget(player) != null)
            eden.DragoonInputs.ObserveRecovery(game.Events.Elapsed, ReadPlayerGcdRemaining(75));
    }
}
