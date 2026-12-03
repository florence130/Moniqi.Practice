using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnoMech.Core;

namespace AnoMech.Scenarios.Dragonsong;

internal sealed record DragonsongBookmark([property: JsonRequired] string Phase, [property: JsonRequired] int Seed);

internal sealed class DragonsongPracticeSave
{
    private static readonly string[] Phases = ScenarioCatalog.Create().Scenarios
        .Where(s => s.Phase.Zone == DragonsongZone.Instance && s.Phase != DragonsongZone.Knights)
        .Select(s => s.Phase.Name).Distinct().ToArray();
    private readonly string? path;
    internal DragonsongBookmark? Saved { get; private set; }

    internal DragonsongPracticeSave(string? directory)
    {
        if (string.IsNullOrEmpty(directory)) return;
        path = Path.Combine(directory, "dragonsong-practice-v1.json");
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<DragonsongBookmark>(File.ReadAllText(path)) is { } bookmark &&
                Array.IndexOf(Phases, bookmark.Phase) >= 0) Saved = bookmark;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticLog.Warn($"Could not read Dragonsong practice progress: {e.Message}");
        }
    }

    internal void Record(IPhase phase, int seed)
    {
        int index = Array.IndexOf(Phases, phase.Name);
        var next = new DragonsongBookmark(phase.Name, seed);
        if (path == null || index < 0 || Saved == next || Saved != null && Array.IndexOf(Phases, Saved.Phase) > index) return;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(next));
                File.Move(temporary, path, overwrite: true);
                Saved = next;
            }
            finally { File.Delete(temporary); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Warn($"Could not save Dragonsong practice progress: {e.Message}");
        }
    }
}
