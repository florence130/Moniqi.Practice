#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // Presentation-only descriptors. The model already owns the grants, duration and potency.
    private static CombatGroundEffectRule Indicator(string job, string resource, string key, uint action, float radius, string kind) =>
        new(job, resource, key, action, "", 0, "", 0, 90, 0, radius, kind);

    private static readonly CombatGroundEffectRule LeyBoundary = Indicator("BLM", "LEY_LINES", "LEY_LINES",
        CombatDsrLeyLinesRules.Action, CombatDsrLeyLinesRules.Radius, "ley");
    private static readonly CombatGroundEffectRule LandscapeBoundary = Indicator("PCT", "INSPIRATION", "STARRY_MUSE", 34675, 7.5f, "landscape");
    internal static readonly CombatGroundEffectRule ShadowCharges = Indicator("NIN", "BUNSHIN", "BUNSHIN", 16493, 0, "bunshin");
    private static readonly CombatGroundEffectRule Slipstream = Indicator("SMN", "SLIPSTREAM", "SLIPSTREAM", 25837, 0, "damage");
    private static readonly CombatGroundEffectRule[] SelfFields =
    [
        LandscapeBoundary,
        Indicator("RPR", "THRESHOLD", "HELLS_INGRESS", 24401, .75f, "return"),
        Indicator("RPR", "THRESHOLD", "HELLS_EGRESS", 24402, .75f, "return"),
        Indicator("NIN", "DOTON", "DOTON", 2270, 0, "damage"),
        Indicator("NIN", "DOTON", "DOTON_CHI", 18880, 0, "damage")
    ];

    internal static CombatGroundEffectRule? RoomGroundRule(string job, uint action, byte level)
    {
        if (CombatGroundEffectRules.Embedded.Placement(job, action, level) is { } placement) return placement;
        var rule = action switch
        {
            3639 => CombatGroundEffectRules.Salt,
            CombatDsrLeyLinesRules.Action => LeyBoundary,
            16493 => ShadowCharges,
            25837 => Slipstream,
            _ => Array.Find(SelfFields, field => field.PlacementAction == action)
        };
        return rule?.Job == job && rule.MinimumLevel <= level ? rule : null;
    }

    private GroundPlacement? ManualSelfField(string sequence)
    {
        if (!ManualTargeting) return null;
        var action = inputActions[sequence];
        var rule = Array.Find(SelfFields, field => field.Job == job && field.PlacementKey == action);
        if (rule?.Kind == "damage") rule = DamageBoundary(rule);
        if (rule == null || !transport.TryRead(source, out var caster, out _) || caster is not { Alive: true }) return null;
        // Capture before movement. Doton has a periodic payload but no required direct hit.
        if (rule.Kind == "damage") statusInputs[sequence] = (rule.PlacementAction, source);
        return new(rule, Guid.NewGuid().ToString("N"), sequence, caster.Position);
    }

    private CombatGroundEffectRule? DamageBoundary(CombatGroundEffectRule indicator) =>
        NativeMetadata(indicator.PlacementAction) is { EffectRange: > 0 } row
            ? indicator with { HealingRadius = row.EffectRange } : null;

    private void CaptureSlipstreamImpact(JsonElement potency)
    {
        // Sample the original primary at impact, before the direct hit can retire it. A
        // failed cast never confirms this placement. Ticks cannot move it with the enemy.
        if (!ManualTargeting || job != "SMN" || !potency.GetProperty("skill").ValueEquals("SLIPSTREAM") ||
            potency.TryGetProperty("overTime", out var tick) && tick.ValueKind == JsonValueKind.String ||
            OriginOf(potency) is not { } origin || confirmedInputs.Contains(origin) ||
            !directTargetSnapshots.TryGetValue(origin, out var cast) || cast is not { Confirmed: true, Action: 25837 } ||
            !cast.Targets.ContainsValue(cast.Primary) || !transport.TryRead(cast.Primary, out var target, out _) ||
            target is not { Alive: true, Hostile: true, Targetable: true } ||
            DamageBoundary(Slipstream) is not { } rule) return;
        pendingGroundPlacements.TryAdd(origin, new(rule, Guid.NewGuid().ToString("N"), origin, target.Position));
    }

    private GroundPlacement? ManualDamageField(JsonElement potency)
    {
        if (!ManualTargeting || !potency.TryGetProperty("overTime", out var tick) || tick.ValueKind != JsonValueKind.String ||
            tick.GetString() is not ("DOTON" or "SLIPSTREAM") || OriginOf(potency) is not { } origin ||
            pendingInputs.Contains(origin) || cancelledInputs.Contains(origin)) return null;

        // Doton can tick synchronously on application. CompleteInput drains that tick
        // before its normal status release. Use the same receipt path exactly once.
        if (tick.ValueEquals("DOTON") && pendingGroundPlacements.TryGetValue(origin, out var pending) &&
            pending.Rule.Resource == "DOTON" && GroundOwnerCurrent(pending) && !releasedSequences.Contains(origin) &&
            statusInputs.TryGetValue(origin, out var status) && status.Action == pending.Rule.PlacementAction &&
            status.Target == source && sequences.TryGetValue(origin, out var input) && input.Accepted)
        {
            if (!ReleaseStatusInput(origin, status.Action, source)) return null;
            statusInputs.Remove(origin);
        }
        return groundPlacements.TryGetValue(tick.GetString()!, out var zone) && zone.Origin == origin &&
            confirmedInputs.Contains(origin) && GroundOwnerCurrent(zone) ? zone : null;
    }

    // Keep the initial Slipstream hit on its original targets. Only the periodic payload
    // may use current occupants, once per placement and application time.
    private IEnumerable<(JsonElement Entry, CombatActorToken? Victim)> FieldApplications(
        JsonElement entries, bool remap, Vector3 centre, float radius, JsonElement potency, bool periodicDamage)
    {
        if (periodicDamage && ManualTargeting && job == "MCH" && potency.GetProperty("skill").ValueEquals("FLAMETHROWER"))
            return FlamethrowerApplications(entries, potency);
        if (!periodicDamage || !ManualTargeting || !potency.TryGetProperty("overTime", out var tick) ||
            tick.ValueKind != JsonValueKind.String || tick.GetString() is not ("DOTON" or "SLIPSTREAM"))
            return FieldApplications(entries, remap, centre, radius);

        // TryGroundEvent has already handled synchronous Doton confirmation. A missing
        // or superseded placement must never fall back to the original enemy slots.
        if (entries.GetArrayLength() == 0 || !groundPlacements.TryGetValue(tick.GetString()!, out var field) ||
            field.Rule.Kind != "damage" || field.Origin != OriginOf(potency) || !confirmedInputs.Contains(field.Origin) ||
            !GroundOwnerCurrent(field) || !(field.DamageTicks ??= []).Add(potency.GetProperty("applicationTime").GetDouble()))
            return [];
        return FieldApplications(entries, true, field.Position, field.Rule.HealingRadius);
    }

    private int IndicatorStacks(string resource, out string? origin)
    {
        origin = null;
        foreach (var row in snapshot.GetProperty("resources").EnumerateArray())
        {
            if (!row.GetProperty("key").ValueEquals(resource)) continue;
            // Leaving a landscape disables Inspiration without consuming the field.
            if (row.GetProperty("value").GetDecimal() <= 0 ||
                row.TryGetProperty("remaining", out var time) && time.ValueKind == JsonValueKind.Number && time.GetDouble() <= 0 ||
                !row.TryGetProperty("grant", out var grant) || grant.ValueKind != JsonValueKind.Object) return 0;
            origin = grant.GetProperty("sequence").GetString();
            return (int)row.GetProperty("value").GetDecimal();
        }
        return 0;
    }

    private void SynchronizeLeyBoundary()
    {
        if (!ManualTargeting || DsrLeyLinesProfile == null || transport is not OwnedWorldCombatTransport native) return;
        var previous = groundPlacements.GetValueOrDefault(LeyBoundary.Resource);
        foreach (var field in leyLineInputs.Values)
        {
            if (!field.Applied || field.Retired || !native.TryLeyCenter(source, field.Instance, out var point)) continue;
            if (previous?.Instance == field.Instance && previous.Position == point) return;
            if (previous != null) RetirePlacement(previous);
            groundPlacements[LeyBoundary.Resource] = new(LeyBoundary, field.Instance, field.Origin, point);
            return;
        }
        if (previous != null) RetirePlacement(previous);
    }

    private GroundPresentation? bunshinIndicator;
    private void SynchronizeBunshinIndicator()
    {
        if (!ManualTargeting || job != "NIN" || BunshinProfileId == null || transport is not OwnedWorldCombatTransport native) return;
        var count = IndicatorStacks("BUNSHIN", out var origin);
        if (count <= 0 || origin == null || !confirmedInputs.Contains(origin) || cancelledInputs.Contains(origin) ||
            !IsInputCurrent(origin) || !transport.TryRead(source, out var actor, out _) || actor is not { Alive: true })
        {
            bunshinIndicator?.Dispose();
            bunshinIndicator = null;
            return;
        }
        bunshinIndicator ??= native.ShowGround(source, ShadowCharges, actor.Position, (byte)profile.Level, reason => GroundEffectReason = reason);
        bunshinIndicator?.SetShadowCharges(count);
    }
}
