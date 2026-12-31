#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using AiSubmission = (bool Accepted, ushort Before, ushort After);

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    // Scoped to one submission. The native action manager and target must never survive this frame.
    private sealed unsafe class PlayerOffense(ClientCombatRuntime runtime, SimPlayer player, CombatJobModelBridge model,
        SimEnemy enemy, CombatActorToken target, Fight? fight, CastMovement movement, bool precasting, ActionManager* manager)
    {
        private readonly int level = model.Level;
        private readonly ICombatEncounter90? encounter = runtime.LocalEncounter90;
        private bool UseModel => manager == null;
        private uint Job => runtime.playerModelJob;
        private bool TwinsArea => UsesP6Area(fight, level);
        private bool ReferenceHealer => !precasting && runtime.PlayerOwnsP1Support && runtime.UsesP1ReferenceHealer(player, model);
        private bool EncounterWeave => runtime.UsesEncounterWeave(model) || runtime.UsesPlayerDragonsongWeave();
        private CombatJobModelAction? recovery;
        private SimEnemy? secondDotTarget;
        private float? positionClock;

        public AiSubmission? Submit(BattleChara* native)
        {
            var referenceHealer = ReferenceHealer;
            if (referenceHealer && fight?.LogTime(runtime.game.World) is { } clock)
                recovery = runtime.P1RecoveryBeforeImpact(player, model, runtime.ModelActionMetadata, clock, movement.Moving);
            positionClock = runtime.P1PositionClock(level);
            if (!UseModel) runtime.DiagnoseHeldPlayerAbilities(player, enemy, native, manager);
            var plan = runtime.FixedDragoonPlan(player, model);
            var selected = ChooseRotation(plan, referenceHealer);
            selected = ApplyPriorities(selected, plan);
            if (selected == null || !Ready(selected)) return runtime.HoldPlayerInput(RefusalReason(selected));
            if (runtime.IsPlayerLeyLines(selected)) return runtime.SubmitPlayerLeyLines(selected);
            var recipient = Recipient(selected)!;
            if (UseModel) return runtime.SubmitModelAiAction(selected.ActionId, recipient, selected.CastSeconds);
            if (runtime.TrySubmitFixedDragoonInput(selected, recipient, Ready, out var fixedInput)) return fixedInput;
            return SubmitNative(selected, recipient);
        }

        private CombatJobModelAction? ChooseRotation(DragoonPlanBinding? plan, bool referenceHealer)
        {
            if (precasting) return fight!.SelectOpeningSpell(runtime.game.World, player, model);
            if (runtime.BossModTrainingActive)
                return CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, model, target, runtime.ModelActionMetadata, Ready, moving: movement.Moving);
            if (plan != null)
                return runtime.SelectFixedDragoonOffense(plan, target, runtime.ModelActionMetadata, Ready, FutureGcd,
                    runtime.HoldPlayerP1Resource, player.IsMoving, PlayerMustTravel(player));
            if (referenceHealer)
                return recovery != null && Ready(recovery) ? recovery : runtime.P1ReferenceFiller(player, model, Ready, movement.Moving);
            if (runtime.PlayerOwnsP1Support)
                return CombatOffense90.Select(CombatOffense90.Profile90, model, target, runtime.ModelActionMetadata,
                    Ready, HoldOpeningAction, movement.Moving, !movement.Mobile && player.MoveDestination != null, futureGcdAdmission: FutureGcd);
            if (runtime.ContinuousDragoonFight(player, model) is { } dragoon)
                return runtime.SelectContinuousDragoonOffense(player, model, dragoon, target, runtime.ModelActionMetadata,
                    Ready, FutureGcd, player.IsMoving, PlayerMustTravel(player));
            if (runtime.LocalEncounter90?.Sync.IsLevel80() == true)
                return CombatJobActionPolicy.Select80(model, target, runtime.ModelActionMetadata, Unavailable, movement.Moving);
            if (EncounterWeave)
                return CombatOffense90.Select(CombatOffense90.Profile90, model, target, runtime.ModelActionMetadata,
                    Ready, runtime.HoldPlayerPlannedResource, movement.Moving, movement.Travel, futureGcdAdmission: FutureGcd,
                    lateStardiver: true, prioritizeDragonActions: DragonsongCombatWindows.PrioritizeDragonActions(fight),
                    ordinaryEncounter: runtime.LocalEncounter90 != null);
            return CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, runtime.ModelActionMetadata,
                Unavailable, movementRequired: movement.Travel, moving: Job == 42 && fight?.Phase == "P6" ? !movement.Stationary : null);
        }

        private bool HoldOpeningAction(CombatJobModelAction action) => runtime.HoldPlayerP1Resource(action) ||
            fight!.HoldsP1Axis(runtime.game.World, player, model, action);

        private bool Unavailable(CombatJobModelAction action) => runtime.HoldPlayerPlannedResource(action) || !Ready(action);

        private CombatJobModelAction? ApplyPriorities(CombatJobModelAction? selected, DragoonPlanBinding? plan)
        {
            if (TwinsArea && Job is 23 or 28 || runtime.LocalEncounter90 != null && Job is 19 or 23 or 25 or 28 or 34)
                selected = runtime.P6TwoTargetAction(player, enemy, model, selected, runtime.ModelActionMetadata, Unavailable);
            if (runtime.LocalEncounter90 != null)
                selected = runtime.EncounterAreaGcd(player, enemy, model, selected, runtime.ModelActionMetadata, Unavailable);
            if (!precasting && (runtime.PlayerOwnsP1Support || plan != null || EncounterWeave) && !runtime.UsesP1ReferenceHealer(player, model))
                selected = CombatWeave90.SelectUtility(model, selected, runtime.ModelActionMetadata, Ready,
                    CanReachEnemy, model.Resource("MANA") < 6000) ?? selected;
            if (!precasting && Job == 27 && level == 90 && fight is { SourceOwnsActions: true, Phase: not "P3" } &&
                movement.Stationary && model.MissingPersistentPetSpell() is { } summon && Ready(summon)) selected = summon;
            if (Job is 24 or 28 && runtime.SecondHealerDot(player, enemy, model, selected, runtime.ModelActionMetadata) is { } dot)
            {
                secondDotTarget = dot.Target;
                if (Ready(dot.Action)) selected = dot.Action;
                else secondDotTarget = null;
            }
            if (runtime.LocalEncounter90?.AssignedAbility(player, enemy) is not { } assigned) return selected;
            return model.Actions(assigned).FirstOrDefault(action => action.ActionId == assigned &&
                CombatPlannedNativeInput.IsOriginalInstantAbility(action) && Ready(action)) ?? selected;
        }

        private bool SelfCircle(CombatJobActionMetadata metadata) =>
            runtime.LocalEncounter90 != null && metadata.IsSelfCenteredCircle && (level == 90 || level == 80 && metadata.ActionId == 16539) ||
            level == 90 && DsrSelfCenteredCircle(fight, metadata);

        private SimCharacter? Recipient(CombatJobModelAction action)
        {
            var metadata = runtime.ModelActionMetadata(action.ActionId);
            if (secondDotTarget != null && action.ActionId is 16532 or 16540) return secondDotTarget;
            if (ReferenceEquals(action, recovery) && metadata is { CanTargetSelf: true, EffectRange: > 0 } &&
                action.AoeHeal && (action.CastSeconds == 0 || !movement.Moving)) return player;
            if (runtime.IsPlayerLeyLines(action)) return player;
            if (metadata == null || action.Resurrection || action.Dispel || action.VitalState || action.DeathProtection ||
                action.FriendlyLink || action.PetCommandEffectActionId != 0 || action.CastSeconds > 0 && movement.Moving) return null;
            var plannedArea = runtime.PlayerOwnsP1Support || TwinsArea && P6AreaShape(metadata);
            var dualEffect = (runtime.LocalEncounter90 != null || plannedArea) && action.DamagePotency > 0;
            if (action.HealingPotency > 0 && !dualEffect || Natives.Data.Action(action.ActionId) is { TargetArea: true }) return null;
            if (!CombatAttackTarget.IsOffensive(action, metadata))
            {
                if (metadata.CanTargetSelf) return player;
                return metadata.CanTargetHostile ? enemy : null;
            }
            if ((plannedArea || SelfCircle(metadata)) && metadata.Range == 0 && metadata.CanTargetSelf) return player;
            if (action.DamagePotency > 0 && runtime.LocalEncounter90 is { } encounter)
                return AimEncounterArea(encounter, player, enemy, metadata);
            return enemy;
        }

        private bool MovementAllows(CombatJobModelAction action)
        {
            if (action.CastSeconds > 0 && (runtime.HoldingP3JumpFacing(player, (float)action.CastSeconds) ||
                runtime.LocalEncounter90?.HoldsFacing(player, (float)action.CastSeconds) == true)) return false;
            var id = action.ActionId;
            if (runtime.HoldsP1Displacement(id, positionClock) || DsrDragoonTalonBlocked(runtime.PlayerDragonsong, level, Job, id)) return false;
            if (!CombatNavigationActions.IsTargetedGapCloser(id)) return true;
            var locked = player.IsForcedMoving || player.MovementLocked || player.HoldingAiFacing || PlayerMustTravel(player) ||
                runtime.LocalEncounter90?.HoldsPosition(player, enemy) == true;
            if (CombatNavigationActions.BlocksTargetedGapCloser(id, DragonsongPartyCombat.MeleeOrTank(player),
                player.Position, player.HitboxRadius, enemy.Position, enemy.HitboxRadius, player.MoveDestination, locked,
                runtime.AiDepartureAt(player, id), runtime.game.World.Events.Elapsed)) return false;
            return !DragonsongJumpSafety.Blocks(fight, runtime.game.World, runtime.game.ActiveScenario, level, player, enemy, id);
        }

        private bool AreaHasTargets(CombatJobModelAction action, SimCharacter recipient)
        {
            if (action.DamagePotency <= 0 || runtime.ModelActionMetadata(action.ActionId) is not { } shape) return true;
            var checkOpening = level == 90 && fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                (fight.Phase == "P1" || fight.MeteorStrategy != null);
            if (checkOpening && shape.CastType is 2 or 3 or 4 && (player.IsForcedMoving ||
                runtime.EncounterAreaTokens(player, recipient, shape, liveHostileCircle: true).Count == 0)) return false;
            if (!(TwinsArea && P6AreaShape(shape) || SelfCircle(shape))) return true;
            var targets = runtime.LocalEncounter90 != null
                ? ManualAreaTokens(runtime.game.World, runtime.transport!, model, player, recipient, shape, Core.Combat.Player.PlayerTargeting.EffectArea(shape))
                : runtime.EncounterAreaTokens(player, recipient, shape);
            return targets.Count > 0;
        }

        private bool Ready(CombatJobModelAction action)
        {
            if (!MovementAllows(action) || encounter?.HoldsAttack(player, action.ActionId) == true) return false;
            if (runtime.IsPlayerLeyLines(action)) return !UseModel && runtime.PlayerLeyLinesReady(action, out _);
            var recipient = Recipient(action);
            if (recipient == null || !AreaHasTargets(action, recipient)) return false;
            if (!UseModel) return AdmitsNativeAction(manager, recipient, RequestedAction(action), futureGcd: false);
            return runtime.playerSourceActions.ContainsKey(action.ActionId) && (recipient == player || CanReach(action, recipient));
        }

        private bool CanReachEnemy(CombatJobModelAction action) => CanReach(action, enemy);

        private bool CanReach(CombatJobModelAction action, SimCharacter recipient) =>
            CombatAttackTarget.CanSubmit(action, runtime.ModelActionMetadata(action.ActionId), player.Position, player.HitboxRadius,
                recipient.Position, recipient.HitboxRadius, movement.Moving);

        private bool FutureGcd(CombatJobModelAction action)
        {
            var world = runtime.game.World;
            if (!enemy.IsAlive() || !enemy.Targetable || enemy.Health <= (world.Numbers?.HealthFloor(enemy.BNpcBaseId) ?? 0)) return false;
            var quote = runtime.LocalEncounter90?.QuoteDamage(player, enemy) ?? Fight.QuoteOutgoingDamage(world, player, enemy, CombatDamageCategory.Direct);
            if (quote.State != CombatDamageAdmissionState.Allowed || !CanReachEnemy(action)) return false;
            return UseModel || AdmitsNativeAction(manager, enemy, action.ActionId, futureGcd: true);
        }

        private uint RequestedAction(CombatJobModelAction action)
        {
            var id = action.ActionId;
            if (UseModel || Job != 30 || level != 90 || fight is not { SourceOwnsActions: true } && runtime.LocalEncounter90 == null ||
                CombatJobNativeData.ContinuationMudraId(id) is not { } continuation || model.Resource("MUDRA") <= 0 ||
                ActionManager.Addresses.GetAdjustedActionId.Value == 0) return id;
            return manager->GetAdjustedActionId(id) == continuation ? continuation : id;
        }

        private string RefusalReason(CombatJobModelAction? selected)
        {
            if (selected == null)
            {
                var distance = System.Numerics.Vector3.Distance(player.Position, enemy.Position);
                return $"nothing selected target={enemy.EntityId:X} dist={distance:F1} moving={player.IsMoving} travel={PlayerMustTravel(player)}";
            }
            if (UseModel) return $"{selected.Key} {selected.ActionId} not admitted by player model";
            var status = manager->GetActionStatus(ActionType.Action, RequestedAction(selected), Recipient(selected)?.GameObjectId.Id ?? 0);
            return $"{selected.Key} {selected.ActionId} refused natively status={status}";
        }

        private AiSubmission SubmitNative(CombatJobModelAction selected, SimCharacter recipient)
        {
            var before = manager->LastUsedActionSequence;
            var requestId = RequestedAction(selected);
            var accepted = manager->UseAction(ActionType.Action, requestId, recipient.GameObjectId.Id);
            if (accepted && manager->LastUsedActionSequence != before)
            {
                runtime.lastPlayerAiRequest = (requestId, recipient.GameObjectId.Id, manager->LastUsedActionSequence);
                fight?.OpeningCastStarted(runtime.game.World, player, selected.ActionId, selected.CastSeconds);
            }
            return (accepted, before, manager->LastUsedActionSequence);
        }
    }
}
