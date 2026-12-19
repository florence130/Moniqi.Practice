#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private readonly Queue<(string Step, bool PreparationGcd, CombatPlannedNativeInput Input)> playerP1SupportInputs = [];
    private int playerP1SupportGeneration;
    private bool PlayerOwnsP1Support => PlayerPlanReady &&
        game.LastRun is { Ended: false } && ReferenceEquals(owner, game.LastRun) &&
        ReferenceEquals(playerModelActor, game.Player) && playerModelActor is { Dead: false, ActionsLocked: false, Proxy.Exists: true } &&
        Fight.Of(game.World) is { SourceOwnsActions: true, SourceOwnsP1Support: true } fight &&
        (fight.Phase == "P1" || fight is { Phase: "P2", P2Preparing: true });

    internal object PlayerP1SupportSnapshot => new
    {
        Selected = PlayerOwnsP1Support,
        Inputs = playerP1SupportInputs.Select(p => new { p.Step, p.PreparationGcd, p.Input.Action, p.Input.Target, p.Input.GroundPosition,
            p.Input.NativeRequestAccepted, NativeSourceSequence = p.Input.Sequence, p.Input.SourceSequence,
            State = p.Input.State.ToString(), CommandConfirmed = p.Input.State == CombatPlannedNativeState.CommandConfirmed,
            p.Input.Failure, EffectSettlement = "Reported separately by original source effect receipts" }).ToArray(),
    };

    private void UpdatePlayerP1Support()
    {
        Fight.Of(game.World)?.SetP1PlayerSupportOwner(game.World, PlayerOwnsP1Support ? playerModelActor : null);
        foreach (var (_, _, input) in playerP1SupportInputs)
        {
            input.Refresh();
            if (input.State == CombatPlannedNativeState.Uncertain) playerModelFailure ??= input.Failure;
        }
    }

    private void ClearPlayerP1Support()
    {
        playerP1SupportGeneration++;
        Fight.Of(game.World)?.SetP1PlayerSupportOwner(game.World, null);
        playerP1SupportInputs.Clear();
    }

    private bool HoldPlayerP1Resource(CombatJobModelAction action)
        => PlayerOwnsP1Support && (Fight.Of(game.World)!.HoldsP1Axis(game.World,playerModelActor!,playerModel!,action) ||
            playerModelJob == 28 && action.Key == "ENERGY_DRAIN" &&
            Fight.Of(game.World)!.P1ReservedAetherflow(game.World, playerModelActor!,playerModel) is > 0 and var reserved &&
            playerModel!.Resource("AETHERFLOW") <= reserved);

    private unsafe bool TrySubmitPlayerP1Support(out (bool Accepted, ushort Before, ushort After)? result)
    {
        result = null;
        if (!PlayerOwnsP1Support || playerModelActor is not { } player || playerModel is not { } model ||
            Fight.Of(game.World) is not { } fight || transport == null)
            return false;
        var entries = fight.PlannedP1Support(game.World, player, out var now);
        if (!CombatDragonsong90ActionPolicy.SourceCanAct(model))
        {
            foreach (var waiting in entries) waiting.Reason = "Player source model cannot act";
            return false;
        }
        var gcd = P6GcdRemaining(model);
        foreach (var entry in OrderP1Support(entries, gcd, now))
        {
            var readiness = fight.EvaluateP1Support(game.World, player, model, entry, now, out var reason);
            entry.Reason = reason;
            if (readiness == Fight.P1SupportReadiness.Skip) { fight.SkipP1Support(entry, reason); continue; }
            if (readiness != Fight.P1SupportReadiness.Ready) continue;
            if (!CanStartP1Support(fight, player, model, entry, gcd, entry.Step.Until - now))
            { entry.Reason = $"Player weave unavailable: GCD remaining={gcd:F3}, window remaining={entry.Step.Until-now:F3}"; continue; }
            var action = P1ReferenceAction(player, model, entry, ModelActionMetadata, player.IsMoving);
            if (!playerSourceActions.TryGetValue(entry.InputAction, out var sourceKey) || action?.Key != sourceKey)
            { entry.Reason = "Player original model action unavailable or source key mismatch"; continue; }
            if (action == null || CombatJobCatalog.Find(playerModelJob) is not { } job ||
                !OriginalP1ReferenceAction(action, entry.Step.ReferenceGcd >= 0) ||
                action.CastSeconds > 0 && player.IsMoving ||
                ModelActionMetadata(entry.InputAction) is not { } metadata) continue;
            var groundRule = CombatGroundEffectRules.Embedded.Placement(job.Key, entry.InputAction, 90);
            Vector3? ground = null;
            SimCharacter? recipient;
            if (groundRule != null)
            {
                if (action.Key != groundRule.PlacementKey || metadata.CastType != 7 || metadata.Range != groundRule.PlacementRange ||
                    Natives.Data.Action(entry.InputAction) is not { TargetArea: true }) continue;
                if (!fight.TryP1GroundPosition(game.World, player, groundRule, out var point, entry)) continue;
                ground = point;
                recipient = player;
            }
            else
            {
                if (!metadata.HasTargetPermissions || Natives.Data.Action(entry.InputAction) is { TargetArea: true }) continue;
                if (!fight.TryP1SupportTarget(game.World, player, entry, metadata, out recipient)) continue;
            }
            if (recipient == null || ActionActorSnapshot.Capture(player) is not { } sourceLife ||
                ActionActorSnapshot.Capture(recipient) is not { } targetLife || !transport.TryBind(recipient, out _)) continue;
            if (ModelAiInput)
            {
                var held = fight.ReserveP1Support(game.World, entry, () => targetLife.IsCurrent, recipient);
                if (held == null) continue;
                result = SubmitModelAiAction(entry.InputAction, recipient, action.CastSeconds, ground);
                var request = result is { } issued ? playerSourceInputs.GetValueOrDefault(issued.After).Sequence : null;
                fight.ResolveP1Support(game.World, held, request != null,
                    () => request != null && model.HasConfirmedPlannedInput(request),
                    () => !sourceLife.IsCurrent || !targetLife.IsCurrent || model.Faulted,
                    () => request != null && playerModelCommitted.Contains(request));
                if (request != null) return true;
                continue;
            }
            var manager = ActionManager.Instance();
            var local = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
            if (manager == null || local == null || ActionManager.Addresses.GetActionStatus.Value == 0) continue;
            var targetId = ground == null ? recipient.GameObjectId.Id : CombatPlannedNativeInput.GroundTarget;
            var run = owner;
            var context = game.World.DamageContext;
            var generation = playerP1SupportGeneration;
            var phase = fight.PhaseGeneration;
            bool Current() => generation == playerP1SupportGeneration && PlayerOwnsP1Support &&
                ReferenceEquals(owner, run) && ReferenceEquals(playerModel, model) && ReferenceEquals(Fight.Of(game.World), fight) &&
                fight.PhaseGeneration == phase && game.World.DamageContext == context && sourceLife.IsCurrent && targetLife.IsCurrent;
            bool NativeReady()
            {
                if (!Current() || game.LastRun is not { Ended: false, Paused: false } || !Natives.UserActions.Enabled ||
                    local->EntityId != sourceLife.EntityId || local->GetGameObjectId().Id != sourceLife.GameObjectId || local->DrawObject == null ||
                    PendingPlayerBattleInput(local->CastInfo.IsCasting, manager->ActionQueued, manager->AnimationLock,
                        manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed,
                        manager->AreaTargetingActionId != 0, manager->LastUsedActionSequence, manager->LastHandledActionSequence) != null ||
                    !CombatDragonsong90ActionPolicy.SourceCanAct(model) ||
                    model.Actions(entry.InputAction).FirstOrDefault(a => a.Key == sourceKey) is not { } live ||
                    !OriginalP1ReferenceAction(live, entry.Step.ReferenceGcd >= 0) ||
                    live.CastSeconds > 0 && player.IsMoving || model.Resource("MANA") < live.ManaCost ||
                    fight.EvaluateP1Support(game.World, player, model, entry, now, out _) != Fight.P1SupportReadiness.Ready ||
                    manager->GetActionStatus(ActionType.Action, entry.InputAction, targetId) != 0) return false;
                if (ground is { } point)
                    return ActionManager.Addresses.UseActionLocation.Value != 0 &&
                        CombatPlannedNativeInput.GroundInRange(new(local->Position.X, local->Position.Y, local->Position.Z), point, groundRule!.PlacementRange);
                var target = BattleCharaProxy.PtrAt(targetLife.Proxy.Slot);
                return ActionManager.Addresses.UseAction.Value != 0 && ActionManager.Addresses.CanUseActionOnTarget.Value != 0 &&
                    ActionManager.Addresses.GetActionInRangeOrLoS.Value != 0 && target != null && target->EntityId == targetLife.EntityId &&
                    target->GetGameObjectId().Id == targetLife.GameObjectId && target->DrawObject != null &&
                    ActionManager.CanUseActionOnTarget(entry.InputAction, (GameObject*)target) &&
                    ActionManager.GetActionInRangeOrLoS(entry.InputAction, (GameObject*)local, (GameObject*)target) == 0;
            }
            if (!NativeReady())
            {
                var pending = PendingPlayerBattleInput(local->CastInfo.IsCasting, manager->ActionQueued, manager->AnimationLock,
                    manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed,
                    manager->AreaTargetingActionId != 0, manager->LastUsedActionSequence, manager->LastHandledActionSequence);
                entry.Reason = $"Player native admission blocked: {pending ?? "context/action/target"}; status={manager->GetActionStatus(ActionType.Action, entry.InputAction, targetId)}";
                continue;
            }
            bool TargetCurrent() => ground != null || fight.TryP1SupportTarget(game.World, player, entry, metadata, out var current) && ReferenceEquals(current, recipient);
            var reservation = fight.ReserveP1Support(game.World, entry, TargetCurrent, recipient);
            if (reservation == null) continue;
            bool Send()
            {
                if (ground is { } point) return manager->UseActionLocation(ActionType.Action, entry.InputAction, targetId, &point);
                return manager->UseAction(ActionType.Action, entry.InputAction, targetId);
            }
            CombatPlannedSourceInput? ReadSource(ushort sequence)
            {
                if (!playerSourceInputs.TryGetValue(sequence, out var sourceInput)) return null;
                Vector3? acceptedPoint = ground != null && Natives.PlayerInput is IPlayerGroundActionReadback readback &&
                    readback.TryGetGroundAction(sequence, entry.InputAction, out var point) ? point : null;
                return new(sourceInput.Action, sourceInput.Target, sourceInput.Sequence, acceptedPoint);
            }
            var input = CombatPlannedNativeInput.Submit(entry.InputAction, targetId, ground, Current,
                () => reservation.Current() && NativeReady(), () => manager->LastUsedActionSequence, Send,
                ReadSource,
                model.HasConfirmedPlannedInput, () => model.Faulted || playerModelFailure != null);
            if (input == null)
            { fight.ResolveP1Support(game.World, reservation, false, () => false, () => !Current()); continue; }
            entry.GroundPosition = ground;
            if (playerP1SupportInputs.Count == 32) playerP1SupportInputs.Dequeue();
            playerP1SupportInputs.Enqueue((entry.Step.Key, entry.Step.PreparationGcd, input));
            fight.ResolveP1Support(game.World, reservation, input.NativeRequestAccepted && !input.Failed,
                () => input.CommandConfirmed, () => input.Failed,
                released:() => input.SourceSequence is{} sequence && playerModelCommitted.Contains(sequence));
            if (input.State == CombatPlannedNativeState.Uncertain) playerModelFailure ??= input.Failure;
            if (input.NativeRequestAccepted && input.Sequence != input.Before)
                lastPlayerAiRequest = (entry.InputAction, targetId, input.Sequence);
            result = (input.NativeRequestAccepted, input.Before, input.Sequence);
            return true;
        }
        return false;
    }
}
