#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // A native status slot belongs to its latest application, including when a channel is refreshed.
    private readonly Dictionary<(CombatActorToken Target, ushort Status), PetCommandInput> petEffectStatuses = [];

    private bool AttachedPetPeriodic(JsonElement potency) =>
        PetCommandIdentity(potency) is { ApplicationConfirmed: true, Rule.EffectKind: "hot" or "channel" };

    private bool ApplyPetCommandApplication(JsonElement emitted)
    {
        var potency = emitted.GetProperty("args")[0];
        var input = PetCommandIdentity(potency) ??
            throw new InvalidOperationException("Pet effect application lost its original command.");
        if (input.ApplicationConfirmed || !PetCommandCurrent(potency) ||
            transport is not ICombatHealingPayloadTransport statuses) return false;
        var emitter = SummonEmitter(potency);
        if (!transport.TryRead(emitter, out var pet, out _) || pet is not { Alive: true } ||
            metadata(input.Rule.EffectActionId) is not { } action)
            throw new InvalidOperationException("Pet application requires its actual helper emitter and metadata.");

        var targets = PetEffectTargets(input, pet, action);
        if (targets.Count == 0)
        {
            PetCommandReason = "The original pet effect has no living in-range frozen recipients.";
            return false;
        }
        var states = snapshot.GetProperty("petCommandEffects").EnumerateArray()
            .Single(frame => frame.GetProperty("instance").ValueEquals(input.Instance)).GetProperty("statuses");
        var global = EmitPetEffect(pet, action, targets);
        input.Emitter = emitter;
        for (var i = 0; i < targets.Count; i++)
            ConfirmPetRecipient(input, statuses, states, targets[i], global, (byte)i);
        input.ApplicationConfirmed = true;
        if (input.Rule.EffectKind == "channel") StartPetChannel(input);
        return true;
    }

    private List<CombatActorState> PetEffectTargets(PetCommandInput input, CombatActorState pet,
        CombatJobActionMetadata action)
    {
        var targets = new List<CombatActorState>(input.Recipients.Length);
        foreach (var token in input.Recipients)
        {
            if (!SameRecipientLife(input.Origin, token) || !transport.TryRead(token, out var actor, out _) ||
                actor is not { Alive: true, Hostile: false, PartyMember: true }) continue;
            var radius = action.EffectiveRange + pet.HitboxRadius + actor.HitboxRadius;
            if (Vector3.Distance(pet.Position, actor.Position) <= radius) targets.Add(actor);
        }
        return targets;
    }

    private uint EmitPetEffect(CombatActorState pet, CombatJobActionMetadata action, List<CombatActorState> targets)
    {
        var entries = targets.Select(actor => new ActionEffectTarget(new GameObjectId { Id = actor.Token.GameObjectId },
            [ActionEffectEntry.ActionMarker(action.ActionId)])).ToArray();
        var animationTarget = action.CastType == 2 ? new GameObjectId { Id = pet.Token.GameObjectId } : entries[0].Id;
        var global = transport.Emit(pet.Token, new(action.ActionId, ActionType.Action, 0, (ushort)action.ActionId,
            0, 0, pet.Rotation, pet.Position, AnimationTarget: animationTarget, Targets: entries));
        if (global == 0) throw new InvalidOperationException("Pet effect release was not emitted.");
        return global;
    }

    private void ConfirmPetRecipient(PetCommandInput input, ICombatHealingPayloadTransport statuses,
        JsonElement states, CombatActorState target, uint global, byte index)
    {
        transport.Confirm(target.Token, global, index, target.Health);
        if (!transport.TryRead(target.Token, out var current, out _) || current?.Health != target.Health)
            throw new InvalidOperationException("Pet status release did not confirm unchanged recipient HP.");
        if (AttachPetStatuses(input, statuses, states, target.Token)) input.AppliedTargets.Add(target.Token);
        completed(new(Guid.NewGuid(), "applied", "The queued helper confirmed its recipient without HP mutation.",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: global, ResponseEmissionStarted: true,
            ActionId: input.Rule.EffectActionId, SourceEntityId: source.EntityId, TargetEntityId: target.Token.EntityId,
            NativeEmitterEntityId: input.Emitter!.EntityId));
    }

    private bool AttachPetStatuses(PetCommandInput input, ICombatHealingPayloadTransport statuses,
        JsonElement states, CombatActorToken target)
    {
        var grants = new List<(CombatActorToken Actor, ushort Status, float Duration)>();
        foreach (var status in input.Rule.Statuses ?? [])
        {
            var recipient = status.Placement == "pet" ? input.Emitter! : target;
            if (!statuses.CanAttachPayloadStatus(source, recipient, status.StatusId, status.ConflictingStatuses, out var reason))
            {
                PetCommandReason = reason;
                return false;
            }
            var state = states.EnumerateArray().Single(row => row.GetProperty("statusId").GetUInt16() == status.StatusId);
            var remaining = state.GetProperty("remaining").GetDouble();
            if (!double.IsFinite(remaining) || remaining > status.MaximumDuration + .001)
                throw new InvalidOperationException("Pet status duration differs from its original resource window.");
            if (remaining <= 0 && status.MaximumDuration > 0) return false;
            grants.Add((recipient, status.StatusId, (float)remaining));
        }
        foreach (var (recipient, status, duration) in grants)
        {
            if (!statuses.AddPeriodicStatus(source, recipient, status, duration))
                throw new InvalidOperationException("Pet recipient status application failed readback.");
            petEffectStatuses[(recipient, status)] = input;
        }
        return true;
    }

    private bool PetCommandRecipientAllowed(JsonElement potency, CombatActorToken target)
    {
        var input = PetCommandIdentity(potency);
        if (input == null || input.Rule.EffectKind is "barrier" or "heal") return true;
        if (!input.ApplicationConfirmed || !input.AppliedTargets.Contains(target) || input.RetiredTargets.Contains(target) ||
            transport is not ICombatPeriodicTransport statuses) return false;
        foreach (var status in input.Rule.Statuses ?? [])
        {
            if (status.Placement != "recipient" ||
                statuses.PeriodicStatusState(source, target, status.StatusId) == CombatPeriodicStatusState.Active) continue;
            input.RetiredTargets.Add(target);
            return false;
        }
        return input.Rule.EffectKind != "channel" || InPetChannelRange(input, target);
    }

    private void SynchronizePetCommandEffects()
    {
        if (petEffectStatuses.Count == 0 || transport is not ICombatPeriodicTransport statuses ||
            !snapshot.TryGetProperty("petCommandEffects", out var frames)) return;
        // Summon replacement can happen inside this state, before the next Advance.
        // Retire the engine binding while the old emitter and its command are still identifiable.
        ValidatePetChannel();
        foreach (var (slot, input) in petEffectStatuses)
        {
            if ((input.Rule.EffectKind != "channel" || ReferenceEquals(activePetChannel, input)) &&
                PetStatusCurrent(input, slot.Status, frames) && transport.TryRead(slot.Target, out var actor, out _) &&
                actor is { Alive: true }) continue;
            statuses.RemovePeriodicStatus(source, slot.Target, slot.Status);
            petEffectStatuses.Remove(slot);
            input.RetiredTargets.Add(slot.Target);
            if (ReferenceEquals(activePetChannel, input)) ClearPetChannel();
        }
        SynchronizePetChannelView();
    }

    private static bool PetStatusCurrent(PetCommandInput input, ushort status, JsonElement frames)
    {
        foreach (var frame in frames.EnumerateArray())
        {
            if (!frame.GetProperty("instance").ValueEquals(input.Instance)) continue;
            foreach (var row in frame.GetProperty("statuses").EnumerateArray())
                if (row.GetProperty("statusId").GetUInt16() == status)
                    return row.GetProperty("value").GetDecimal() > 0 &&
                        (input.Rule.EffectKind == "channel" || row.GetProperty("remaining").GetDouble() > 0);
            return false;
        }
        return false;
    }

    private void ClearPetCommandEffects()
    {
        ClearPetChannel();
        if (transport is ICombatPeriodicTransport statuses)
            foreach (var (target, status) in petEffectStatuses.Keys)
                statuses.RemovePeriodicStatus(source, target, status);
        petEffectStatuses.Clear();
    }
}
