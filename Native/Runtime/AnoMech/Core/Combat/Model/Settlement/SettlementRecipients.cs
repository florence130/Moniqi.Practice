#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct SettlementArea(Vector3 Centre, float Range, float Reach)
    {
        internal bool Contains(CombatActorState target) =>
            Vector3.Distance(Centre, target.Position) <= Range + Reach + target.HitboxRadius;
    }

    private List<SettlementTarget>? QuoteRecipients(SettlementEffect effect, in SettlementNumbers numbers)
    {
        var friends = HealingRoster(effect);
        if (effect.Healing && friends.IsDefault)
        {
            CancelledTargets++;
            return null;
        }
        var radius = (effect.Stellar ? CombatGroundEffectRules.Star : CombatGroundEffectRules.Salt).HealingRadius;
        if (ApplicationArea(effect, radius) is not { } area) return null;
        var entries = effect.Potency.GetProperty(numbers.Barrier == null ? "perTarget" : "nativePerTarget");
        var remap = effect.SaltTick || effect.Stellar && !effect.Healing;
        var result = new List<SettlementTarget>(entries.GetArrayLength());
        foreach (var (entry, victim) in FieldApplications(entries, remap, effect.Ground.GetValueOrDefault(), radius,
            effect.Potency, effect.Periodic && !effect.Healing))
        {
            var index = entry.GetProperty("target").GetInt32();
            var target = effect.Healing ? HealingRecipient(effect, friends, index) : DamageRecipient(effect, victim, index);
            if (target == null || !RetainsEffect(effect, target))
            {
                CancelledTargets++;
                continue;
            }
            var fresh = EligibleRecipient(effect, area, target, index, numbers.Barrier != null);
            if (fresh != null) result.Add(QuoteRecipient(effect, numbers, fresh, index, entry));
        }
        return result;
    }

    private ImmutableArray<CombatActorToken> HealingRoster(SettlementEffect effect)
    {
        if (!effect.Healing) return default;
        var potency = effect.Potency;
        var skill = potency.GetProperty("skill").GetString()!;
        friendlyOrigins.TryGetValue((skill, potency.GetProperty("sourceTime").GetDouble()), out var friends);
        if (effect.Origin != null && friendlySequences.TryGetValue(effect.Origin, out var roster)) friends = roster;
        if (effect.Conditional != null) friends = [effect.Conditional.Target];
        if (LayeredHealingTarget(effect.Event) is { } layered) friends = [layered];
        if (FriendlyLinkRecipient(potency) is { } linked)
        {
            if (linked.Length == 0) return default;
            friends = linked;
        }
        if (HealingPayloadRecipient(potency) is { } payload)
        {
            if (payload.Length == 0) return default;
            friends = payload;
        }
        if (PetCommandIdentity(potency) is { } pet) friends = pet.Recipients;
        if (effect.Multi != null) friends = effect.Multi.Input.Targets;
        if (effect.Stellar) return friendlyParty;
        if (!friends.IsDefault) return friends;
        return potency.GetProperty("targetCount").GetInt32() == 1 ? [singleHealingTarget ?? source] : friendlyParty;
    }

    private SettlementArea? ApplicationArea(SettlementEffect effect, float fieldRadius)
    {
        if (effect.Healing && effect.Ground == null && !effect.Periodic && effect.Origin is { } origin &&
            healingCentres.TryGetValue(origin, out var centre))
        {
            if (!SameRecipientLife(origin, centre) || !transport.TryRead(centre, out var anchor, out _) ||
                anchor is not { Alive: true, Targetable: true }) return null;
            return new(anchor.Position, effect.Action.EffectRange, 0);
        }
        var range = effect switch
        {
            { Stellar: true } => fieldRadius,
            { Healing: true, ActionId: 24318 } => Player.PlayerTargeting.PneumaHealRadius,
            { Salt: not null } => effect.Action.EffectRange,
            _ => effect.Action.EffectiveRange
        };
        return effect.Ground is { } point ? new(point, range, 0) : new(effect.Emitter.Position, range, effect.Emitter.HitboxRadius);
    }

    private CombatActorToken? HealingRecipient(SettlementEffect effect, ImmutableArray<CombatActorToken> friends, int index)
    {
        if (index < 1 || index > friends.Length)
            throw new InvalidOperationException("A healing source event has no frozen friendly target roster.");
        var target = friends[index - 1];
        if (effect.ActionId == 24301 && !PepsisRecipientConfirmed(effect.Origin, target)) return null;
        if (effect.Ground == null && !SameRecipientLife(effect.Origin, target)) return null;
        return target;
    }

    private CombatActorToken? DamageRecipient(SettlementEffect effect, CombatActorToken? victim, int index)
    {
        if (victim != null) return victim;
        if (effect.Salt != null) return effect.Salt.Targets.GetValueOrDefault(index);
        if (effect.Pet) return SummonTarget(effect.Potency, index);
        if (effect.Auto && AutoApplicationTarget(effect.Potency) is { } auto) return auto;
        if (effect.Origin != null && directTargetSnapshots.TryGetValue(effect.Origin, out var frozen) && frozen.Action == effect.ActionId)
        {
            if (frozen.Targets.TryGetValue(index, out var original)) return original;
            // A removed slot must never bind to the new occupant of the same enemy number.
            if (frozen.Confirmed && DirectTargets.RespectConfirmedArea) return null;
        }
        return enemies.TryGetValue(index, out var enemy) ? enemy :
            throw new InvalidOperationException("A source enemy index has no owned actor binding.");
    }

    private bool RetainsEffect(SettlementEffect effect, CombatActorToken target)
    {
        if (!effect.Healing && effect.Periodic && OriginalPeriodicApplicationFailed(effect.Potency, target)) return false;
        if (effect.Multi != null && !effect.Multi.Allowed.Contains(target)) return false;
        if (!effect.Healing) return true;
        if (effect.Periodic && effect.ActionId == CollectiveAction && UsesCollective &&
            !CollectiveRecipientAllowed(effect.Potency, target)) return false;
        if (effect.Periodic && effect.ActionId == SeraphismAction && SeraphismEnabled100 &&
            !SeraphismRecipientAllowed(effect.Potency, target)) return false;
        return AuraRecipientAllowed(effect.Potency, target) && PetCommandRecipientAllowed(effect.Potency, target) &&
            !AreaHealingRecipientRetired(effect.Potency, target);
    }

    private CombatActorState? EligibleRecipient(SettlementEffect effect, SettlementArea area, CombatActorToken target,
        int index, bool barrier)
    {
        var captured = effect.Origin == null ? null : directTargetSnapshots.GetValueOrDefault(effect.Origin);
        var confirmed = effect.DirectAttack && captured is { Confirmed: true } && captured.Action == effect.ActionId &&
            captured.Targets.GetValueOrDefault(index) == target;
        var released = effect.Healing && !effect.Periodic && (barrier || effect.ActionId is 3540 or 7388)
            ? ProtectionRecipient(effect.Origin, effect.ActionId, target) : null;
        if (transport.TryRead(target, out var fresh, out _) && released != false && fresh is { Alive: true } &&
            (fresh.Targetable || !DirectTargets.RequiresTargetable(confirmed, selectedManual90)) &&
            CanReceiveEffect(effect, fresh) &&
            (released == true || confirmed || IgnoresImpactRange(effect) || area.Contains(fresh))) return fresh;

        CancelledTargets++;
        var detail = profile.Level == 90 && BossModWindow?.Impact.SnapshotDirectTargets == true && !effect.Periodic && !effect.Auto
            ? $" snapshot={captured != null}/{captured?.Confirmed}; input={captured?.Action}; emitted={effect.ActionId}; origin={effect.Origin}; " +
              $"source={effect.Actor.Position}; target={fresh?.Position}; range={effect.Action.EffectiveRange}; hitboxes={effect.Actor.HitboxRadius}/{fresh?.HitboxRadius}."
            : "";
        completed(new(Guid.NewGuid(), "cancelled", "The delayed source target is no longer eligible; remaining owned targets continue." + detail,
            FormulaRevision: Revision, ActionId: effect.ActionId, SourceEntityId: source.EntityId, TargetEntityId: target.EntityId));
        return null;
    }

    private bool CanReceiveEffect(SettlementEffect effect, CombatActorState target)
    {
        if (effect.Healing != (effect.Actor.Hostile == target.Hostile)) return false;
        if (!effect.Healing) return !target.LocalPlayer;
        return !effect.Action.HasTargetPermissions || target.Token == source || target.PartyMember || effect.Action.CanTargetAlly;
    }

    private bool IgnoresImpactRange(SettlementEffect effect)
    {
        if (effect.Specialized || effect.Periodic) return true;
        if (!effect.Healing) return false;
        // Pepsis already spent the shield in range. Movement during application cannot cancel the recovery.
        if (effect.ActionId == 24301 && effect.Origin != null && pepsisConverted.ContainsKey(effect.Origin)) return true;
        if (MnkEarthEnabled && effect.ActionId == CombatMnkEarthRules.Rule.ReplyAction) return true;
        return effect.Potency.TryGetProperty("friendlyLink", out var linked) && linked.ValueKind == JsonValueKind.Object;
    }
}
