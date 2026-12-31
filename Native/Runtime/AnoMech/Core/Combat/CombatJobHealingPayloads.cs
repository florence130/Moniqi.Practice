#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal const string HolySheltron100 = "fru-100-holy-sheltron-v1";
    private string? SheltronProfile100 { get; }
    private sealed record HealingPayloadInput(CombatHealingPayloadRule Rule, CombatActorToken Target, string Instance)
    {
        public HealingProjection Projection { get; } = new(Rule);
    }

    private readonly List<CombatHealingPayloadRule> healingPayloadRules = [];
    private readonly Dictionary<string, HealingPayloadInput> healingPayloadInputs = [];
    private readonly HashSet<string> retiredHealingPayloads = [];
    private readonly Dictionary<(CombatActorToken Target, ushort Status), string> healingPayloadStatuses = [];
    private readonly HashSet<(string Instance, CombatActorToken Target, ushort Status)> refusedHealingPayloadStatuses = [];
    public string? HealingPayloadReason { get; private set; }
    public IReadOnlyList<CombatHealingPayloadRule> HealingPayloadRules => healingPayloadRules;

    private void InitializeHealingPayloadBindings()
    {
        var catalog = dispatch(new
        {
            op = "healingPayloadCatalog", edenSheltronProfile = SheltronProfile100,
            dsrShakeProfile = DsrShakeProfile, divineVeil90Profile = DivineVeil90Profile
        });
        healingPayloadRules.AddRange(new CombatHealingPayloadRules(catalog).Rules.Where(r => r.Job == job && profile.Level >= r.MinimumLevel));
    }

    private object? PrepareHealingPayload(CombatJobModelAction skill, string sequence, bool healing, IReadOnlyList<CombatActorToken> targets)
    {
        var rule = healingPayloadRules.SingleOrDefault(r => r.ActionId == skill.ActionId);
        if (rule == null) return null;
        if (rule.Target == "party-area") return PrepareAreaHealingPayload(skill, rule, sequence, healing, targets);
        if (!healing || targets.Count != 1 || rule.Target == "self" && targets[0] != source ||
            !transport.TryRead(targets[0], out var recipient, out _) || recipient is not { Alive: true, Hostile: false } ||
            rule.PartyOnly && !recipient.PartyMember || transport is not ICombatHealingPayloadTransport native)
            throw new InvalidOperationException("Versioned recovery requires its actual permitted single friendly target and native modifier context.");

        var target = targets[0];
        var mods = native.ReadHealingPayloadModifiers(target);
        var instance = Guid.NewGuid().ToString("N");
        healingPayloadInputs.Add(sequence, new(rule, target, instance));
        return new
        {
            instance, target = target.InstanceId.ToString("N"), krasis = mods.Krasis, autophysis = mods.Autophysis,
            partyMember = recipient.PartyMember, selfTarget = target == source
        };
    }

    private HealingPayloadInput HealingPayloadIdentity(string? origin, JsonElement payload, uint action)
    {
        if (origin == null || !healingPayloadInputs.TryGetValue(origin, out var input) || action != input.Rule.ActionId ||
            !payload.GetProperty("profile").ValueEquals(CombatHealingPayloadRules.Profile) ||
            !payload.GetProperty("instance").ValueEquals(input.Instance) ||
            !payload.GetProperty("target").ValueEquals(input.Target.InstanceId.ToString("N")))
            throw new InvalidOperationException("Recovery lost its frozen source version or selected recipient.");
        return input;
    }

    private bool ApplyHealingPayloadApplication(JsonElement emitted)
    {
        var origin = Origin(emitted)!;
        var potency = emitted.GetProperty("args")[0];
        if (IsAreaHealingPayload(potency, out var payload)) return ApplyAreaHealingApplication(emitted);
        var input = HealingPayloadIdentity(origin, payload, potency.GetProperty("actionId").GetUInt32());
        if (cancelledInputs.Contains(origin) || retiredHealingPayloads.Contains(input.Instance)) return false;
        if (!SameRecipientLife(origin, input.Target))
        {
            RetireHealingPayload(input.Instance);
            return false;
        }
        if (!confirmedInputs.Contains(origin) && !releasedSequences.Contains(origin) &&
            !ReleaseStatusInput(origin, input.Rule.ActionId, input.Target)) return false;
        if (transport is not ICombatHealingPayloadTransport native)
            throw new InvalidOperationException("Native recovery status projection is unavailable.");
        AttachHealingPayloadStatuses(payload, input, native);
        return !Faulted;
    }

    private void RetireHealingPayload(string instance)
    {
        if (!retiredHealingPayloads.Add(instance)) return;
        dispatch(new { op = "retireHealingPayload", id, instance });
        RemoveHealingStatuses(instance);
    }

    private void RemoveHealingStatuses(string instance, CombatActorToken? target = null)
    {
        if (healingPayloadStatuses.Count == 0) return;
        foreach (var (identity, bound) in healingPayloadStatuses)
        {
            if (bound != instance || target != null && identity.Target != target) continue;
            if (transport is ICombatPeriodicTransport periodic) periodic.RemovePeriodicStatus(source, identity.Target, identity.Status);
            healingPayloadStatuses.Remove(identity);
        }
    }

    private void ValidateHealingPayloadTargets()
    {
        if (healingPayloadInputs.Count == 0 && areaHealingInputs.Count == 0) return;
        var alive = transport.TryRead(source, out var owner, out _) && owner is { Alive: true };
        foreach (var (origin, input) in healingPayloadInputs)
        {
            if (input.Projection.Complete || retiredHealingPayloads.Contains(input.Instance)) continue;
            if (!alive || !SameRecipientLife(origin, input.Target) || !transport.TryRead(input.Target, out var target, out _) ||
                target is not { Alive: true, Hostile: false }) RetireHealingPayload(input.Instance);
        }
        ValidateAreaHealingTargets(alive);
    }

    private void SynchronizeHealingPayloadStatuses()
    {
        if (Faulted || transport is not ICombatHealingPayloadTransport native || !snapshot.TryGetProperty("healingPayloads", out var values)) return;
        foreach (var row in values.EnumerateArray())
        {
            var origin = row.GetProperty("origin").GetString()!;
            if (row.TryGetProperty("area", out var area) && area.GetBoolean())
            {
                SynchronizeAreaHealingStatuses(row, origin, native);
                continue;
            }
            if (!healingPayloadInputs.TryGetValue(origin, out var input) || !row.GetProperty("instance").ValueEquals(input.Instance))
                throw new InvalidOperationException("Recovery state references another source lifetime.");
            if (input.Projection.Complete || retiredHealingPayloads.Contains(input.Instance)) continue;
            if (row.GetProperty("retired").GetBoolean() || !SameRecipientLife(origin, input.Target))
            {
                RetireHealingPayload(input.Instance);
                continue;
            }
            if (row.GetProperty("applied").GetBoolean() && !pendingInputs.Contains(origin) && confirmedInputs.Contains(origin))
                AttachHealingPayloadStatuses(row, input, native);
        }
    }

    private void AttachHealingPayloadStatuses(JsonElement row, HealingPayloadInput input, ICombatHealingPayloadTransport native)
    {
        if (input.Projection.Complete) return;
        foreach (var status in input.Projection.Read(row))
            if (!ProjectHealingStatus(input.Instance, input.Target, status, native, partyArea: false)) return;
    }

    private bool ProjectHealingStatus(string instance, CombatActorToken target, HealingStatus status,
        ICombatHealingPayloadTransport native, bool partyArea)
    {
        var identity = (target, status.Id);
        var attached = healingPayloadStatuses.TryGetValue(identity, out var current) && current == instance;
        if (!status.Active)
        {
            if (attached)
            {
                native.RemovePeriodicStatus(source, target, status.Id);
                healingPayloadStatuses.Remove(identity);
            }
            return true;
        }
        var recipient = (instance, target, status.Id);
        if (refusedHealingPayloadStatuses.Contains(recipient)) return true;
        if (attached)
        {
            if (native.PeriodicStatusState(source, target, status.Id) == CombatPeriodicStatusState.Active) return true;
            if (!partyArea)
            {
                RetireHealingPayload(instance);
                return false;
            }
            // Losing one member's status must neither remove nor refresh another member's status.
            healingPayloadStatuses.Remove(identity);
            refusedHealingPayloadStatuses.Add(recipient);
            return true;
        }
        if (!native.CanAttachPayloadStatus(source, target, status.Id, status.Conflicts, out var reason))
        {
            refusedHealingPayloadStatuses.Add(recipient);
            HealingPayloadReason = reason;
            return true;
        }
        if (!native.AddPeriodicStatus(source, target, status.Id, (float)status.Remaining))
        {
            if (!partyArea) throw new InvalidOperationException("Recovery status application was not readable.");
            refusedHealingPayloadStatuses.Add(recipient);
            HealingPayloadReason = "The area recovery status was not readable on this recipient.";
            return true;
        }
        healingPayloadStatuses[identity] = instance;
        HealingPayloadReason = "The original recovery application attached its actual recipient status.";
        return true;
    }

    private ImmutableArray<CombatActorToken>? HealingPayloadRecipient(JsonElement potency)
    {
        if (!potency.TryGetProperty("healingPayload", out var effect) || effect.ValueKind != JsonValueKind.Object) return null;
        if (effect.TryGetProperty("area", out var area) && area.GetBoolean()) return AreaPotencyInput(potency, effect).Targets;
        var input = HealingPayloadIdentity(OriginOf(potency), effect, potency.GetProperty("actionId").GetUInt32());
        if (retiredHealingPayloads.Contains(input.Instance)) return ImmutableArray<CombatActorToken>.Empty;
        if (effect.GetProperty("kind").ValueEquals("hot") && !HealingStatusActive(input.Rule, input.Target, input.Instance))
            return ImmutableArray<CombatActorToken>.Empty;
        return [input.Target];
    }

    private bool HealingStatusActive(CombatHealingPayloadRule? rule, CombatActorToken target, string? instance = null) =>
        rule?.Hot is { } hot && healingPayloadStatuses.TryGetValue((target, hot.StatusId), out var active) &&
        (instance == null || active == instance) && !retiredHealingPayloads.Contains(active) &&
        transport is ICombatPeriodicTransport native && native.PeriodicStatusState(source, target, hot.StatusId) == CombatPeriodicStatusState.Active;

    private bool HealingPayloadEffectActive(CombatJobModelAction action, CombatActorToken target) =>
        HealingStatusActive(healingPayloadRules.SingleOrDefault(r => r.ActionId == action.ActionId), target);

    private void ClearHealingPayloads()
    {
        foreach (var input in healingPayloadInputs.Values) RetireHealingPayload(input.Instance);
        foreach (var input in areaHealingInputs.Values) RetireHealingPayload(input.Instance);
    }
}
