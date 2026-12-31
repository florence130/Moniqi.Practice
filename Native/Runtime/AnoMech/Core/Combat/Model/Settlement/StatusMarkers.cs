#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct StatusRecipient(CombatActorToken Token, CombatDamageAdmissionQuote? Admission);

    private bool ApplyStatusMarker(SettlementEffect effect)
    {
        var origin = effect.Origin;
        if (AlreadyReleased(effect)) return false;
        var targets = StatusRecipients(effect);
        if (targets.Length == 0) return false;
        var entries = targets.Select(item => new ActionEffectTarget(new GameObjectId { Id = item.Token.GameObjectId },
            item.Admission is { Decision.State: not CombatDamageAdmissionState.Allowed } quote
                ? CombatBlockedDamage.Effects(quote) : [ActionEffectEntry.ActionMarker(effect.ActionId)])).ToArray();
        var position = origin == null ? effect.Actor.Position : ReleasePosition(origin, effect.Actor.Position);
        var sequence = EmitInputEffect(effect.Periodic ? null : origin, source,
            new(effect.ActionId, ActionType.Action, 0, (ushort)effect.ActionId, 0, 0, effect.Actor.Rotation, position,
                AnimationTarget: entries[0].Id, Targets: entries, SourceSequence: NativeSequence(effect.Event, effect.Periodic)));
        if (sequence == 0) throw new InvalidOperationException("The source status action response was not emitted.");
        if (origin != null)
        {
            releasedSequences.Add(origin);
            if (effect.Direct && UsesSharedJobActions) presentedActions[(origin, effect.ActionId)] = sequence;
        }
        for (byte index = 0; index < targets.Length; index++) ConfirmStatusRecipient(effect, targets[index], sequence, index);
        if (!effect.Periodic && origin != null) ConfirmNativeInput(origin);
        SynchronizeJobState();
        ConfirmHostileStatusApplications(effect.Potency);
        return true;
    }

    private bool AlreadyReleased(SettlementEffect effect)
    {
        if (effect.Origin is { } origin)
            return releasedSequences.Contains(origin) || utilityInputs.TryGetValue(origin, out var rescue) && rescue.Action == 7571;
        // Role actions can emit an unattributed zero after their marker. Provoke does this for NPCs too.
        if (!effect.Periodic && (InputContextCurrent != null || ManualTargeting && effect.Direct)) return true;
        return effect.ActionId == 7533 && effect.Direct && !effect.Healing && UsesSharedJobActions &&
            presentedActions.Keys.Any(key => key.Action == effect.ActionId);
    }

    private StatusRecipient[] StatusRecipients(SettlementEffect effect)
    {
        var origin = effect.Origin;
        var targets = origin != null && (effect.Healing || friendlyInputs.Contains(origin)) &&
            friendlySequences.TryGetValue(origin, out var friends) ? friends.ToArray() :
            effect.Potency.GetProperty("targets").EnumerateArray().Select(n => enemies.GetValueOrDefault(n.GetInt32()))
                .OfType<CombatActorToken>().ToArray();
        if (targets.Length == 0) targets = [source];
        var alive = targets.Where(t => transport.TryRead(t, out var live, out _) && live is { Alive: true }).ToArray();
        var hostile = !effect.Healing && origin != null && hostileDamageInputs.Contains(origin);
        return alive.Select(target => new StatusRecipient(target, hostile
            ? CombatDamageAdmission.Quote(transport, source, target, effect.ActionId,
                DamageCategory(effect.Event, effect.Periodic, effect.Ground != null, effect.Auto, 0)) : null)).ToArray();
    }

    private void ConfirmStatusRecipient(SettlementEffect effect, StatusRecipient item, uint sequence, byte index)
    {
        var target = item.Token;
        if (!transport.TryRead(target, out var live, out _) || live == null) return;
        transport.Confirm(target, sequence, index, live.Health);
        if (!transport.TryRead(target, out var confirmed, out _) || confirmed?.Health != live.Health)
            throw new InvalidOperationException("Source status application confirmation was not readable.");
        if (item.Admission is not { } quote) return;
        RecordHostileApplication(effect.Potency, target, sequence, quote.Decision.State, effect.Periodic, initialStatus: true);
        if (quote.Decision.State != CombatDamageAdmissionState.Allowed) ReportBlockedDamage(quote, Guid.NewGuid(), sequence, live.Health);
    }
}
