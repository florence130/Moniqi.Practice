#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public IReadOnlyList<CombatJobConfirmedGrant> ConfirmedGrants()
    {
        if (Faulted || SourceDeathStateReason != null) return [];
        ValidatePartner();
        var grants = new List<CombatJobConfirmedGrant>();
        foreach (var row in snapshot.GetProperty("resources").EnumerateArray())
            AppendGrant(grants, row, hostile: false);
        foreach (var row in snapshot.GetProperty("debuffs").EnumerateArray())
            AppendGrant(grants, row, hostile: true);
        AppendBrotherhoodProjections(grants);
        return grants;
    }

    private void AppendGrant(List<CombatJobConfirmedGrant> grants, JsonElement row, bool hostile)
    {
        if (!row.TryGetProperty("grant", out var grant) || grant.ValueKind != JsonValueKind.Object ||
            grant.GetProperty("sequence") is not { ValueKind: JsonValueKind.String } sequence ||
            sequence.GetString() is not { } origin || !HasConfirmedPlannedInput(origin) || pendingInputs.Contains(origin) ||
            !hostile && previousLifeInputs.Contains(origin)) return;
        var remaining = row.GetProperty("remaining");
        if (remaining.ValueKind != JsonValueKind.Number || remaining.GetDouble() is not > 0 ||
            row.GetProperty("value").GetDecimal() <= 0 || !hostile && !row.GetProperty("enabled").GetBoolean()) return;

        var key = row.GetProperty("key").GetString()!;
        if (!hostile && (OwnedEnemyAreaResource(row) || OwnsDsrLeyLinesResource(row) ||
            CombatConditionalHealingRules.Embedded.Owns(job, key))) return;
        if (!inputActions.TryGetValue(origin, out var action)) return;
        var actionId = grant.GetProperty("actionId").GetUInt32();
        var defense = hostile ? null : CombatPartyMitigationRules.Embedded.Find(job, actionId, key, profile.Level);
        var encounter = hostile || EncounterPartyDefenseProfile == null ? null : CombatEncounterPartyDefense.Find(key, actionId);
        var status = encounter?.StatusId ?? defense?.StatusId ?? GrantStatus(row, grant, key);
        if (status == 0) return;

        var scope = GrantScope(hostile, defense != null || encounter != null, action, key);
        var recipients = GrantRecipients(row, scope, origin);
        if (recipients == null) return;
        var rangeChecked = false;
        if (scope == "party" && releaseRecipients.TryGetValue(origin, out var released) && released.Action == actionId)
        {
            recipients = recipients.Where(released.Members.Contains).ToArray();
            rangeChecked = true;
        }
        var stacks = grant.TryGetProperty("partyStacks", out var count) ? count.GetInt32() : (int)row.GetProperty("value").GetDecimal();
        var result = new CombatJobConfirmedGrant(origin, actionId, status, stacks, remaining.GetDouble(),
            grant.GetProperty("revision").GetInt64(), scope, recipients, key, profile.Level,
            encounter == null ? null : EncounterPartyDefenseProfile) { RangeCheckedAtRelease = rangeChecked };
        grants.Add(result);
        if (job == "DNC" && key is "STANDARD_FINISH" or "DEVILMENT" &&
            partnerBinding?.RecipientFor(origin) is { } partner && SameRecipientLife(origin, partner))
            grants.Add(result with { Scope = "partner", Recipients = [partner], SourceKey = key + ":partner" });
    }

    private ushort GrantStatus(JsonElement row, JsonElement grant, string key)
    {
        if (grant.TryGetProperty("partyStatusId", out var partyStatus) && partyStatus.ValueKind == JsonValueKind.Number)
            return partyStatus.GetUInt16();
        if (nativeData?.Status(job, CombatJobNativeData.GrantedStatusKey(job, key, grant)) is { } native) return native;
        var status = row.GetProperty("statusId");
        return status.ValueKind == JsonValueKind.Number ? status.GetUInt16() : (ushort)0;
    }

    private string GrantScope(bool hostile, bool partyDefense, string action, string key)
    {
        if (hostile) return "enemy";
        if (partyDefense || PartyGrantActions.Contains(action) && (action != "STARRY_MUSE" || key == "STARRY_MUSE"))
            return "party";
        if (action is "THE_BALANCE" or "THE_SPEAR" || action == "AQUAVEIL" && UsesSelectedAquaveil)
            return "selected";
        return "self";
    }

    private IReadOnlyList<CombatActorToken>? GrantRecipients(JsonElement row, string scope, string origin)
    {
        if (scope == "enemy")
        {
            if (!enemies.TryGetValue(row.GetProperty("target").GetInt32(), out var enemy) || enemy == source ||
                HostileGrantBlocked(row)) return null;
            return [enemy];
        }
        IReadOnlyList<CombatActorToken> recipients = scope switch
        {
            "party" => inputParties[origin],
            "selected" => friendlySequences[origin],
            _ => [source]
        };
        return friendlyLives.ContainsKey(origin)
            ? recipients.Where(target => SameRecipientLife(origin, target)).ToArray()
            : recipients;
    }

    private static readonly HashSet<string> PartyGrantActions = new(StringComparer.Ordinal)
    {
        "ARCANE_CIRCLE", "BATTLE_LITANY", "BATTLE_VOICE", "BROTHERHOOD",
        "DIVINATION", "EMBOLDEN", "RADIANT_FINALE", "SEARING_LIGHT",
        "STARRY_MUSE", "TECHNICAL_FINISH", "SINGLE_TECHNICAL_FINISH", "DOUBLE_TECHNICAL_FINISH",
        "TRIPLE_TECHNICAL_FINISH", "QUADRUPLE_TECHNICAL_FINISH", "WANDERERS_MINUET", "THE_WANDERERS_MINUET",
        "MAGES_BALLAD", "ARMYS_PAEON", "MANTRA",
    };
}
