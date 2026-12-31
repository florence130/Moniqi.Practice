#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatAuraHealingRule(string Job, string ActionKey, uint ActionId, int MinimumLevel,
    string ChannelResource, string PeriodicResource, ushort ChannelStatusId, ushort RecipientStatusId,
    float Radius, int Potency, string SpeedStat, double RecipientDuration, bool ExplicitOnly = false);

public interface ICombatAuraHealingTransport : ICombatGroundFieldTransport
{
    void ConfigureAuraResources(IReadOnlyList<CombatAuraHealingRule> rules);
}

public sealed partial class OwnedWorldCombatTransport : ICombatAuraHealingTransport
{
    private readonly HashSet<(string Job, string Resource)> ownedAuraResources = [];

    public void ConfigureAuraResources(IReadOnlyList<CombatAuraHealingRule> rules)
    {
        foreach (var rule in rules)
        {
            ownedAuraResources.Add((rule.Job, rule.ChannelResource));
            ownedAuraResources.Add((rule.Job, rule.PeriodicResource));
        }
    }
}

public sealed partial class CombatJobModelBridge
{
    public const string AuraProfile = "cn-2026.10.06-source-dynamic-aura-reference-v1";
    private sealed record AuraInput(CombatAuraHealingRule Rule, string Instance,
        ImmutableArray<CombatActorToken> Recipients, Vector3 Position, float Rotation)
    {
        internal bool ChannelEnded;
        internal (int Valid, int Inside)? SentGeometry;
    }

    private readonly record struct AuraStatus(string Instance, CombatActorToken Target, ushort Status);
    private readonly List<CombatAuraHealingRule> auraHealingRules = [];
    private readonly Dictionary<string, AuraInput> auraInputs = [];
    private readonly HashSet<string> retiredAuras = [];
    private readonly Dictionary<AuraStatus, double> auraStatuses = [];
    public IReadOnlyList<CombatAuraHealingRule> AuraHealingRules => auraHealingRules;
    public string? AuraHealingReason { get; private set; }
    public JsonElement ActiveAuras => snapshot.TryGetProperty("auras", out var rows) ? rows : default;

    private void InitializeAuraHealing()
    {
        var catalog = dispatch(new { op = "auraCatalog" });
        if (!catalog.GetProperty("Profile").ValueEquals(AuraProfile) ||
            !catalog.GetProperty("GameVersion").ValueEquals(profile.GameVersion) ||
            !catalog.GetProperty("SourceCommit").ValueEquals("a880ff8721bc1f159bbadb1b8276b428f72a6fd7"))
            throw new InvalidOperationException("Unreviewed dynamic aura profile");
        var rules = catalog.GetProperty("Rules").Deserialize<CombatAuraHealingRule[]>() ?? [];
        if (rules.Length == 0 || rules.Any(rule => !ValidAuraRule(rule)))
            throw new InvalidOperationException("Invalid dynamic aura contract");
        auraHealingRules.AddRange(rules.Where(rule => rule.Job == job && profile.Level >= rule.MinimumLevel));
        if (transport is ICombatAuraHealingTransport native) native.ConfigureAuraResources(auraHealingRules);
    }

    private static bool ValidAuraRule(CombatAuraHealingRule rule) =>
        CombatJobCatalog.Jobs.Any(candidate => candidate.Key == rule.Job) && rule.ActionId is > 0 and <= 65535 &&
        rule.MinimumLevel is >= 1 and <= 100 && rule.ChannelStatusId != 0 && rule.RecipientStatusId != 0 &&
        rule.Radius is > 0 and <= 50 && rule.Potency > 0 && rule.SpeedStat is "sks" or "sps" &&
        rule.RecipientDuration is > 0 and <= 120;

    private static bool InAuraRange(AuraInput input, CombatActorState owner, CombatActorState target) =>
        Vector3.Distance(owner.Position, target.Position) <= input.Rule.Radius + target.HitboxRadius;

