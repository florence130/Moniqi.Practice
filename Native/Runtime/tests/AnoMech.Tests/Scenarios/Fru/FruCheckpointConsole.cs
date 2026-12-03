using System.Globalization;
using System.Text.Json;

namespace AnoMech.Tests;

// A normal process entry point, also callable from a serial headless integration test.
public static class FruCheckpointConsole
{
    private const string Usage = "FruCheckpoint start <seed> <total-frames> <save-file>\n" +
        "FruCheckpoint resume <save-file> <additional-frames> [next-save-file]\n" +
        "One frame is 40 ms. Only automatic full-entry offline pulls support checkpoints.";

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args is ["--help"]) { output.WriteLine(Usage); return 0; }
        if (args.Contains("--manual", StringComparer.OrdinalIgnoreCase))
        {
            error.WriteLine("Manual histories cannot be saved or resumed by the offline fixed party.");
            return 2;
        }
        static bool Number(string text, out int value) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        bool starting = args is ["start", _, _, _];
        bool loading = args is ["resume", _, _] or ["resume", _, _, _];
        int seed = 0;
        if ((!starting && !loading) || !Number(args[2], out int frames) || frames < (starting ? 1 : 0) ||
            frames > FruCheckpointData.LastFrame || starting && !Number(args[1], out seed))
        {
            error.WriteLine(Usage);
            return 2;
        }
        try
        {
            using var session = starting ? FruOfflineParty.Start(seed) : FruOfflineParty.Load(args[1]);
            int? restoredFrame = loading ? session.Frame : null;
            session.Advance(starting ? frames - 1 : frames);
            var state = session.Capture();
            string? savedTo = args.Length == 4 ? Path.GetFullPath(args[3]) : null;
            if (savedTo != null) state.Write(savedTo);
            output.WriteLine(JsonSerializer.Serialize(new { state.Seed, restoredFrame, state.Frame, phase = session.Phase.ToString(),
                session.Stopped, savedTo, state.TraceHash, state.World }));
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or
            JsonException or KeyNotFoundException or UnauthorizedAccessException or FormatException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }
}
