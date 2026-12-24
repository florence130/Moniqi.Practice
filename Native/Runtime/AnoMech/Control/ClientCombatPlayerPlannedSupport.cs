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
    private readonly Queue<(string Step, bool PreparationGcd, CombatPlannedNativeInput Input)> playerPlannedSupportInputs = [];
    private int playerPlannedSupportGeneration;
    private bool PlayerOwnsP6Support => PlayerPlanReady &&
        game.LastRun is { Ended: false } && ReferenceEquals(owner, game.LastRun) &&
        ReferenceEquals(playerModelActor, game.Player) && playerModelActor is { Dead: false, ActionsLocked: false, Proxy.Exists: true } &&
        Fight.Of(game.World) is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true };

    internal object PlayerPlannedSupportSnapshot => new
    {
        Selected = PlayerOwnsP6Support,
        Inputs = playerPlannedSupportInputs.Select(p => new { p.Step, p.PreparationGcd, p.Input.Action, p.Input.Target, p.Input.GroundPosition,
            p.Input.NativeRequestAccepted, NativeSourceSequence = p.Input.Sequence, p.Input.SourceSequence,
            State = p.Input.State.ToString(), CommandConfirmed = p.Input.State == CombatPlannedNativeState.CommandConfirmed,
            p.Input.Failure, EffectSettlement = "Reported separately by original source effect receipts" }).ToArray(),
    };

    private void UpdatePlayerPlannedSupport()
    {
        Fight.Of(game.World)?.SetP6PlayerSupportOwner(game.World, PlayerOwnsP6Support ? playerModelActor : null);
        foreach (var (_, _, input) in playerPlannedSupportInputs)
        {
            input.Refresh();
            if (input.State == CombatPlannedNativeState.Uncertain) playerModelFailure ??= input.Failure;
        }
    }

    private void ClearPlayerPlannedSupport()
    {
        playerPlannedSupportGeneration++;
        Fight.Of(game.World)?.SetP6PlayerSupportOwner(game.World, null);
        playerPlannedSupportInputs.Clear();
    }

    // P2-P7: also the party's fixed cooldown plan for the player's seat (DragonsongFight.PartyPlan).
    private bool HoldPlayerPlannedResource(CombatJobModelAction action)
        => LocalEncounter90?.NextBurstIn != null && playerModel != null && CombatRaidBurstPlanner.ReserveForReturn(action, playerModel) ||
            playerModelJob == 28 && playerModelActor != null && playerModel != null && LocalEncounter90 != null &&
            HoldScholarFlow(playerModelActor, playerModel, action) ||
            LocalEncounter90 != null && playerModel?.BossModWindow is { DowntimeIn: <= 15 } &&
            ShortLivedDot(action, playerModelActor?.IsMoving == true) ||
            playerModelActor != null && Fight.Of(game.World)?.PartyPlanHolds(game.World, playerModelActor, (byte)playerModelJob, action, playerModel!) == true ||
            PlayerOwnsP6Support && playerModelJob == 28 && action.Key == "ENERGY_DRAIN" &&
            Fight.Of(game.World)!.P6ReservedAetherflow(game.World, playerModelActor!, playerModel) is > 0 and var reserved &&
            playerModel!.Resource("AETHERFLOW") <= reserved ||
            PlayerAiEnabled && PlayerDragonsong && playerModelJob == 28 && action.Key == "ENERGY_DRAIN" &&
            Fight.Of(game.World) is { } soilFight && soilFight.SoilReserved(game.World) &&
            playerModel!.Resource("AETHERFLOW") <= (soilFight is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true }
                ? P7ReservedSoilStacks(soilFight, game.World, playerModel) : 1);

    private unsafe bool TrySubmitPlayerPlannedSupport(out (bool Accepted, ushort Before, ushort After)? result)
    {
        result = null;
        if (!PlayerOwnsP6Support || playerModelActor is not { } player || playerModel is not { } model ||
            Fight.Of(game.World) is not { } fight || !CombatDragonsong90ActionPolicy.SourceCanAct(model) || transport == null)
            return false;
        var entries = fight.PlannedP6Support(game.World, player, out var now);
        foreach (var entry in entries)
        {
            var readiness = fight.EvaluateP6Support(game.World, player, model, entry, now, out var reason);
            if (readiness == Fight.P6SupportReadiness.Skip) { fight.SkipP6Support(entry, reason); continue; }
            if (readiness != Fight.P6SupportReadiness.Ready) continue;
            var gcd = P6GcdRemaining(model);
            if (!entry.Step.PreparationGcd && !CanSubmitP6Support(fight, entry, gcd, now) ||
                !playerSourceActions.TryGetValue(entry.Action, out var sourceKey)) continue;
            var action = model.Actions(entry.Action).FirstOrDefault(a => a.Key == sourceKey);
            if (action == null || CombatJobCatalog.Find(playerModelJob) is not { } job ||
                !CombatPlannedNativeInput.IsPlannedAction(action, job.Key, entry.Step.PreparationGcd) ||
                entry.Step.PreparationGcd && (now + action.CastSeconds > entry.Step.Until || action.CastSeconds > 0 && player.IsMoving) ||
                ModelActionMetadata(entry.Action) is not { } metadata) continue;
            var groundRule = CombatGroundEffectRules.Embedded.Placement(job.Key, entry.Action, 90);
            Vector3? ground = null;
            SimCharacter? recipient;
            if (groundRule != null)
            {
                if (action.Key != groundRule.PlacementKey || metadata.CastType != 7 || metadata.Range != groundRule.PlacementRange ||
                    Natives.Data.Action(entry.Action) is not { TargetArea: true }) continue;
                if (!fight.TryP6GroundPosition(game.World, player, groundRule, out var point)) continue;
                ground = point;
                recipient = player;
            }
            else
            {
                if (!metadata.HasTargetPermissions || Natives.Data.Action(entry.Action) is { TargetArea: true }) continue;
                if (!fight.TryP6SupportTarget(game.World, player, entry, metadata, out recipient)) continue;
            }
            if (recipient == null || ActionActorSnapshot.Capture(player) is not { } sourceLife ||
                ActionActorSnapshot.Capture(recipient) is not { } targetLife || !transport.TryBind(recipient, out _)) continue;
            if (ModelAiInput)
            {
                var held = fight.ReserveP6Support(game.World, entry, entry.Step.PreparationGcd ? 0 : Math.Max(0, .7 - gcd),
                    () => targetLife.IsCurrent);
                if (held == null) continue;
                result = SubmitModelAiAction(entry.Action, recipient, action.CastSeconds, ground);
                var request = result is { } issued ? playerSourceInputs.GetValueOrDefault(issued.After).Sequence : null;
                fight.ResolveP6Support(game.World, held, request != null,
                    () => request != null && model.HasConfirmedPlannedInput(request),
                    () => !sourceLife.IsCurrent || !targetLife.IsCurrent || model.Faulted);
                if (request != null) return true;
                continue;
            }
            var manager = ActionManager.Instance();
            var local = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
            if (manager == null || local == null || ActionManager.Addresses.GetActionStatus.Value == 0) continue;
            var targetId = ground == null ? recipient.GameObjectId.Id : CombatPlannedNativeInput.GroundTarget;
            var run = owner;
            var context = game.World.DamageContext;
            var generation = playerPlannedSupportGeneration;
            var phase = fight.PhaseGeneration;
            bool Current() => generation == playerPlannedSupportGeneration && PlayerOwnsP6Support &&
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
                    model.Actions(entry.Action).FirstOrDefault(a => a.Key == sourceKey) is not { } live ||
                    !CombatPlannedNativeInput.IsPlannedAction(live, job.Key, entry.Step.PreparationGcd) ||
                    live.CastSeconds > 0 && player.IsMoving || model.Resource("MANA") < live.ManaCost ||
                    fight.EvaluateP6Support(game.World, player, model, entry, now, out _) != Fight.P6SupportReadiness.Ready ||
                    manager->GetActionStatus(ActionType.Action, entry.Action, targetId) != 0) return false;
                if (ground is { } point)
                    return ActionManager.Addresses.UseActionLocation.Value != 0 &&
                        CombatPlannedNativeInput.GroundInRange(new(local->Position.X, local->Position.Y, local->Position.Z), point, groundRule!.PlacementRange);
                var target = BattleCharaProxy.PtrAt(targetLife.Proxy.Slot);
                return ActionManager.Addresses.UseAction.Value != 0 && ActionManager.Addresses.CanUseActionOnTarget.Value != 0 &&
                    ActionManager.Addresses.GetActionInRangeOrLoS.Value != 0 && target != null && target->EntityId == targetLife.EntityId &&
                    target->GetGameObjectId().Id == targetLife.GameObjectId && target->DrawObject != null &&
                    ActionManager.CanUseActionOnTarget(entry.Action, (GameObject*)target) &&
                    ActionManager.GetActionInRangeOrLoS(entry.Action, (GameObject*)local, (GameObject*)target) == 0;
            }
            if (!NativeReady()) continue;
            bool TargetCurrent() => ground != null || fight.TryP6SupportTarget(game.World, player, entry, metadata, out var current) && ReferenceEquals(current, recipient);
            var reservation = fight.ReserveP6Support(game.World, entry, entry.Step.PreparationGcd ? 0 : Math.Max(0, .7 - gcd), TargetCurrent);
            if (reservation == null) continue;
            bool Send()
            {
                if (ground is { } point) return manager->UseActionLocation(ActionType.Action, entry.Action, targetId, &point);
                return manager->UseAction(ActionType.Action, entry.Action, targetId);
            }
            CombatPlannedSourceInput? ReadSource(ushort sequence)
            {
                if (!playerSourceInputs.TryGetValue(sequence, out var sourceInput)) return null;
                Vector3? acceptedPoint = ground != null && Natives.PlayerInput is IPlayerGroundActionReadback readback &&
                    readback.TryGetGroundAction(sequence, entry.Action, out var point) ? point : null;
                return new(sourceInput.Action, sourceInput.Target, sourceInput.Sequence, acceptedPoint);
            }
            var input = CombatPlannedNativeInput.Submit(entry.Action, targetId, ground, Current,
                () => reservation.Current() && NativeReady(), () => manager->LastUsedActionSequence, Send,
                ReadSource,
                model.HasConfirmedPlannedInput, () => model.Faulted || playerModelFailure != null);
            if (input == null)
            { fight.ResolveP6Support(game.World, reservation, false, () => false, () => !Current()); continue; }
            if (entry.Step.Key == "whm-temperance")
                entry.MitigationCoverage = (until, ids) => input.SourceSequence is { } sequence && model.HasDsrTemperanceCoverage(sequence, until, ids);
            entry.GroundPosition = ground;
            if (playerPlannedSupportInputs.Count == 32) playerPlannedSupportInputs.Dequeue();
            playerPlannedSupportInputs.Enqueue((entry.Step.Key, entry.Step.PreparationGcd, input));
            fight.ResolveP6Support(game.World, reservation, input.NativeRequestAccepted && !input.Failed,
                () => input.CommandConfirmed, () => input.Failed);
            if (input.State == CombatPlannedNativeState.Uncertain) playerModelFailure ??= input.Failure;
            if (input.NativeRequestAccepted && input.Sequence != input.Before)
                lastPlayerAiRequest = (entry.Action, targetId, input.Sequence);
            result = (input.NativeRequestAccepted, input.Before, input.Sequence);
            return true;
        }
        return false;
    }
}
