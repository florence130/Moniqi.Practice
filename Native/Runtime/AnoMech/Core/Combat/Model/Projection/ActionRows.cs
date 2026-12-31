#nullable enable
using System.Collections.Generic;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // A limit break can revive the actor between frames. Resuming the source changes
    // its revision and MP, so do this before consulting either row cache or the engine.
    private bool PrepareActionRead()
    {
        Guard();
        SynchronizeDsrLeyLinesGeometry();
        return SourceDeathStateReason == null && !ResurrectionActionLocked;
    }

    private IReadOnlyList<CombatJobModelAction> ReadActions(uint? actionId, string? actionKey = null)
    {
        var canAct = PrepareActionRead();
        IEnumerable<JsonElement>? rows = null;
        if (actionId == null && actionKey != null && (priorityActionRows.HasValue || seatActionRows.HasValue) &&
            sourceRevision?.Invoke() is { } revision)
        {
            rows = priorityActionRows?.ExactKey(actionKey, revision, CaptureSelectedRecast)
                ?? seatActionRows?.ExactKey(actionKey, revision, CaptureSelectedRecast);
        }
        rows ??= SourceActions(actionId, actionKey).EnumerateArray();
        return ProjectActionRows(rows, canAct, actionId, actionKey);
    }

    private IReadOnlyList<CombatJobModelAction> ProjectActionRows(IEnumerable<JsonElement> rows, bool canAct,
        uint? actionId = null, string? actionKey = null)
    {
        // The source can reuse raw rows, but native movement, summon and resurrection
        // restrictions can change without a source tick. Never cache readiness.
        uint? scholarRow = null;
        var capacity = actionId != null || actionKey != null ? 1 : (rows as JsonElement[])?.Length ?? 0;
        var actions = new List<CombatJobModelAction>(capacity);
        foreach (var row in rows)
        {
            var input = InputActionId(row);
            if (input == 0 || actionId != null && input != actionId &&
                (!row.TryGetProperty("manualInputActionId", out var alias) || alias.GetUInt32() != actionId)) continue;
            var key = row.GetProperty("key");
            if (actionKey != null && !key.ValueEquals(actionKey)) continue;
            actions.Add(ProjectAction(row, actionKey ?? key.GetString()!, input, canAct, ref scholarRow));
        }
        return actions;
    }

    private static uint InputActionId(JsonElement row)
    {
        var id = row.GetProperty("id");
        if (id.ValueKind == JsonValueKind.Number) return id.GetUInt32();
        return row.TryGetProperty("nativeInputActionId", out var alias) && alias.ValueKind == JsonValueKind.Number
            ? alias.GetUInt32() : 0;
    }

    private CombatJobModelAction ProjectAction(JsonElement row, string key, uint input, bool canAct, ref uint? scholarRow)
    {
        var availability = row.GetProperty("availability");
        var resolved = row.GetProperty("resolvedAction").GetString();
        var helper = row.TryGetProperty("petCommandEffectActionId", out var pet) ? pet.GetUInt32() : 0u;
        var ready = canAct && resolved == key &&
            availability.GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0 &&
            FollowUpReady(input) && ScholarPetReady(key, helper, ref scholarRow) && MnkMovementDenial(key) == null;
        var recast = CaptureSelectedRecast && availability.TryGetProperty("capturedRecastTime", out var captured)
            ? captured : availability.GetProperty("cdRecastTime");
        var absolute = ActionFlag(row, "absoluteHealing");
        var layered = ActionFlag(row, "layeredBarrier");
        var healing = row.GetProperty("healingPotency").GetDecimal();
        var overTime = row.GetProperty("overTime");
        var area = IsAreaHeal(input, row.GetProperty("aoeHeal").GetBoolean(), absolute || layered || healing > 0, overTime);
        var (link, explicitLink) = FriendlyLinkFlags(input);
        return new CombatJobModelAction(key, input, ready,
            CastSeconds: availability.GetProperty("instantCast").GetBoolean() ? 0 : availability.GetProperty("castTime").GetSingle(),
            RecastSeconds: Math.Max(.6f, recast.GetSingle()),
            ManaCost: availability.GetProperty("capturedManaCost").GetUInt32(),
            Availability: availability.Clone(),
            Kind: row.GetProperty("kind").GetString()!,
            DamagePotency: row.GetProperty("damagePotency").GetDecimal(),
            HealingPotency: healing,
            AoeHeal: area,
            OverTime: overTime.Clone(),
            ComboReady: row.GetProperty("comboReady").GetBoolean(),
            ResolvedKey: resolved,
            HasCombo: row.GetProperty("hasCombo").GetBoolean(),
            HotbarEntry: row.GetProperty("hotbarEntry").GetBoolean(),
            GrantedResource: row.GetProperty("grantedResource").GetString(),
            CooldownKey: row.GetProperty("cdName").GetString(),
            SecondaryCooldownKey: row.GetProperty("secondaryCdName").GetString(),
            UnlockLevel: row.GetProperty("unlockLevel").GetInt32(),
            LevelResolvedKey: row.GetProperty("levelResolvedAction").GetString(),
            AbsoluteHealing: absolute,
            LayeredBarrier: layered,
            FriendlyLink: link,
            HitRecovery: ActionFlag(row, "hitRecovery"),
            PetCommandEffectActionId: helper,
            Dispel: ActionFlag(row, "dispel"),
            VitalState: ActionFlag(row, "vitalState"),
            DeathProtection: ActionFlag(row, "deathProtection"),
            Resurrection: ActionFlag(row, "resurrection"),
            MultiCenterHealing: FindMultiCenterHealingRule(input) != null,
            ExplicitFriendlyLink: explicitLink,
            ExplicitHealingPayload: HasExplicitHealingPayload(input),
            DynamicAuraHealing: ActionFlag(row, "dynamicAuraHealing"),
            ExplicitHitRecovery: ActionFlag(row, "explicitHitRecovery"));
    }

    private static bool ActionFlag(JsonElement row, string name) =>
        row.TryGetProperty(name, out var flag) && flag.GetBoolean();

    private bool IsAreaHeal(uint input, bool area, bool healing, JsonElement overTime)
    {
        if (area || CombatGroundEffectRules.Embedded.Placement(job, input, profile.Level)?.Kind == "periodic")
            return true;
        if (!healing)
            foreach (var effect in overTime.EnumerateArray())
            {
                if (!effect.GetProperty("healing").GetBoolean()) continue;
                healing = true;
                break;
            }
        return healing && NativeMetadata(input) is
            { HasTargetPermissions: true, CanTargetSelf: true, CastType: 2, EffectRange: > 0 };
    }

    private (bool Link, bool Explicit) FriendlyLinkFlags(uint action)
    {
        var linked = false;
        foreach (var (rule, _) in friendlyBindings.Values)
        {
            if (rule.ActionId != action) continue;
            if (rule.ExplicitOnly) return (true, true);
            linked = true;
        }
        return (linked, false);
    }

    private bool HasExplicitHealingPayload(uint action)
    {
        foreach (var rule in healingPayloadRules)
            if (rule.ActionId == action && rule.ExplicitOnly) return true;
        return false;
    }

    // A direct request can resolve to itself even after the base button has lost its follow-up.
    // Require the resource earned by the preceding weaponskill for both direct inputs and AI.
    private bool FollowUpReady(uint action) => (JobRotationProfile, action) switch
    {
        (CombatJobActionPolicy.DancerCombo100, 36985) => Resource("DANCE_OF_THE_DAWN_READY") > 0,
        (_, >= 34640 and <= 34643) when job == "VPR" => Resource("LEGACY_READY") == action - 34639,
        (_, 34644 or 34645) when job == "VPR" => Resource("UNCOILED_OGCD_READY") > 0,
        (_, 34636 or 34637) when job == "VPR" => Resource("COIL_OGCD_READY") > 0,
        (_, 34638 or 34639) when job == "VPR" => Resource("DEN_OGCD_READY") > 0,
        (_, 34634) when job == "VPR" => Resource("DEATH_RATTLE_READY") > 0,
        (_, 34635) when job == "VPR" => Resource("LAST_LASH_READY") > 0,
        _ => true,
    };
}
