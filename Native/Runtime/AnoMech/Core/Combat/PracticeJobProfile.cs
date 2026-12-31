using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace AnoMech.Core.Combat;

/// <summary>Explicit local practice benchmark, not a capture of the player's server equipment or proof of complete job support.</summary>
public sealed record PracticeJobProfile(uint JobId, int Level, CombatNumericProfile Profile,
    IReadOnlyDictionary<uint, int> Globals, int SpellSpeed, int SkillSpeed, int Piety,
    int Vitality, uint MaxHealth, uint MaxMana, string Source)
{
    public bool NativeValidated => false;
    public bool FullJobImplemented => false;

    // Only the immutable single-job baselines are shared. Actual gear and party bonuses belong to each run.
    private static readonly ConcurrentDictionary<(uint Job, int Level), PracticeJobProfile?> Benchmarks = new();

    internal static bool Supports(uint jobId, int level) => level is 80 or 90 && CombatJobCatalog.Find(jobId) != null;

    public static bool TryGet(uint jobId, int level, [NotNullWhen(true)] out PracticeJobProfile? profile)
    {
        profile = Supports(jobId, level)
            ? Benchmarks.GetOrAdd((jobId, level), static key => BuildBenchmark(key.Job, key.Level))
            : null;
        return profile != null;
    }

    private static PracticeJobProfile? BuildBenchmark(uint jobId, int level)
    {
        if (level == 80)
            return CombatGear475.For(jobId, [jobId]).Practice;
        if (!NpcCombatPresets.TryGet(jobId, out var preset) || preset is not { Profile.Level: 90, MaxHealth: > 0 })
            return null;
        var globals = ImmutableDictionary<uint, int>.Empty.Add(68, (int)jobId).Add(72, level);
        return new(jobId, level, preset.Profile, globals, preset.SpellSpeed, preset.SkillSpeed, preset.Piety,
            preset.Vitality, preset.MaxHealth, 10000,
            "Explicit local practice benchmark from " + preset.EquipmentSource + "; not the original player's equipment, level or server state");
    }

    public static bool IsReviewed(PracticeJobProfile profile)
    {
        if (!TryGet(profile.JobId, profile.Level, out var expected))
            return false;
        if (ReferenceEquals(profile, expected))
            return true;
        return profile.Profile == expected.Profile && profile.SpellSpeed == expected.SpellSpeed &&
            profile.SkillSpeed == expected.SkillSpeed && profile.Piety == expected.Piety &&
            profile.Vitality == expected.Vitality && profile.MaxHealth == expected.MaxHealth &&
            profile.MaxMana == expected.MaxMana && profile.Source == expected.Source && profile.Globals.Count == 2 &&
            profile.Globals.TryGetValue(68, out var job) && job == profile.JobId &&
            profile.Globals.TryGetValue(72, out var level) && level == profile.Level;
    }

    public string? ActivationRejection(bool frameworkThread, bool contained, bool ownedWorld, bool originalStateCaptured,
        uint nativeJob, int nativeLevel, bool nativeGaugeMatches)
    {
        if (!IsReviewed(this))
            return "Unreviewed practice job profile.";
        if (!frameworkThread || !contained || !ownedWorld)
            return "Practice overrides require the Framework thread and an owned contained world.";
        if (!originalStateCaptured)
            return "Original job, level, stats, gauge, action state and restoration ownership must be captured first.";
        if (nativeJob != JobId || nativeLevel != Level || !nativeGaugeMatches)
            return "Native job, level and job gauge have not all confirmed the selected practice profile.";
        return null;
    }
}
