#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly HashSet<string> dsrTemperanceApplications = [];
    private bool Temperance80 => job == "WHM" && UsesLevel80JobRules;
    private bool Temperance100 => job == "WHM" && profile.Level == 100 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true };
    private bool HasTemperanceProfile => DsrHealerSupportProfile != null || Temperance80 || Temperance100;
    private void SynchronizeDsrTemperance()
    {
        if (!HasTemperanceProfile || disposed || Faulted || SourceDeathStateReason != null ||
            transport is not ICombatDsrTemperanceTransport native) return;
        var resource = snapshot.GetProperty("resources").EnumerateArray().SingleOrDefault(r => r.GetProperty("key").GetString() == "TEMPERANCE");
        if (resource.ValueKind != JsonValueKind.Object || !resource.GetProperty("enabled").GetBoolean() ||
            resource.GetProperty("value").GetDecimal() != 1 || resource.GetProperty("remaining").ValueKind != JsonValueKind.Number ||
            resource.GetProperty("remaining").GetDouble() is not > 0 ||
            !resource.TryGetProperty("grant", out var grant) || grant.ValueKind != JsonValueKind.Object ||
            grant.GetProperty("sequence").GetString() is not { } origin || dsrTemperanceApplications.Contains(origin) ||
            grant.GetProperty("actionId").GetUInt32() != CombatDsrTemperanceRules.Action ||
            !inputActions.TryGetValue(origin, out var action) || action != "TEMPERANCE" ||
            !confirmedInputs.Contains(origin) || pendingInputs.Contains(origin) || cancelledInputs.Contains(origin) || previousLifeInputs.Contains(origin) ||
            !nativeInputGlobals.TryGetValue(origin, out var receipt) || receipt == 0 ||
            !inputParties.TryGetValue(origin, out var party)) return;
        dsrTemperanceApplications.Add(origin);
        bool Current() => !disposed && !Faulted && SourceDeathStateReason == null &&
            confirmedInputs.Contains(origin) && !cancelledInputs.Contains(origin) && !previousLifeInputs.Contains(origin) &&
            nativeInputGlobals.TryGetValue(origin, out var current) && current == receipt;
        var confirmed = new CombatJobConfirmedGrant(origin, CombatDsrTemperanceRules.Action,
            CombatDsrTemperanceRules.ProviderStatus, 1, resource.GetProperty("remaining").GetDouble(),
            grant.GetProperty("revision").GetInt64(), "self", [source], "TEMPERANCE", profile.Level,
            Temperance80 ? CombatDsrTemperanceRules.Profile80 :
            Temperance100 ? CombatDsrTemperanceRules.Profile100 : CombatDsrTemperanceRules.Profile90);
        native.BeginDsrTemperance(source, confirmed, receipt, party.Where(t => SameRecipientLife(origin, t)).ToArray(), Current);
    }

    internal bool HasDsrTemperanceCoverage(string sequence, double untilWorldTime, IReadOnlyList<uint> requiredEntities)
        => DsrHealerSupportProfile != null && !disposed && !Faulted && SourceDeathStateReason == null &&
            transport is ICombatDsrTemperanceTransport native && native.DsrTemperanceCovers(source, sequence, untilWorldTime, requiredEntities);

    public object? DsrTemperanceSnapshot => DsrHealerSupportProfile != null && transport is ICombatDsrTemperanceTransport native
        ? native.DsrTemperanceSnapshot(source) : null;
    private void ClearDsrTemperance()
    {
        if (transport is ICombatDsrTemperanceTransport native) native.ClearDsrTemperance(source);
        dsrTemperanceApplications.Clear();
    }
}
