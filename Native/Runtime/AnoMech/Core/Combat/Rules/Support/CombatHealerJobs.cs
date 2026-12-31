using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed record CombatHealerJob(uint JobId, string Category, uint TraitId);

public static class CombatHealerJobs
{
    public static CombatHealerJob? Find(uint jobId) => jobId switch
    {
        24 => new(24, "WHM", 26),
        28 => new(28, "SCH", 69),
        33 => new(33, "AST", 125),
        40 => new(40, "SGE", 369),
        _ => null,
    };

    public static bool Matches(uint jobId, CombatHealerJob? definition) =>
        definition != null && Find(jobId) is { } expected && expected == definition;

    public static bool CanProject605(uint currentJob, uint capturedJob, int levelSync, int itemLevelSync) =>
        currentJob == capturedJob && Find(currentJob) != null && levelSync == 90 && itemLevelSync == 605;

    public static string? ActionRejection(uint jobId, uint capturedJob, int level, bool playerAction,
        bool jobMember, int requiredLevel, CombatActionSpec? spec, IReadOnlyDictionary<uint, int> globals,
        IReadOnlyCollection<string>? coveredSecondaryEffects = null)
    {
        if (Find(jobId) == null || capturedJob != jobId) return "Current job has no matching captured healer profile.";
        if (level != 90 || !globals.TryGetValue(68, out var macroJob) || macroJob != jobId ||
            !globals.TryGetValue(72, out var macroLevel) || macroLevel != level)
            return "Actual tooltip globals, job and captured level do not match.";
        if (!playerAction || !jobMember || requiredLevel > level) return "Installed Action is unavailable to the current job/level.";
        if (spec is not { CastType: 1, EffectRange: 0, Effects.Length: 1 })
            return "No complete selected-target direct effect is defined; AoE, periodic effects and additional mechanics are unsupported.";
        if (CombatSecondaryEffects.Rejection(spec, coveredSecondaryEffects) is { } secondaryRejection) return secondaryRejection;
        var effect = spec.Effects[0];
        if (effect.Kind is not (CombatEffectKind.Damage or CombatEffectKind.Heal) || effect.TargetRule != "selected" ||
            effect.DurationSeconds != null || effect.TickIntervalSeconds != null || effect.RequiredComboActionId != null || spec.ComboActionId != 0)
            return "The action requires unsupported periodic, combo or target rules.";
        return effect.TryResolvePotency(globals, out _, out var reason) ? null : reason;
    }
}
