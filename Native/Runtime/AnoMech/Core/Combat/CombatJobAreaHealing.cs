#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record AreaHealingInput(CombatHealingPayloadRule Rule, string Instance, ImmutableArray<CombatActorToken> Targets)
    {
        public string[] TargetKeys { get; } = Targets.Select(t => t.InstanceId.ToString("N")).ToArray();
        public HashSet<CombatActorToken> Confirmed { get; } = [];
        public HashSet<CombatActorToken> Retired { get; } = [];
        public HashSet<CombatActorToken> Shielded { get; } = [];
        public HealingProjection Projection { get; } = new(Rule);

        public bool Matches(JsonElement targets)
        {
            if (targets.GetArrayLength() != TargetKeys.Length) return false;
            var i = 0;
            foreach (var target in targets.EnumerateArray())
                if (!target.ValueEquals(TargetKeys[i++])) return false;
            return true;
        }
    }

    private readonly Dictionary<string, AreaHealingInput> areaHealingInputs = [];

    private bool HealingPayloadPartyArea(CombatJobModelAction skill) =>
        healingPayloadRules.Any(r => r.ActionId == skill.ActionId && r.Target == "party-area");

    private object PrepareAreaHealingPayload(CombatJobModelAction skill, CombatHealingPayloadRule rule, string sequence,
        bool healing, IReadOnlyList<CombatActorToken> targets)
    {
        if (!healing || targets.Count is < 1 or > 8 || transport is not ICombatHealingPayloadTransport native ||
            metadata(skill.ActionId) is not { CanTargetSelf: true, Range: 0, CastType: 2, EffectRange: > 0 } ||
            targets.Any(target => !friendlyParty.Contains(target) || !IsLivingPartyRecipient(target)))
            throw new InvalidOperationException("Area recovery needs its actual frozen self/party roster and native recipient modifiers.");

        var input = new AreaHealingInput(rule, Guid.NewGuid().ToString("N"), targets.ToImmutableArray());
        var recipients = input.Targets.Select((target, index) =>
        {
            var mods = native.ReadHealingPayloadModifiers(target);
            return new { target = input.TargetKeys[index], krasis = mods.Krasis, autophysis = mods.Autophysis };
        }).ToArray();
        areaHealingInputs.Add(sequence, input);
        return new { instance = input.Instance, recipients };
    }

    private bool IsLivingPartyRecipient(CombatActorToken target) =>
        transport.TryRead(target, out var actor, out _) && actor is { Alive: true, Hostile: false, PartyMember: true };

    private AreaHealingInput AreaHealingIdentity(string? origin, JsonElement payload, uint action)
    {
        if (origin == null || !areaHealingInputs.TryGetValue(origin, out var input) || input.Rule.ActionId != action ||
            !payload.GetProperty("profile").ValueEquals(CombatHealingPayloadRules.Profile) ||
            !payload.GetProperty("instance").ValueEquals(input.Instance) || !input.Matches(payload.GetProperty("targets")))
            throw new InvalidOperationException("Area recovery lost its frozen original input or recipient identities.");
        return input;
    }

    private AreaHealingInput AreaPotencyInput(JsonElement potency, JsonElement payload) =>
        AreaHealingIdentity(OriginOf(potency), payload, potency.GetProperty("actionId").GetUInt32());

    private static bool IsAreaHealingPayload(JsonElement potency, out JsonElement payload) =>
        potency.TryGetProperty("healingPayload", out payload) && payload.ValueKind == JsonValueKind.Object &&
        payload.TryGetProperty("area", out var area) && area.GetBoolean();

    private bool AreaHealingRecipientRetired(JsonElement potency, CombatActorToken target) =>
        IsAreaHealingPayload(potency, out var payload) && AreaPotencyInput(potency, payload).Retired.Contains(target);

    private CombatResolutionResult ConfirmAreaHealingRecipient(JsonElement potency, CombatActorToken target, CombatResolutionResult receipt)
    {
        if (!IsAreaHealingPayload(potency, out var payload)) return receipt;
        var input = AreaPotencyInput(potency, payload);
        input.Confirmed.Add(target);
        if (input.Shielded.Contains(target)) return receipt;
        if (DivineVeil90Profile != null && input.Rule.ActionId == 3540)
        {
            if (transport is not OwnedWorldCombatTransport party || !payload.GetProperty("kind").ValueEquals("direct"))
                throw new InvalidOperationException("Divine Veil requires its original direct recovery.");
            var plan = party.PrepareDivineVeil90(source, target, receipt.ExecutionId, out var reason);
            return plan == null ? DeclineAreaShield(receipt, reason) :
                CommitAreaShield(input, party, plan, receipt, OriginOf(potency)!, 30, input.Instance);
        }
        if (DsrShakeProfile == null || input.Rule.ActionId != 7388 ||
            !potency.TryGetProperty("dsrShake", out var shake) || shake.ValueKind != JsonValueKind.Object) return receipt;
        return ConfirmShakeShield(input, shake, target, receipt, OriginOf(potency)!);
    }

    private CombatResolutionResult ConfirmShakeShield(AreaHealingInput input, JsonElement shake, CombatActorToken target,
        CombatResolutionResult receipt, string origin)
    {
        var consumed = shake.GetProperty("consumed").EnumerateArray().Select(v => v.GetString()).ToArray();
        var percent = shake.GetProperty("percent").GetInt32();
        var remaining = shake.GetProperty("remaining").GetDouble();
        if (DsrShakeProfile == null || !shake.GetProperty("profile").ValueEquals(DsrShakeProfile) ||
            consumed.Distinct().Count() != consumed.Length || percent != 15 + 2 * consumed.Length ||
            consumed.Any(k => k is not ("THRILL_OF_BATTLE" or "VENGEANCE" or "BLOODWHETTING")) ||
            transport is not ICombatDsrShakeTransport shield || transport is not ICombatPercentBarrierTransport native)
            throw new InvalidOperationException("Shake lost its confirmed original resource consumption.");
        var plan = shield.PrepareDsrShake(source, target, DsrShakeProfile, profile.Level, percent, remaining, receipt.ExecutionId, out var reason);
        return plan == null ? DeclineAreaShield(receipt, reason) : CommitAreaShield(input, native, plan, receipt, origin, remaining);
    }

    private CombatResolutionResult CommitAreaShield(AreaHealingInput input, ICombatPercentBarrierTransport native,
        CombatNativePercentBarrierPlan plan, CombatResolutionResult receipt, string origin, double remaining, string? payload = null)
    {
        var result = native.CommitPercentBarrier(plan, receipt);
        if (result.State != "registered") throw new InvalidOperationException(result.Reason);
        input.Shielded.Add(plan.Target);
        AppliedBarriers++;
        RegisterSourceShield(plan.Execution, plan.Target, plan.StatusId, result.Amount, remaining, origin, payload);
        return receipt with { ShieldRemaining = result.Amount, Reason = result.Reason };
    }

    private CombatResolutionResult DeclineAreaShield(CombatResolutionResult receipt, string reason)
    {
        if (transport is not OwnedWorldCombatTransport owner || !owner.JobSync.IsSynchronized())
            throw new InvalidOperationException(reason);
        RejectedBarriers++;
        BarrierReason = reason;
        return receipt with { Reason = $"Recovery confirmed without a new barrier on this recipient. {reason}" };
    }

    private bool ApplyAreaHealingApplication(JsonElement emitted)
    {
        var origin = Origin(emitted)!;
        var potency = emitted.GetProperty("args")[0];
        var row = potency.GetProperty("healingPayload");
        var input = AreaHealingIdentity(origin, row, potency.GetProperty("actionId").GetUInt32());
        if (cancelledInputs.Contains(origin) || retiredHealingPayloads.Contains(input.Instance)) return false;
        // A held native confirmation may arrive after the original application. Use the time left now.
        foreach (var current in snapshot.GetProperty("healingPayloads").EnumerateArray())
        {
            if (!current.GetProperty("instance").ValueEquals(input.Instance)) continue;
            row = current;
            break;
        }
        if (transport is ICombatHealingPayloadTransport native) AttachAreaHealingStatuses(row, input, origin, native);
        return input.Confirmed.Count > 0;
    }

    private void SynchronizeAreaHealingStatuses(JsonElement row, string origin, ICombatHealingPayloadTransport native)
    {
        var input = AreaHealingIdentity(origin, row, row.GetProperty("actionId").GetUInt32());
        if (input.Projection.Complete || retiredHealingPayloads.Contains(input.Instance)) return;
        if (row.GetProperty("retired").GetBoolean())
        {
            RetireHealingPayload(input.Instance);
            return;
        }
        if (row.GetProperty("applied").GetBoolean()) AttachAreaHealingStatuses(row, input, origin, native);
    }

    private void AttachAreaHealingStatuses(JsonElement row, AreaHealingInput input, string origin, ICombatHealingPayloadTransport native)
    {
        if (input.Confirmed.Count == 0 || input.Projection.Complete) return;
        var statuses = input.Projection.Read(row);
        foreach (var target in input.Confirmed)
        {
            if (input.Retired.Contains(target) || !SameRecipientLife(origin, target) || !IsLivingPartyRecipient(target)) continue;
            foreach (var status in statuses)
                ProjectHealingStatus(input.Instance, target, status, native, partyArea: true);
        }
    }

    private void ValidateAreaHealingTargets(bool ownerAlive)
    {
        foreach (var (origin, input) in areaHealingInputs)
        {
            if (input.Projection.Complete || retiredHealingPayloads.Contains(input.Instance)) continue;
            foreach (var target in input.Targets)
            {
                if (input.Retired.Contains(target)) continue;
                if ((ownerAlive || input.Confirmed.Count != 0) && SameRecipientLife(origin, target) && IsLivingPartyRecipient(target)) continue;
                input.Retired.Add(target);
                RemoveHealingStatuses(input.Instance, target);
            }
            if (input.Retired.Count == input.Targets.Length) RetireHealingPayload(input.Instance);
        }
    }
}
