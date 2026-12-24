#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record CombatEncounterPartyDefenseRule(uint JobId, string Resource, uint ActionId, ushort StatusId, double Duration);

public interface ICombatEncounterPartyDefenseTransport
{
    void ConfigureEncounterPartyDefenseSource(CombatActorToken source, string profile, int level);
}

public static class CombatEncounterPartyDefense
{
    public const string SageProfile80 = "cn-2026.10.06-sge-party-defense80-v1";
    public const string DarkMissionary80 = "cn-2026.10.06-drk-party-defense80-v1";
    public const string Profile90 = "cn-2026.10.06-dsr90-sch-party-defense-v1";
    public const string SageProfile90 = "cn-2026.10.06-dsr90-sge-party-defense-v1";
    public const string RedMageProfile90 = "cn-2026.10.06-dsr90-rdm-party-defense-v1";
    public static IReadOnlyList<CombatEncounterPartyDefenseRule> Rules { get; } =
    [
        new(28, "EXPEDIENCE", 25868, 2712, 10),
        new(28, "DESPERATE_MEASURES", 25868, 2711, 20),
        new(35, "MAGICK_BARRIER", 25857, 2707, 10),
        new(32, "DARK_MISSIONARY", 16471, 1894, 15),
        new(40, "KERACHOLE", 24298, 2618, 15),
    ];
    public static string? ProfileFor(uint job, int level) => (job, level) switch
    {
        (32, 80) => DarkMissionary80,
        (40, 80) => SageProfile80,
        (28, 90) => Profile90,
        (35, 90) => RedMageProfile90,
        (40, 90) => SageProfile90,
        (28 or 35, 100) => PartyDefense100,
        (32, 100) => DarkMissionary100,
        _ => null,
    };
    public const string PartyDefense100 = "fru-100-party-defense-v1";
    public const string DarkMissionary100 = "fru-100-dark-missionary-v1";
    public static bool Supports(string profile, uint job, int level) =>
        ProfileFor(job, level) is { } expected && profile == expected;

    public static CombatEncounterPartyDefenseRule? Find(string resource, uint actionId)
        => Rules.SingleOrDefault(rule => rule.Resource == resource && rule.ActionId == actionId);

    public static void Validate(CombatJobConfirmedGrant grant, uint providerJob)
    {
        var rule = Rules.SingleOrDefault(rule => rule.StatusId == grant.StatusId);
        if (rule == null || grant.Profile == null || !Supports(grant.Profile, providerJob, grant.SourceLevel) || providerJob != rule.JobId ||
            grant.SourceKey != rule.Resource || grant.ActionId != rule.ActionId || grant.Scope != "party" ||
            grant.Stacks != 1 || !double.IsFinite(grant.Remaining) || grant.Remaining <= 0 || grant.Remaining > rule.Duration)
            throw new InvalidOperationException("Encounter party defense requires the selected provider¡¯s versioned source grant and its original window.");
    }
}
