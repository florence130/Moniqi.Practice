#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using AiSubmission = (bool Accepted, ushort Before, ushort After);

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private readonly record struct CastMovement(bool Mobile, bool Moving, bool Travel)
    {
        public bool Stationary => !Moving && !Travel;
    }

    private CastMovement PlayerCastMovement(SimPlayer player)
    {
        var mobile = CombatCastMovement.CanWalkDuringCast(player);
        return new(mobile, !mobile && player.IsMoving, !mobile && PlayerMustTravel(player));
    }

    private AiSubmission? HoldPlayerInput(string reason)
    {
        playerAiGate = reason;
        return null;
    }

    private unsafe AiSubmission? SubmitPlayerAiInput()
    {
        playerAiGate = null;
        if (LocalEncounter90?.CombatComplete == true) return HoldPlayerInput("encounter complete");
        if (playerModelActor is { } local && LocalEncounter90?.RequiresStillness(local) == true)
            return HoldPlayerInput("stillness");
        if (IsP1Preparing)
        {
            if (SubmitPlayerDancePartner() is { } partner) return partner;
            TrySubmitPlayerP1Preparation(out var preparation);
            return preparation;
        }

        var fight = Fight.Of(game.World);
        var precasting = fight?.OpeningPrecast == true;
        if (precasting && CombatCountdown.Level90(playerModelJob) == 0) return null;
        if (playerModelActor is { } actor && TryRespectPlayerFacing(actor, out var facing)) return facing;
        if (!precasting && TrySubmitPriorityInput(fight, out var priority)) return priority;

        playerAiGate = "planned support";
        if (playerModelActor is not { } player || playerModel is not { } model || transport == null)
            return HoldPlayerInput("no player model");
        if (!precasting && SubmitEncounterAid(fight, player, model) is { } aid) return aid;
        if (game.World.Party.AutoStop.Holding(game.World)) return HoldPlayerInput("waiting for final burn");

        var movement = PlayerCastMovement(player);
        if (movement.Stationary && SubmitCheckpointPet(fight, player, model) is { } pet) return pet;
        var useModel = ModelAiInput;
        var selectedId = LocalEncounter90 != null && !useModel ? Plugin.TargetManager.Target?.GameObjectId : null;
        var enemy = PlayerAttackTarget(player, model, selectedId);
        if (!precasting && playerModelJob == 24 && SubmitWhiteMageSetup(player, model, enemy) is { } setup) return setup;
        if (enemy == null) return precasting ? HoldPlayerInput("no target") : SubmitPlayerDowntime(player, model, movement);
        if (!transport.TryBind(enemy, out var target)) return HoldPlayerInput("target unbound");
        if (selectedId.HasValue && selectedId != enemy.GameObjectId.Id && LocalEncounter90?.AssignedTarget(player) == enemy)
            selectedId = null;
        if (!TryBindPlayerInput(enemy, selectedId, useModel, out var manager, out var native)) return null;

        PreparePlayerWindow(fight, player, model, target!, movement);
        if (!precasting)
        {
            if (SubmitPlayerCard(player, model) is { } card) return card;
            if (TryUseEncounterMedicine(model, playerModelJob) || TryUseDsrBurstMedicine(model, playerModelJob)) return null;
        }
        if (TrySubmitPlayerDragoonReturn(enemy) is { } reposition) return reposition;
        if (!useModel) FacePlayerTarget(manager, native);
        return new PlayerOffense(this, player, model, enemy, target!, fight, movement, precasting, manager).Submit(native);
    }

    // An intentional hold consumes this frame even when there is no submission to report.
    private bool TryRespectPlayerFacing(SimPlayer player, out AiSubmission? input)
    {
        input = null;
        if (HoldingP3JumpFacing(player))
        {
            playerAiGate = "directional jump facing";
            return true;
        }
        if (LocalEncounter90 is not { } encounter ||
            !(player.HoldingAiFacing || encounter.HoldsFacing(player, Core.EnemyActions.CastSpec.ActionEffectOffset)))
            return false;

        // Even rejected hostile input can turn the actor. Self resistance is safe while facing out.
        if (playerModel is { RoleResistanceEnabled: true } model && CombatJobCatalog.Find(playerModelJob) is { } job &&
            CombatRoleResistance.For(job.Key, model.BaseNumericProfile.Level) is { } rule &&
            encounter.SupportFor(player).Any(request => request.Action == rule.ActionId && request.Recipient == null) &&
            model.Actions(rule.ActionId).Any(skill => skill.Ready && skill.ComboReady && skill.CastSeconds == 0))
            input = SubmitPlayerPartyAbility(rule.ActionId, player, player);
        else
            playerAiGate = "mechanic facing";
        return true;
    }

    private bool TrySubmitPriorityInput(Fight? fight, out AiSubmission? input)
    {
        input = SubmitObservedP1Interrupt();
        if (input != null || TrySubmitPlayerKnockbackResistance(out input) || TrySubmitPlayerRaise(fight, out input))
            return true;

        // A seat delegated mid-pull may have missed the preparatory summon.
        if (PlayerDragonsong && playerModelJob is 27 or 28 && playerModelActor is { IsForcedMoving: false } player &&
            playerModel is { } model && (CombatCastMovement.CanWalkDuringCast(player) || !player.IsMoving && !PlayerMustTravel(player)) &&
            SubmitMissingPet(player, model) is { } restored)
        {
            input = restored;
            return true;
        }
        if (TrySubmitPlayerP1Support(out input) || TrySubmitPlayerPlannedSupport(out input) || TrySubmitPlayerLimitBreak(out input))
            return true;
        if (fight is { Phase: not "P1", P2Preparing: false, SourceOwnsActions: true })
            input = SubmitAssignedPartyMove(fight);
        input ??= SubmitPlayerDancePartner();
        return input != null;
    }

    private bool TrySubmitPlayerRaise(Fight? fight, out AiSubmission? input)
    {
        input = null;
        if (LocalEncounter90 == null && !RoomCombatPeer && fight is not { SourceOwnsActions: true, P2Preparing: false }) return false;
        if (playerModelActor is not { } player || playerModel is not { } model ||
            Scenarios.PartyHealerRaise.RaiseId(playerModelJob) == 0 || !game.World.Party.AllMembers().Any(member => member.Dead))
            return false;

        // Once the instant raise is reserved, no other spell may consume it.
        if (CombatHealerJobs.Find(playerModelJob) != null && !playerRescue.Reserved(game.World, player))
        {
            input = SubmitPlayerRecovery(player, model, beforeRaise: true);
            if (input != null) return true;
        }
        if (playerRescue.Select(game.World, player, model, ModelActionMetadata) is { } rescue &&
            HasPlayerAction(rescue.Action) && SubmitPlayerPartyAbility(rescue.Action.ActionId, player, rescue.Target) is { } response)
        {
            if (response.Accepted) playerRescue.Submitted(game.World, player, rescue.Action, rescue.Target);
            input = response;
            return true;
        }
        if (!playerRescue.Reserved(game.World, player)) return false;
        playerAiGate = "reserved instant raise";
        return true;
    }

    private bool HasPlayerAction(CombatJobModelAction action) =>
        playerSourceActions.TryGetValue(action.ActionId, out var key) && key == action.Key;

    private AiSubmission? SubmitEncounterAid(Fight? fight, SimPlayer player, CombatJobModelBridge model)
    {
        if ((LocalEncounter90 != null || fight is { SourceOwnsActions: true } && CombatHealerJobs.Find(playerModelJob) != null) &&
            SubmitPlayerEncounterSupport(player, model) is { } support) return support;
        if (playerModelJob != 33 || AstrologianEyeHeal(player, model, ModelActionMetadata) is not { } heal || !HasPlayerAction(heal.Action))
            return null;
        return SubmitPlayerPartyAbility(heal.Action.ActionId, player, heal.Target);
    }

    private AiSubmission? SubmitMissingPet(SimPlayer player, CombatJobModelBridge model) =>
        PrepareEncounterPet(player, model) is { } spell ? SubmitPlayerPartyAbility(spell.ActionId, player, player) : null;

    private AiSubmission? SubmitCheckpointPet(Fight? fight, SimPlayer player, CombatJobModelBridge model)
    {
        if (LocalEncounter90 != null && SubmitMissingPet(player, model) is { } pet) return pet;
        if (playerModelJob != 27 || CheckpointCarbuncle(fight, playerModelJob, model) is not { ActionId: 25798 } summon ||
            HoldingP3JumpFacing(player, (float)summon.CastSeconds)) return null;
        return SubmitPlayerPartyAbility(summon.ActionId, player, player);
    }

    private SimEnemy? PlayerAttackTarget(SimPlayer player, CombatJobModelBridge model, ulong? selectedId)
    {
        if (LocalEncounter90 is { } encounter) return EncounterAutoTarget(encounter, player, selectedId);
        if (BossModTrainingActive) return BossModTrainingTarget();
        return DragonsongPartyCombat.Target(game.World, player, CombatJobActionPolicy.RequiresMeleeTarget(model));
    }

    private AiSubmission? SubmitWhiteMageSetup(SimPlayer player, CombatJobModelBridge model, SimEnemy? enemy)
    {
        if (enemy != null && HealerThinAir(model) is { } thinAir && HasPlayerAction(thinAir) &&
            SubmitPlayerPartyAbility(thinAir.ActionId, player, player) is { } spell) return spell;
        return OptionalEncounterLily(player, model, enemy) is { } lily ? SubmitPlayerPartyAbility(lily.ActionId, player, player) : null;
    }

    private AiSubmission? SubmitPlayerCard(SimPlayer player, CombatJobModelBridge model)
    {
        if (playerModelJob != 33 || !TrySelectAstrologianCard(player, model, ModelActionMetadata, out var card, out var target) ||
            !HasPlayerAction(card!)) return null;
        return SubmitPlayerPartyAbility(card!.ActionId, player, target!);
    }

    private AiSubmission? SubmitPlayerDowntime(SimPlayer player, CombatJobModelBridge model, CastMovement movement)
    {
        if (TryPrepareBurstMedicine(player, model)) return null;
        if (PrepareEncounterReturn(player, model) is { } action &&
            SubmitPlayerPartyAbility(action.ActionId, player, player) is { } preparation) return preparation;
        if (playerModelJob is 25 or 42 && model.Level == 90 && model.SourceCanAct)
        {
            var spell = playerModelJob == 25 ? BlackMageDowntime(model) : PrepareCanvas(player, model, movement);
            if (spell != null && SubmitPlayerPartyAbility(spell.ActionId, player, player) is { } input) return input;
        }
        return HoldPlayerInput("no target");
    }

    private CombatJobModelAction? PrepareCanvas(SimPlayer player, CombatJobModelBridge model, CastMovement movement)
    {
        if (!movement.Stationary) return null;
        var motif = CombatJobActionPolicy.PreparePictomancerCanvas(model, _ => false);
        return motif != null && !HoldingP3JumpFacing(player, (float)motif.CastSeconds) ? motif : null;
    }

    private static CombatJobModelAction? BlackMageDowntime(CombatJobModelBridge model)
    {
        const uint transpose = 149, umbralSoul = 16506;
        if (model.Resource("ASTRAL_FIRE") > 0) return Ready(transpose);
        var ice = model.Resource("UMBRAL_ICE");
        if (ice <= 0 || CombatJobActionPolicy.GcdRemaining(model) > .05) return null;
        if (ice < 3 || model.Resource("UMBRAL_HEART") < 3 || model.Resource("MANA") < 10000 ||
            CombatJobActionPolicy.ResourceRemaining(model, "ENOCHIAN") is > 0 and < 9) return Ready(umbralSoul);
        return null;

        CombatJobModelAction? Ready(uint id) => model.Actions(id).FirstOrDefault(action => action.ActionId == id && action.Ready);
    }

    private void PreparePlayerWindow(Fight? fight, SimPlayer player, CombatJobModelBridge model, CombatActorToken target, CastMovement movement)
    {
        if (LocalEncounter90 is { } encounter)
        {
            var castBudget = movement.Mobile ? float.MaxValue : movement.Moving ? 0 : encounter.NextImmediateMoveIn(player);
            model.BossModWindow = EncounterWindow(encounter, player, model, target, castBudget, movement.Moving);
        }
        else if (!BossModTrainingActive && model.Level == 90 && fight is { SourceOwnsActions: true })
            model.BossModWindow = DragonsongCombatWindows.ForActor(fight, game.World, player, playerModelJob, ActiveRaidBuffsLeft(model, target));
    }
}
