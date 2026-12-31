#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void SynchronizeJobState()
    {
        if (SourceDeathStateReason != null) return;
        SynchronizeEnemyAreaMitigation();
        SynchronizeDeathProtection();
        SynchronizeVitalEffects();
        SynchronizeFieldStatuses();
        SynchronizePetCommandEffects();
        SynchronizeHealingPayloadStatuses();
        SynchronizeAuraStatuses();
        ApplyConditionalHealing();
        AdvanceRekindle();
        if (cosmos != null && snapshot.GetProperty("time").GetDouble() >= cosmos.End)
            FinishCosmos();
        ApplyLayeredBarriers();
        ApplyDsrBenisons();
        SynchronizeDsrTemperance();
        SynchronizeDsrLeyLinesStatuses();
        ApplyPercentBarriers();
        // The source predicts instant actions before the native response confirms them.
        if (pendingInputs.Count != 0 && DsrLeyLinesProfile == null) return;
        if (Faulted || nativeData == null || transport is not ICombatJobStateTransport mirror) return;

        var state = snapshot;
        var resources = state.GetProperty("resources");
        var hiddenResources = HiddenRows(resources, hostile: false);
        var hiddenDebuffs = HiddenRows(state.GetProperty("debuffs"), hostile: true);
        BindProjectedRecipients(resources);
        if (mirror is OwnedWorldCombatTransport owned)
            owned.SynchronizeVisibleJobState(source, job, state, nativeData, enemies, friendlyEffects,
                hiddenResources, hiddenDebuffs, SameRecipientLife);
        else
            mirror.SynchronizeJobState(source, job, SanitizeJobState(state, hiddenResources, hiddenDebuffs),
                nativeData, enemies, friendlyEffects);

        if (localPlayer && job == "AST" && ManualTargeting) SynchronizeLightspeed();
        if (CanPresentJobGauge && transport is OwnedWorldCombatTransport) Natives.UserActions.PresentJobGauge(this);
        SynchronizeMnkFeintGrant();
        SynchronizeMeleeUtilities();
        SynchronizeRoleResistance();
    }

    // Freeze both masks before presenting any status. Most snapshots need no mask allocation.
    private bool[]? HiddenRows(JsonElement rows, bool hostile)
    {
        bool[]? hidden = null;
        var index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            if (HideProjectedRow(row, hostile))
                (hidden ??= new bool[rows.GetArrayLength()])[index] = true;
            ++index;
        }
        return hidden;
    }

    private bool HideProjectedRow(JsonElement row, bool hostile)
    {
        if (DsrDragoonNativeResourceUnconfirmed(row)) return true;
        if (row.TryGetProperty("grant", out var grant) && grant.ValueKind == JsonValueKind.Object &&
            grant.GetProperty("sequence").GetString() is { } origin && !CanProjectGrant(origin, hostile)) return true;
        return hostile
            ? HostileGrantBlocked(row) || OriginalHostileGrantBlocked(row)
            : PreviousLifeGrant(row) || OwnedEnemyAreaResource(row) || OwnsDsrLeyLinesResource(row);
    }

    private bool CanProjectGrant(string sequence, bool hostile)
    {
        if (!confirmedInputs.Contains(sequence))
            return !hostile && completedSourceInputs.Contains(sequence) && !cancelledInputs.Contains(sequence);
        if (selectedSummoner || TankStatusProfile != null || DsrHealerSupportProfile != null || DsrLeyLinesProfile != null)
            return !cancelledInputs.Contains(sequence);
        return true;
    }

    private bool UsesSelectedAquaveil => DsrHealerSupportProfile != null || JobRotationProfile == CombatWhiteMageActionPolicy.Level100;

    private void BindProjectedRecipients(JsonElement rows)
    {
        if (TankStatusProfile != null && job == "PLD")
            friendlyEffects["INTERVENTION"] = SelectedGrantRecipients(rows, "INTERVENTION", 7382);
        if (roleDebuff is { } debuff)
            friendlyEffects[debuff.Resource] = RoleDebuffRecipients(rows, debuff.Resource, debuff.Action);
        if (UsesSelectedAquaveil)
            friendlyEffects["AQUAVEIL"] = SelectedGrantRecipients(rows, "AQUAVEIL");
    }

    private IReadOnlyList<CombatActorToken> SelectedGrantRecipients(JsonElement rows, string key, uint? action = null)
    {
        foreach (var row in rows.EnumerateArray())
        {
            if (!row.GetProperty("key").ValueEquals(key)) continue;
            if (row.TryGetProperty("grant", out var grant) && grant.ValueKind == JsonValueKind.Object &&
                (!action.HasValue || grant.GetProperty("actionId").GetUInt32() == action) &&
                grant.GetProperty("sequence").GetString() is { } origin && HasConfirmedPlannedInput(origin) &&
                friendlySequences.TryGetValue(origin, out var recipients)) return recipients;
            break;
        }
        return [];
    }

    // The source stores role debuffs on the user, but only the confirmed hostile target receives them.
    private IReadOnlyList<CombatActorToken> RoleDebuffRecipients(JsonElement rows, string key, uint action)
    {
        if (roleDebuffInput is not { } input || !HasConfirmedPlannedInput(input.Sequence) ||
            !transport.TryRead(input.Target, out var target, out _) || target is not { Alive: true, Hostile: true }) return [];
        foreach (var row in rows.EnumerateArray())
            if (row.GetProperty("key").ValueEquals(key) && row.TryGetProperty("grant", out var grant) &&
                grant.ValueKind == JsonValueKind.Object && grant.GetProperty("actionId").GetUInt32() == action &&
                grant.GetProperty("sequence").ValueEquals(input.Sequence)) return [input.Target];
        return [];
    }

    // Other transports still receive a sanitized snapshot, never the raw hidden rows.
    internal static JsonElement SanitizeJobState(JsonElement state, bool[]? hiddenResources, bool[]? hiddenDebuffs)
    {
        if (hiddenResources == null && hiddenDebuffs == null) return state;
        static object Visible(JsonElement row, bool hidden) => !hidden ? row : row.EnumerateObject().ToDictionary(
            p => p.Name, p => p.Name is "value" or "remaining" ? JsonSerializer.SerializeToElement(0) : p.Value);
        return JsonSerializer.SerializeToElement(new
        {
            resources = state.GetProperty("resources").EnumerateArray().Select((row, i) => Visible(row, hiddenResources?[i] == true)),
            debuffs = state.GetProperty("debuffs").EnumerateArray().Select((row, i) => Visible(row, hiddenDebuffs?[i] == true))
        });
    }
}
