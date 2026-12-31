#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    // Common inputs need just the first matching actor. A party object can also be a
    // world child, and a special recipient resolver may require a unique match.
    private IEnumerable<SimCharacter> StandaloneCandidates()
    {
        foreach (var member in game.World.Party.AllMembers())
            yield return member;
        foreach (var child in game.World.Children)
            if (child is SimCharacter actor && !game.World.Party.ContainsActor(actor))
                yield return actor;
    }

    // Only the independent captured-equipment and legacy scenario paths use
    // this resolver. Selected i605/i735 inputs go through ManualActionSeat.
    private PreparedPlayerInput? PrepareStandaloneInput(PlayerAction action, bool selectedP1, int level)
    {
        if (playerModel == null) return null;
        var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        selectedP1 = selectedP1 && level == 90 && fight is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true };
        var encounterArea = selectedP1 || level == 90 && fight is
            { MeteorStrategy: not null, SourceOwnsActions: true, SourceOwnsP1Support: true };
        var extendedSword = playerModelJob == 35 && action.ActionId is >= 45960 and <= 45962;
        var groundPosition = action.GroundPosition;
        if (playerModel.ActionByKey(playerSourceActions[action.ActionId]) is not { } selected ||
            !CombatCastMovement.HasRequiredBar(action, selected.CastSeconds)) return null;
        var metadata = (extendedSword ? playerModel.NativeMetadata(action.ActionId) : ModelActionMetadata(selected.ActionId))
            ?? throw new InvalidOperationException("Native action metadata is absent.");
        if (playerModel.IsSelectedLeyLines(selected, metadata) &&
            (action.TargetId != CombatDsrLeyLinesRules.GroundTarget || groundPosition == null))
            throw new InvalidOperationException("Ley Lines requires the accepted original ground request.");
        if (P6AreaShape(metadata) && UsesP6Area(fight, level) || level == 90 && DsrSelfCenteredCircle(fight, metadata))
            encounterArea = true;
        var recipientId = metadata.UsesCasterTarget && playerModelActor != null ? playerModelActor.GameObjectId.Id : action.TargetId;
        var offensive = CombatAttackTarget.IsOffensive(selected, metadata);
        var candidates = StandaloneCandidates();
        var target = offensive ? candidates.FirstOrDefault(t => t.GameObjectId.Id == recipientId && t is SimEnemy) :
            candidates.FirstOrDefault(t => t.GameObjectId.Id == recipientId && !(t is SimEnemy enemy && enemy.SpawnConfig.IsHostile)) ?? playerModelActor;
        if ((encounterArea || SelectedTrainingRun || DragonsongFight) && offensive && metadata.IsSelfCenteredCircle &&
            playerModelActor is { IsActive: true, Dead: false } self) target = self;
        if (selected.PetCommandEffectActionId != 0)
        {
            var job = CombatJobCatalog.Find(playerModelJob)?.Key;
            var rule = job == null ? null : CombatPetCommandRules.Embedded.FindAction(job, selected.ActionId, ConfirmedPracticeProfile?.Level ?? 0);
            target = offensive || playerModelActor == null || rule == null ? null :
                SelectPlayerPetCommandRecipient(playerModelActor, game.World.Party.AllMembers(), recipientId, rule, metadata);
            if (target == null) throw new InvalidOperationException("An owned pet command requires its reviewed native input target and actual living party identity.");
        }
        if (selected.Dispel) target = SelectPlayerDispelRecipient(playerModelActor!, candidates, recipientId, metadata);
        if (selected.VitalState)
        {
            var job = CombatJobCatalog.Find(playerModelJob)?.Key;
            var rule = job == null ? null : CombatMaxHealthRules.Embedded.Find(job, selected.ActionId, ConfirmedPracticeProfile?.Level ?? 0);
            target = rule == null ? null : SelectPlayerVitalRecipient(playerModelActor!, candidates, recipientId, metadata, rule.SelfOnly);
        }
        if (selected.DeathProtection)
            target = SelectPlayerDeathProtectionRecipient(playerModelActor!, candidates, recipientId, metadata,
                CombatJobCatalog.Find(playerModelJob)?.Key ?? "", ConfirmedPracticeProfile?.Level ?? 0);
        if (selected.Resurrection)
            target = SelectPlayerResurrectionRecipient(playerModelActor!, candidates, recipientId, metadata,
                CombatJobCatalog.Find(playerModelJob)?.Key ?? "", ConfirmedPracticeProfile?.Level ?? 0, transport);
        if (selected.FriendlyLink)
            target = candidates.FirstOrDefault(t => t.GameObjectId.Id == recipientId && t is ISimPartyMember);
        if (target == null || !transport!.TryBind(target, out var recipient))
        {
            declinedHostileInputs.Add(action.SourceSequence, (action.ActionId, action.TargetId));
            Core.DiagnosticLog.Info($"[PlayerInputDeclined] action={action.ActionId} sequence={action.SourceSequence} has no current recipient.");
            return null;
        }

        IReadOnlyList<CombatActorToken> recipients = [recipient!];
        IReadOnlyList<CombatActorToken> friends = recipients;
        bool finishWithoutTarget = false;
        if (selected.AoeHeal || offensive) friends = ModelParty();
        var manualArea = offensive && level == 90 && encounterArea
            ? PlayerTargeting.EffectArea(metadata) : default;

        if (manualArea.Active)
        {
            recipients = ManualDamageTargets(game.World, transport, playerModel, playerModelActor!, target, metadata, manualArea);
            if (recipients.Count == 0 && playerModelJob == 38 && selected.ActionId is 16192 or 16196 &&
                metadata.IsSelfCenteredCircle && ReferenceEquals(target, playerModelActor))
            {
                finishWithoutTarget = true;
                offensive = false;
                recipients = friends = [recipient!];
            }
            if (recipients.Count == 0)
            {
                declinedHostileInputs.Add(action.SourceSequence, (action.ActionId, action.TargetId));
                return null;
            }
        }
        else if (offensive && encounterArea)
            recipients = EncounterAreaTokens(playerModelActor!, target, metadata, liveHostileCircle: selectedP1);
        else if (offensive && metadata.CastType == 2 && metadata.EffectRange > 0)
        {
            var aoe = new List<CombatActorToken>();
            foreach (var enemy in candidates.OfType<SimEnemy>().Where(e => !e.Dead && e.Targetable && e.SpawnConfig.IsHostile &&
                Vector3.Distance(e.Position, target.Position) <= metadata.EffectRange + e.HitboxRadius))
                if (transport.TryBind(enemy, out var bound)) aoe.Add(bound!);
            recipients = aoe.Take(16).ToArray();
            if (recipients.Count == 0)
            {
                declinedHostileInputs.Add(action.SourceSequence, (action.ActionId, action.TargetId));
                return null;
            }
        }
        if (!manualArea.Active && offensive && target is SimEnemy &&
            selectedP1 && metadata is { CanTargetHostile: true, CanTargetSelf: false, CastType: 1 or 2 })
        {
            recipients = playerModel.ReachableHostileTargets(recipient!, recipients, metadata);
            if (recipients.Count == 0)
            {
                declinedHostileInputs.Add(action.SourceSequence, (action.ActionId, action.TargetId));
                Core.DiagnosticLog.Info($"[PlayerInputDeclined] action={action.ActionId} sequence={action.SourceSequence} target={action.TargetId:X} no longer eligible at submission.");
                return null;
            }
        }
        playerModel.SetFriendlyParty(ModelParty());
        return new(selected, metadata, target, extendedSword ? action.ActionId : selected.ActionId, sequence =>
            playerModel.Press(selected.Key, sequence, !offensive && selected.AoeHeal && selected.PetCommandEffectActionId == 0 ? friends : recipients,
                !offensive, true, friends, action.SourceSequence, groundPosition,
                acceptedMudraId: playerModelJob == 30 && CombatJobNativeData.MudraButton(action.ActionId) != action.ActionId ? action.ActionId : null,
                redMageSwordId: extendedSword ? action.ActionId : null, finishWithoutTarget: finishWithoutTarget));
    }
}
