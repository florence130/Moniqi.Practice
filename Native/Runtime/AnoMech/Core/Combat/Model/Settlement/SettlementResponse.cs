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
    private sealed record StellarPart(SettlementEffect Effect, List<SettlementTarget> Targets, CombatAiBonus Bonus);
    private List<StellarPart>? stellarParts;

    private void QueueStellarResponse(GroundPlacement star, SettlementEffect effect, List<SettlementTarget> targets, CombatAiBonus bonus)
    {
        stellarParts ??= [];
        if (stellarParts.Any(p => !ReferenceEquals(p.Effect.Star, star) || p.Effect.Healing == effect.Healing))
            throw new InvalidOperationException("Unexpected stellar delivery batch.");
        stellarParts.Add(new(effect, targets, bonus));
        if (stellarParts.Count == 2) FlushStellarResponse();
    }

    private void FlushStellarResponse()
    {
        if (stellarParts is not { } parts) return;
        stellarParts = null;
        if (Faulted) return;
        try
        {
            var star = parts[0].Effect.Star!;
            var entries = parts.SelectMany(p => ResponseEntries(p.Effect, p.Targets)).ToArray();
            var fresh = !star.Explosion.HasValue;
            PresentDetonation(star, entries);
            if (fresh && star.Explosion is { Sequence: 0 })
                star.Presentation?.RetainStellarTargets(transport, parts.SelectMany(p => p.Targets).Select(t => t.Actor));
            byte offset = 0;
            foreach (var part in parts)
            {
                if (part.Targets.Count == 0) continue;
                if (ApplyResponse(part.Effect, part.Targets, part.Bonus, fresh ? entries : null, fresh ? offset : (byte)0))
                {
                    AppliedEvents++;
                    DrainDeathRecoveries();
                }
                offset += (byte)part.Targets.Count;
            }
        }
        catch (Exception error) { FailDelivery(error); }
    }

    private bool ApplyResponse(SettlementEffect effect, List<SettlementTarget> targets, CombatAiBonus bonus,
        ActionEffectTarget[]? stellarEntries = null, byte offset = 0)
    {
        var entries = stellarEntries ?? ResponseEntries(effect, targets);
        var origin = PresentationOrigin(effect);
        uint sequence = 0;
        var impactOnly = origin != null && presentedActions.TryGetValue((origin, effect.ActionId), out sequence);
        if (effect.Star?.Explosion is { } explosion)
        {
            // Both halves use the field's own response. Never synthesize a detonation on a casting player.
            if (explosion.Sequence != 0) sequence = explosion.Sequence;
            else if (sequence == 0) sequence = nativeInputGlobals.GetValueOrDefault(effect.Star.Origin);
            if (sequence == 0) return false;
            impactOnly = explosion.Sequence == 0 || stellarEntries == null;
        }
        var current = targets[0];
        try
        {
            if (!impactOnly && stellarEntries == null)
            {
                sequence = EmitResponse(effect, origin, entries);
                if (sequence != 0 && origin != null) presentedActions[(origin, effect.ActionId)] = sequence;
            }
            if (sequence == 0) throw new InvalidOperationException("The native source response was not emitted.");
            var response = new NativeResponse(sequence, impactOnly, entries);
            for (byte i = 0; i < targets.Count; i++)
            {
                current = targets[i];
                ApplyRecipient(effect, current, response, (byte)(offset + i), bonus);
            }
        }
        catch (Exception error)
        {
            completed(new(current.Execution, "partial", "Source event stopped without replay: " + error.Message,
                GlobalSequence: sequence, ResponseEmissionStarted: true, FormulaRevision: Revision,
                ActionId: effect.ActionId, SourceEntityId: source.EntityId, TargetEntityId: current.Actor.Token.EntityId));
            throw;
        }
        if (effect.Potency.TryGetProperty("dsrColor", out _))
            SettleColor(effect, targets.Any(hit => hit.Admission?.Decision.State == CombatDamageAdmissionState.Allowed));
        if (effect.Multi != null) CompleteHealingCenter(effect.Multi, sequence, targets[0].Execution);
        if (!effect.Periodic && effect.Origin != null)
            ConfirmNativeInput(effect.Origin, effect.Potency.GetProperty("applicationTime").GetDouble());
        if (!effect.Healing && !effect.Periodic)
        {
            SynchronizeJobState();
            ConfirmHostileStatusApplications(effect.Potency);
        }
        return true;
    }

    private readonly record struct NativeResponse(uint Sequence, bool ImpactOnly, ActionEffectTarget[] Entries);

    private ActionEffectTarget[] ResponseEntries(SettlementEffect effect, List<SettlementTarget> targets)
    {
        var entries = new ActionEffectTarget[targets.Count];
        var combo = ComboContinuation(effect.Event);
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            var objectId = new GameObjectId { Id = target.Actor.Token.GameObjectId };
            if (target.Blocked is { } blocked)
            {
                entries[i] = new(objectId, CombatBlockedDamage.Effects(blocked, combo, !effect.Auto));
                continue;
            }
            var amount = effect.Healing ? ActionEffectEntry.Healing(target.Amount) :
                ActionEffectEntry.Damage(target.DisplayAmount, effect.Action.AttackType);
            var hit = WithHitFlags(amount, target.Hit);
            var markerId = effect.Star == null ? effect.ActionId : detonationOrigin == null || matureOnDetonation
                ? GroundPresentation.StellarExplosionActionId : GroundPresentation.StellarBurstActionId;
            entries[i] = new(objectId, effect.Auto ? [hit] : [hit, ActionEffectEntry.ActionMarker(markerId, combo)]);
        }
        if (!effect.Periodic && !effect.Auto && effect.ActionId is 7479 or 7482 or 7485 && effect.Origin != null &&
            fukaGrants.Remove(effect.Origin) && targets[0].Admission?.Decision.State == CombatDamageAdmissionState.Allowed &&
            entries[0].Effects is [var damage, var marker])
        {
            // Enhanced Fuka carries -13 on the first hit and zero stacks on the separate status list.
            ActionEffectEntry fuka = new(0x0F, unchecked((byte)-13), 0, 0, 0, 0x80, 1299);
            entries[0] = entries[0] with { Effects = [damage, fuka, marker] };
        }
        return entries;
    }

    private string? PresentationOrigin(SettlementEffect effect)
    {
        if (transport is not ICombatPeriodicTransport) return null;
        var origin = !effect.Specialized && UsesSharedJobActions ? effect.Input : null;
        if (origin == null && effect.Stellar)
            return detonationOrigin ?? (groundPlacements.GetValueOrDefault(CombatGroundEffectRules.Star.Resource) ?? detonatingStar)?.Origin;
        return origin;
    }

    private uint EmitResponse(SettlementEffect effect, string? origin, ActionEffectTarget[] entries)
    {
        var selfCentered = !effect.Healing && origin != null && ManualTargeting &&
            directTargetSnapshots.TryGetValue(origin, out var captured) && captured.Action == effect.ActionId &&
            captured.Metadata is { CanTargetSelf: true, Range: 0 };
        var emitter = effect.Emitter;
        var animation = entries[0].Id;
        if (effect.Multi != null || selfCentered) animation = new() { Id = source.GameObjectId };
        else if (effect.Pet && effect.Action is { CanTargetSelf: true, Range: 0, CastType: 2 })
            animation = new() { Id = emitter.Token.GameObjectId };
        var native = effect.Pet ? (ushort)0 : NativeSequence(effect.Event, effect.Periodic);
        return EmitInputEffect(effect.Input, emitter.Token, new(effect.ActionId, ActionType.Action, effect.Auto ? .1f : 0,
            checked((ushort)effect.ActionId), 0, 0, emitter.Rotation, effect.Ground ?? emitter.Position,
            AnimationTarget: animation, Targets: entries, SourceSequence: native));
    }

    private void ConfirmImpact(SettlementEffect effect, in SettlementTarget target, in NativeResponse response, byte index, uint health)
    {
        var token = target.Actor.Token;
        if (!response.ImpactOnly) transport.Confirm(token, response.Sequence, index, health);
        else if (target.DisplayAmount > 0)
        {
            // Replaying an already released action, even with animation zero, can interrupt a subsequent cast.
            var display = (ICombatPeriodicTransport)transport;
            if (effect.Healing) display.PresentPeriodicTick(token, target.Amount, true);
            else
            {
                if (effect.ActionId == 2878 && job == "MCH" && transport is OwnedWorldCombatTransport owned)
                    owned.PresentWildfireImpact(token);
                display.PresentDirectDamage(source, token, effect.ActionId, target.Amount, response.Entries[index].Effects![0].Param0);
            }
        }
        if (!transport.TryRead(token, out var after, out _) || after?.Health != health)
            throw new InvalidOperationException("Native source HP confirmation was not readable.");
    }
}
