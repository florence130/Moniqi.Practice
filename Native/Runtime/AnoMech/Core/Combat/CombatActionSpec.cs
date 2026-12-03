using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public enum CombatEffectKind { Damage, Heal, DamageOverTime, HealOverTime, Shield }
public enum CombatDataConfidence { Unknown, ClientDescription, ClientSheet, ObservedSample }

public sealed record CombatSource(string GameVersion, string Sheet, uint RowId, string Field, string RawExpression);

public sealed record CombatSecondaryEffectSpec(string Key, CombatSource Source);

public static class CombatSecondaryEffects
{
    public const string CureFreecure = "cure-freecure-v1";
    public const string UnknownDescription = "unsupported-description-tail-v1";
    public const string CureFreecureDescription = "<if([gnum72>=32],<if([gnum68==6],\n追加效果（发动几率15%）：令下次发动的救疗不消耗魔力\n持续时间：15秒,<if([gnum68==24],\n追加效果（发动几率15%）：令下次发动的救疗不消耗魔力\n持续时间：15秒,)>)>,)>";

    public static string DescriptionKey(uint actionId, string normalizedTail) =>
        actionId == 120 && normalizedTail == CureFreecureDescription ? CureFreecure : UnknownDescription;

    public static string? Rejection(CombatActionSpec action, IReadOnlyCollection<string>? covered)
    {
        var components = action.SecondaryEffects;
        if (components == null || components.Length == 0) return null;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in components)
        {
            if (component == null || component.Source == null || component.Source.RowId != action.ActionId ||
                string.IsNullOrWhiteSpace(component.Source.GameVersion) || component.Source.Sheet != "ActionTransient" ||
                component.Source.Field != "Description" || string.IsNullOrWhiteSpace(component.Source.RawExpression) ||
                !keys.Add(component.Key)) return "Secondary-effect provenance or identity is incomplete or duplicated.";
            if (component.Key != CureFreecure || DescriptionKey(action.ActionId, component.Source.RawExpression) != component.Key)
                return "An unreviewed additional description cannot be admitted as a primary-only response.";
            if (action.Effects.Length != 1 || component.Source.GameVersion != action.Effects[0].Source.GameVersion)
                return "Primary and secondary effects have mismatched source versions.";
            if (covered == null || !covered.Contains(component.Key))
                return "The action's additional effect has no active runtime coverage: " + component.Key;
        }
        return null;
    }
}

public sealed record CombatEffectSpec(
    CombatEffectKind Kind,
    string PotencyExpression,
    CombatDataConfidence Confidence,
    CombatSource Source,
    uint? RequiredComboActionId = null,
    float? DurationSeconds = null,
    float? TickIntervalSeconds = null,
    string TargetRule = "selected",
    string[]? UnresolvedConditions = null)
{
    public bool TryResolvePotency(IReadOnlyDictionary<uint, int> globalNumbers, out int potency, out string reason)
    {
        potency = 0;
        if (Confidence is CombatDataConfidence.Unknown or CombatDataConfidence.ObservedSample)
        { reason = "No source-backed potency definition"; return false; }
        if (UnresolvedConditions is { Length: > 0 })
        { reason = string.Join("; ", UnresolvedConditions); return false; }
        return PotencyExpressionEvaluator.TryEvaluate(PotencyExpression, globalNumbers, out potency, out reason);
    }
}

public sealed record CombatActionSpec(
    uint ActionId, string Name, CombatEffectSpec[] Effects,
    int Range, byte CastType, byte EffectRange,
    bool CanTargetSelf, bool CanTargetParty, bool CanTargetHostile,
    uint ComboActionId, bool FullActionModelled, string[] RemainingGaps,
    CombatSecondaryEffectSpec[]? SecondaryEffects = null);

public sealed class CombatActionCatalog
{
    private readonly Dictionary<uint, CombatActionSpec> actions;
    public CombatActionCatalog(IEnumerable<CombatActionSpec> definitions)
    {
        actions = new();
        foreach (var spec in definitions)
        {
            if (spec.ActionId == 0 || !actions.TryAdd(spec.ActionId, spec)) throw new ArgumentException("Duplicate or zero action ID");
            if (spec.Effects.Any(effect => effect.Source.RowId != spec.ActionId)) throw new ArgumentException("Effect provenance belongs to another action");
        }
    }
    public bool TryGet(uint actionId, out CombatActionSpec? spec) => actions.TryGetValue(actionId, out spec);
    public int Count => actions.Count;
    public static CombatActionCatalog FromJson(string json) => new(JsonSerializer.Deserialize<CombatActionSpec[]>(json) ?? throw new ArgumentException("Missing action definitions"));
}
