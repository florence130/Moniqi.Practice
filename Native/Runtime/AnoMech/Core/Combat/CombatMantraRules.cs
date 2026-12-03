#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatMantraRule(uint ActionId, ushort StatusId, int MinimumLevel, int DurationSeconds,
    double ApplicationDelay, float Radius, int ReceivedHealingPercent);

public sealed class CombatMantraRules
{
    public const string Profile = "cn-2026.10.06-source-mantra-v1";
    private sealed record Document(string Profile, string GameVersion, string SourceCommit, string Source,
        CombatMantraRule Rule);
    private static readonly Lazy<CombatMantraRules> embedded = new(ReadEmbedded);
    public static CombatMantraRules Embedded => embedded.Value;
    public CombatMantraRule Rule { get; }

    public CombatMantraRules(string json)
    {
        var doc = JsonSerializer.Deserialize<Document>(json) ?? throw new InvalidDataException("Missing Mantra rule.");
        if (doc.Profile != Profile || doc.GameVersion != CombatPeriodicDefinitions.GameVersion ||
            doc.SourceCommit != "a880ff8721bc1f159bbadb1b8276b428f72a6fd7" || string.IsNullOrWhiteSpace(doc.Source) ||
            doc.Rule.ActionId == 0 || doc.Rule.StatusId == 0 || doc.Rule.MinimumLevel is < 1 or > 100 ||
            doc.Rule.DurationSeconds is < 1 or > 3600 || !double.IsFinite(doc.Rule.ApplicationDelay) ||
            doc.Rule.ApplicationDelay is < 0 or > 30 || !float.IsFinite(doc.Rule.Radius) ||
            doc.Rule.Radius is <= 0 or > 100 || doc.Rule.ReceivedHealingPercent is < 1 or > 100)
            throw new InvalidDataException("Unreviewed Mantra rule.");
        Rule = doc.Rule;
    }

    private static CombatMantraRules ReadEmbedded()
    {
        using var stream = typeof(CombatMantraRules).Assembly.GetManifestResourceStream("Moniqi.Combat.Mantra.json")
            ?? throw new InvalidDataException("Versioned Mantra metadata is missing.");
        using var reader = new StreamReader(stream);
        return new(reader.ReadToEnd());
    }
}
