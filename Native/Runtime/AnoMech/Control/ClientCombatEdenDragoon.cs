#nullable enable
using System;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private readonly PandoraGcdDiagnostic pandoraGcdDiagnostic = new();

    internal sealed class PandoraGcdDiagnostic
    {
        private CombatAutomaticInput? owner;
        private double lastElapsed;
        private double? due;
        private bool reported;

        internal double? Observe(CombatAutomaticInput inputs, double? elapsed, double? remaining, bool gcdAccepted)
        {
            if (elapsed == null || owner != inputs || elapsed < lastElapsed || gcdAccepted)
            {
                owner = elapsed == null ? null : inputs;
                due = null;
                reported = false;
            }
            if (elapsed is not { } now) return null;
            lastElapsed = now;
            if (gcdAccepted || reported) return null;

            // Freeze the first observed recovery. Weaves and later recast changes must not move the deadline.
            if (due == null && remaining is > 0 && double.IsFinite(remaining.Value)) due = now + remaining.Value;
            if (due is not { } expected || now <= expected + .100) return null;
            reported = true;
            return now - expected;
        }
    }

    // After Raiden there is a full combo before the next Focus gain. Only start High Jump
    // ahead of Wyrmwind when the next GCD's weave is clear of the two 60s cooldowns.
    internal static uint PandoraFocusWeave(FruDragoonPlayer.AttackWindow window, uint combo, double remaining,
        double? jumpRemaining, bool mirageReady, bool canJump, double? lanceRemaining, double? geirRemaining)
    {
        if (!window.Pandora || !double.IsPositiveInfinity(window.SecondsLeft) || combo != 16479 ||
            !window.CanWeave(25773, remaining)) return 25773;

        // In field pulls the next key followed a late Wyrmwind 1.1-1.4s later.
        // Use the short follow-up in that slot and spend Focus after the next weaponskill.
        if (mirageReady && jumpRemaining > 28 && remaining < 1.35) return 7399;
        return !mirageReady && canJump && jumpRemaining == 0 && remaining >= 1.7 &&
            lanceRemaining > remaining + 2.5 && geirRemaining > remaining + 2.5 ? 16478u : 25773u;
    }

    private unsafe void TickEdenDragoon(FruPartyCombat eden)
    {
        if (game.Player is not { Proxy: { Exists: true } } player || game.LastRun is not { Ended: false, Paused: false } ||
            Plugin.ObjectTable.LocalPlayer is not { } local || local.EntityId != player.EntityId || !FruDragoonPlayer.Supports(local.ClassJob.RowId, local.Level)) return;
        var manager = ActionManager.Instance();
        if (manager == null) return;
        var casting = player.Casting.IsBusy;
        bool queued = manager->ActionQueued;
        var animationLock = manager->AnimationLock;
        var timedCast = manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed;
        var ground = manager->AreaTargetingActionId != 0;
        var ready = !player.ResurrectionActionLocked && CombatAutomaticInput.ControlsReady(casting, queued, animationLock, timedCast, ground);
        var sequenceEqual = manager->LastUsedActionSequence == manager->LastHandledActionSequence;
        bool decision = false, attempted = false, gcdAccepted = false;
        var pandoraElapsed = eden.DragoonPandoraElapsed;
        var acceptedBefore = eden.DragoonInputs.Accepted;
        eden.DragoonInputs.Tick(game.Events.Elapsed, ready && sequenceEqual, () =>
        {
            decision = true;
            if (eden.MedicineLocksDragoon) return null;
            if (eden.PreparingCountdown && eden.TryDragoonMedicine(player)) return null;
            if (eden.DragoonTarget(player) is not { } target) return null;
            var distance = FruDragoonPlayer.DistanceToHitbox(player, target);
            if (player.HoldingAiFacing) return null;
            bool Has(ushort status) => player.FindStatus(status, player.GameObjectId) is { IsActive: true };
            var combo = manager->Combo.Timer > 0 ? manager->Combo.Action : 0;
            var melee = FruDragoonPlayer.Weaponskill(combo, Has(1863),
                target.FindStatus(2719, player.GameObjectId)?.RemainingTime ?? 0);
            var gcd = FruDragoonPlayer.ReachableWeaponskill(distance, melee);
            if (gcd == 0) return null;
            bool travelling = PlayerMustTravel(player);
            if (gcd == 90 && pandoraElapsed is < .9 && travelling && !player.IsForcedMoving &&
                player.MoveDestination is { } destination && FruDragoonPlayer.WaitForPandoraMelee(pandoraElapsed, distance,
                    System.Numerics.Vector3.Distance(destination, target.Position) - player.HitboxRadius - target.HitboxRadius))
                return null;
            bool mechanic = FruPositioning.MechanicOwnsMovement(player);
            (bool Accepted, ushort Before, ushort After)? Submit(uint id, bool self = false)
            {
                // Steering can turn a ready attack away between frames. Keep the native target and range gates.
                if (!self && travelling && !mechanic && target.Proxy is { Exists: true } proxy &&
                    ActionManager.Addresses.AutoFaceTargetPosition.Value != 0 && ActionManager.Addresses.GetActionStatus.Value != 0 &&
                    manager->GetActionStatus(ActionType.Action, id, target.GameObjectId.Id) == 0)
                {
                    var position = proxy.Position;
                    manager->AutoFaceTargetPosition(&position);
                }
                return SubmitPlayerPartyAbility(id, player, self ? player : target);
            }

            // Avoid repeated facing and range work during a known Pandora recast. The native gate
            // still owns admission, including on every retry at the GCD boundary.
            var recastLeft = pandoraElapsed != null ? ReadPlayerGcdRemaining(75) : null;
            if (recastLeft is not > .02)
            {
                attempted = true;
                if (Submit(gcd) is { } press)
                {
                    gcdAccepted = press.Accepted && press.Before != press.After;
                    return press;
                }
            }
            var remaining = recastLeft ?? ReadPlayerGcdRemaining(75) ??
                (manager->GetRecastTime(ActionType.Action, gcd) - manager->GetRecastTimeElapsed(ActionType.Action, gcd));
            if (!double.IsFinite(remaining) || remaining < .7) return null;

            var window = eden.DragoonWindow(target);
            bool finish = window.Plan == FruDragoonPlayer.BurstPlan.Finish;
            (bool Accepted, ushort Before, ushort After)? Use(uint id, bool self = false) =>
                window.CanWeave(id, remaining) ? Submit(id, self) : null;
            (bool Accepted, ushort Before, ushort After)? Planned(uint id, double recast, double duration, bool self = false)
            {
                if (!window.CanWeave(id, remaining) || ReadPlayerGcdRemaining(id) is > .05 ||
                    !finish && !eden.PlayerBurstWindowOpen(id, recast, duration, .8)) return null;
                var result = Submit(id, self);
                if (result is { Accepted: true } accepted && accepted.Before != accepted.After) eden.PlayerBurstInputAccepted(id);
                return result;
            }
            bool CanJump(string key) => distance <= 3 && !travelling && !mechanic && !eden.HoldDragoonDive(key) &&
                !CombatNavigationActions.DragoonJumpCrossesDeparture(key, player.PlannedDepartureAt, game.Events.Elapsed);
            var gauge = JobGaugeManager.Instance();
            bool hasGauge = gauge != null && gauge->ClassJobId == 22;
            // Both actions expire with Life. Stardiver needs a full first weave to leave room for Starcross.
            if (Has(3846) && Use(36956) is { } cross) return cross;
            if (hasGauge && gauge->Dragoon.LotdTimer > 0 && CanJump("STARDIVER") && Use(16480) is { } star) return star;
            bool focusReady = hasGauge && distance <= 15 && gauge->Dragoon.FirstmindsFocusCount >= 2;
            bool lastFocus = focusReady && window.LastWyrmwindSlot(remaining);
            if (lastFocus && Use(25773) is { } finalWind) return finalWind;
            if (window.CanDose(remaining) && eden.TryDragoonMedicine(player, finish)) return null;
            if (Has(2720) || finish && target.Casting.ActionId is 40128 or 40224)
            {
                if (Planned(85, 60, 20, true) is { } lance) return lance;
                if (Planned(3557, 120, 20, true) is { } litany) return litany;
                if (hasGauge && distance <= 15 && Planned(3555, 60, 20) is { } geirskogul) return geirskogul;
            }
            if (distance <= 3 && gcd is 25771 or 36952 && !Has(116) && Use(83, true) is { } surge) return surge;
            if (Has(3844) && distance <= 15 && Use(7400) is { } nastrond) return nastrond;
            if (CanJump("DRAGONFIRE_DIVE") && Planned(96, 120, 0) is { } dive) return dive;
            if (Has(3845) && Use(36953) is { } rise) return rise;
            bool jumpFirst = false;
            if (focusReady && !lastFocus && window.Pandora && combo == 16479 &&
                gauge->Dragoon.LotdTimer == 0 && !Has(1864))
            {
                uint first = PandoraFocusWeave(window, combo, remaining, ReadPlayerGcdRemaining(16478),
                    Has(1243), CanJump("HIGH_JUMP"), ReadPlayerGcdRemaining(85), ReadPlayerGcdRemaining(3555));
                if (first == 7399) return Use(7399);
                jumpFirst = first == 16478;
                if (jumpFirst && Use(16478) is { } earlyJump) return earlyJump;
            }
            // A refused jump leaves the original Wyrmwind attempt on this same frame.
            if (focusReady && !lastFocus && Use(25773) is { } focus) return focus;
            if (Has(1243) && Use(7399) is { } mirage) return mirage;
            if (!jumpFirst && CanJump("HIGH_JUMP") && Use(16478) is { } jump) return jump;
            return null;
        });
        var unchanged = acceptedBefore == eden.DragoonInputs.Accepted;
        var checkRecovery = unchanged && eden.DragoonTarget(player) != null;
        var gcdLeft = checkRecovery || (pandoraElapsed != null && !gcdAccepted) ? ReadPlayerGcdRemaining(75) : null;
        // Native swings tick before the next controller frame. Only yield to a real, imminent GCD.
        eden.PandoraSwing.Observe(eden.DragoonSwingElapsed, gcdLeft, checkRecovery && ready && sequenceEqual &&
            !player.HoldingAiFacing && !eden.MedicineLocksDragoon && eden.DragoonInputs.Failure == null);
        if (checkRecovery)
            eden.DragoonInputs.ObserveRecovery(game.Events.Elapsed,
                FruDragoonPlayer.RecoveryCheck(pandoraElapsed != null, gcdLeft));

        // Observe even when controls or sequence acknowledgement prevented a decision this frame.
        if (pandoraGcdDiagnostic.Observe(eden.DragoonInputs, pandoraElapsed, gcdLeft, gcdAccepted) is { } late)
        {
            var hasTarget = unchanged ? checkRecovery : eden.DragoonTarget(player) != null;
            Core.DiagnosticLog.Info($"[EdenDragoonGcdLate] p5={pandoraElapsed:F3} late={late:F3} ready={ready} " +
                $"casting={casting} queue={queued} animationLock={animationLock:F3} timedCast={timedCast} ground={ground} " +
                $"sequenceEqual={sequenceEqual} hasTarget={hasTarget} gcdRemaining={gcdLeft?.ToString("F3") ?? "unknown"} " +
                $"moving={player.IsMoving} travel={PlayerMustTravel(player)} facingHeld={player.HoldingAiFacing} " +
                $"actionsLocked={player.ActionsLocked} medicineLock={eden.MedicineLocksDragoon} decision={decision} " +
                $"attempted={attempted} failed={eden.DragoonInputs.Failure != null}");
        }
    }
}
