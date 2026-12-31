#nullable enable
using System;
using System.IO;
using System.Text.Json;

namespace AnoMech.Core.Combat;

internal static class PetRuleDocument
{
    private const string SourceCommit = "a880ff8721bc1f159bbadb1b8276b428f72a6fd7";

    internal static bool Reviewed(string expected, string profile, string version, string commit, string evidence) =>
        profile == expected && version == CombatPeriodicDefinitions.GameVersion && commit == SourceCommit &&
        !string.IsNullOrWhiteSpace(evidence);

    internal static T Read<T>(string name) where T : class
    {
        var resource = $"Moniqi.Combat.{name}.json";
        using var stream = typeof(PetRuleDocument).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Missing pet profile {resource}.");
        return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException($"Empty pet profile {resource}.");
    }
}
