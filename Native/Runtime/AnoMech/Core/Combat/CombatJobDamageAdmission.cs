#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly HashSet<string> periodicDamageInputs = [];
    private readonly HashSet<string> hostileDamageInputs = [];
    public int DeniedDamageTargets { get; private set; }
    public int UnresolvedDamageTargets { get; private set; }
    public string? DamageAdmissionReason { get; private set; }
    private CombatDamageCategory DamageCategory(JsonElement emitted, bool periodic, bool ground, bool auto, decimal potency)
        => periodic ? CombatDamageCategory.PeriodicTick : auto ? CombatDamageCategory.AutoAttack : ground ? CombatDamageCategory.Ground :
            potency == 0 && Origin(emitted) is { } origin && periodicDamageInputs.Contains(origin)
                ? CombatDamageCategory.PeriodicApplication : CombatDamageCategory.Direct;
    private bool HostileGrantBlocked(JsonElement resource)
    {
        if (!resource.TryGetProperty("grant", out var grant) || grant.ValueKind != JsonValueKind.Object ||
            grant.GetProperty("sequence").GetString() is not { } origin) return false;
        // Dismantle has an application delay but never produces a damage event.
        if (job == "MCH" && grant.GetProperty("actionId").GetUInt32() == 2887) return !IsInputCurrent(origin);
        if (!hostileDamageInputs.Contains(origin) ||
            !enemies.TryGetValue(resource.GetProperty("target").GetInt32(), out var target)) return false;
        try
        {
            return CombatDamageAdmission.Quote(transport, source, target, grant.GetProperty("actionId").GetUInt32(),
                periodicDamageInputs.Contains(origin) ? CombatDamageCategory.PeriodicApplication : CombatDamageCategory.Direct)
                .Decision.State != CombatDamageAdmissionState.Allowed;
        }
        catch { return true; }
    }
    private void ReportBlockedDamage(CombatDamageAdmissionQuote quote, Guid execution, uint sequence = 0, uint health = 0)
    {
        if (quote.Decision.State == CombatDamageAdmissionState.Denied) DeniedDamageTargets++;
        else UnresolvedDamageTargets++;
        DamageAdmissionReason = quote.Decision.Reason;
        completed(new(execution, quote.Decision.State == CombatDamageAdmissionState.Denied ? "denied" : "unsupported",
            quote.Decision.Reason, HealthBefore: health, HealthAfter: health, GlobalSequence: sequence,
            ResponseEmissionStarted: sequence != 0, FormulaRevision: Revision, Calibration: "damage-admission-reference",
            ActionId: quote.ActionId, SourceEntityId: source.EntityId, TargetEntityId: quote.Target.EntityId));
    }
}