    private object? PrepareAuraInput(CombatJobModelAction action, string origin, bool healing,
        IReadOnlyList<CombatActorToken> requested, IReadOnlyList<CombatActorToken> friends,
        CombatJobActionMetadata native, CombatActorState caster)
    {
        var rule = auraHealingRules.SingleOrDefault(r => r.ActionId == action.ActionId);
        if (rule == null) return null;
        if (!healing || native is not { HasTargetPermissions: true, CanTargetSelf: true, Range: 0, CastType: 7 } ||
            native.EffectRange != rule.Radius || transport is not ICombatAuraHealingTransport ||
            friends.Count is < 1 or > 8 || friends.Distinct().Count() != friends.Count || !friends.Contains(source) ||
            requested.Any(t => !friends.Contains(t)))
            throw new InvalidOperationException("Dynamic aura requires its reviewed self input, exact owned party roster and native radius; no recipient fallback");

        var input = new AuraInput(rule, Guid.NewGuid().ToString("N"), friends.ToImmutableArray(), caster.Position, caster.Rotation);
        var recipients = new object[input.Recipients.Length];
        for (var i = 0; i < recipients.Length; i++)
        {
            var token = input.Recipients[i];
            if (!friendlyParty.Contains(token) || !transport.TryRead(token, out var target, out _) ||
                target is not { PartyMember: true, Hostile: false })
                throw new InvalidOperationException("Dynamic aura requires an exact owned party roster.");
            var inside = caster.Alive && target.Alive && InAuraRange(input, caster, target);
            recipients[i] = new { token = token.InstanceId.ToString("N"), inside };
        }
        auraInputs.Add(origin, input);
        return new { instance = input.Instance, recipients };
    }

    private void SynchronizeAuraGeometry()
    {
        foreach (var input in auraInputs.Values)
        {
            if (retiredAuras.Contains(input.Instance)) continue;
            if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true })
            {
                RetireAura(input);
                continue;
            }
            ProjectAuraGeometry(input, owner);
        }
    }

    private void ProjectAuraGeometry(AuraInput input, CombatActorState owner)
    {
        int validMask = 0, insideMask = 0;
        for (var i = 0; i < input.Recipients.Length; i++)
        {
            var token = input.Recipients[i];
            if (!friendlyParty.Contains(token) || !transport.TryRead(token, out var target, out _) ||
                target is not { Alive: true, PartyMember: true, Hostile: false }) continue;
            validMask |= 1 << i;
            if (InAuraRange(input, owner, target)) insideMask |= 1 << i;
        }
        // A turn or step ends the channel even when nobody crosses the radius.
        var cancelChannel = !input.ChannelEnded && (owner.Position != input.Position || owner.Rotation != input.Rotation);
        var geometry = (validMask, insideMask);
        if (!cancelChannel && input.SentGeometry == geometry) return;
        var result = dispatch(new { op = "auraGeometry", id, instance = input.Instance,
            inside = RecipientIndices(insideMask), valid = RecipientIndices(validMask), cancelChannel });
        if (result.GetProperty("updated").GetBoolean()) input.SentGeometry = geometry;
    }

    private bool ApplyAuraApplication(JsonElement emitted)
    {
        var origin = Origin(emitted);
        var payload = emitted.GetProperty("args")[0];
        var aura = payload.GetProperty("aura");
        if (origin == null || !auraInputs.TryGetValue(origin, out var input) || !aura.GetProperty("profile").ValueEquals(AuraProfile) ||
            !aura.GetProperty("instance").ValueEquals(input.Instance) || payload.GetProperty("actionId").GetUInt32() != input.Rule.ActionId)
            throw new InvalidOperationException("Dynamic aura application lost its exact original input identity");
        if (retiredAuras.Contains(input.Instance) || cancelledInputs.Contains(origin) ||
            !ReleaseStatusInput(origin, input.Rule.ActionId, source)) return false;
        SynchronizeAuraStatuses();
        return true;
    }

    private void SynchronizeAuraStatuses()
    {
        if (Faulted || transport is not ICombatAuraHealingTransport native || !snapshot.TryGetProperty("auras", out var rows) ||
            rows.GetArrayLength() == 0 && auraStatuses.Count == 0) return;
        var now = snapshot.GetProperty("time").GetDouble();
        var wanted = new HashSet<AuraStatus>();
        foreach (var row in rows.EnumerateArray())
        {
            var origin = row.GetProperty("origin").GetString()!;
            if (!auraInputs.TryGetValue(origin, out var input) || !row.GetProperty("instance").ValueEquals(input.Instance))
                throw new InvalidOperationException("Dynamic aura state references another input lifetime");
            if (retiredAuras.Contains(input.Instance) || !row.GetProperty("applied").GetBoolean() ||
                !confirmedInputs.Contains(origin) || pendingInputs.Contains(origin)) continue;
            ProjectAuraStatuses(native, input, now, row, wanted);
        }
        foreach (var key in auraStatuses.Keys)
            if (!wanted.Contains(key)) RemoveAuraStatus(native, key);
    }

    private void ProjectAuraStatuses(ICombatAuraHealingTransport native, AuraInput input, double now,
        JsonElement row, HashSet<AuraStatus> wanted)
    {
        // A previous input can retain a HoT, but must never resume or cancel a later channel.
        if (!row.GetProperty("channel").GetBoolean()) input.ChannelEnded = true;
        if (!input.ChannelEnded)
            KeepAuraStatus(native, new(input.Instance, source, input.Rule.ChannelStatusId), now,
                row.GetProperty("remaining").GetDouble(), wanted);
        var lingering = false;
        foreach (var recipient in row.GetProperty("recipients").EnumerateArray())
        {
            var target = AuraRecipient(input, recipient);
            if (!recipient.GetProperty("valid").GetBoolean() || recipient.GetProperty("value").GetDecimal() <= 0) continue;
            var remaining = recipient.GetProperty("remaining").GetDouble();
            if (remaining > 0) lingering = true;
            KeepAuraStatus(native, new(input.Instance, target, input.Rule.RecipientStatusId), now, remaining, wanted);
        }
        if (input.ChannelEnded && !lingering) retiredAuras.Add(input.Instance);
    }

    private void KeepAuraStatus(ICombatAuraHealingTransport native, AuraStatus key, double now,
        double remaining, HashSet<AuraStatus> wanted)
    {
        if (!double.IsFinite(remaining) || remaining <= 0 || !transport.TryRead(key.Target, out var receiver, out _) ||
            receiver is not { Alive: true }) return;
        wanted.Add(key);
        var end = now + remaining;
        if (auraStatuses.TryGetValue(key, out var prior) && Math.Abs(prior - end) < .01)
        {
            if (native.PeriodicStatusState(source, key.Target, key.Status) != CombatPeriodicStatusState.Active)
                AuraHealingReason = "The actual owned aura status was removed; no healing until a later original refresh.";
            return;
        }
        if (!native.CanAttachGroundFieldStatus(source, key.Target, key.Status, out var reason))
        {
            AuraHealingReason = reason;
            return;
        }
        if (!native.AddGroundFieldStatus(source, key.Target, key.Status, (float)remaining))
            throw new InvalidOperationException("Dynamic aura status native confirmation failed without replay");
        auraStatuses[key] = end;
    }

    private static CombatActorToken AuraRecipient(AuraInput input, JsonElement row)
    {
        var index = row.GetProperty("index").GetInt32() - 1;
        if ((uint)index >= (uint)input.Recipients.Length ||
            !row.GetProperty("token").ValueEquals(input.Recipients[index].InstanceId.ToString("N")))
            throw new InvalidOperationException("Dynamic aura recipient identity changed");
        return input.Recipients[index];
    }

    private bool AuraRecipientAllowed(JsonElement potency, CombatActorToken target)
    {
        if (!potency.TryGetProperty("aura", out var tag) || tag.ValueKind != JsonValueKind.Object) return true;
        var origin = OriginOf(potency);
        if (origin == null || !auraInputs.TryGetValue(origin, out var input) || !tag.GetProperty("profile").ValueEquals(AuraProfile) ||
            !tag.GetProperty("instance").ValueEquals(input.Instance) || !tag.GetProperty("origin").ValueEquals(origin))
            throw new InvalidOperationException("Dynamic aura tick lost its source-confirmed recipient binding");
        return AuraRecipient(input, tag) == target && friendlyParty.Contains(target) && !retiredAuras.Contains(input.Instance) &&
            confirmedInputs.Contains(origin) && releasedSequences.Contains(origin) && transport is ICombatPeriodicTransport native &&
            native.PeriodicStatusState(source, target, input.Rule.RecipientStatusId) == CombatPeriodicStatusState.Active;
    }

    private void RemoveAuraStatus(ICombatGroundFieldTransport native, AuraStatus key)
    {
        native.RemoveGroundFieldStatus(source, key.Target, key.Status);
        auraStatuses.Remove(key);
    }

    private void RetireAura(AuraInput input)
    {
        if (!retiredAuras.Add(input.Instance)) return;
        dispatch(new { op = "retireAura", id, instance = input.Instance });
        if (transport is not ICombatGroundFieldTransport native) return;
        foreach (var key in auraStatuses.Keys)
            if (key.Instance == input.Instance) RemoveAuraStatus(native, key);
    }

    private void ClearAuras()
    {
        foreach (var input in auraInputs.Values) RetireAura(input);
    }
}
