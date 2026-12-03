using System.Security.Cryptography;
using System.Text.Json;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

// The eight rotations, numerical profiles and encounter code are embedded in the runtime. The
// headless assembly supplies the fake client and driver. Sheet files are separately replaceable.
internal sealed record FruCheckpointBuild(string Runtime, string Headless, string Sheets, string Framework)
{
    internal static FruCheckpointBuild Current()
    {
        string FileHash(string path)
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        string[] sheets = ["Action", "BNpcBase", "BNpcName", "ClassJob", "ContentFinderCondition", "Knockback",
            "ModelChara", "ModelSkeleton", "Omen", "Status", "TerritoryType", "Weather"];
        var hashes = sheets.Select(name => FileHash(Path.Combine(AppContext.BaseDirectory, "datamining", name + ".csv"))).ToArray();
        return new(FileHash(typeof(FruEncounterScenario).Assembly.Location), FileHash(typeof(FakeGame).Assembly.Location),
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(hashes))), Environment.Version.ToString());
    }
}

internal sealed record FruRecordedInput(int Frame, string Step, uint Action, string Target, ushort Sequence, float Cast);
internal sealed record FruCheckpointData(string Format, string Entry, FruCheckpointBuild Build, int Seed, int Frame,
    int[] ReadbackFrames, FruRecordedInput[] Inputs, string TraceHash, JsonElement World)
{
    internal const string Version = "fru-offline-auto-40ms-v1";
    internal const string FullEntry = nameof(FruEncounterScenario);
    internal const int LastFrame = 36_000;
    private const int MaxFileBytes = 8 * 1024 * 1024;

    internal static FruCheckpointData Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > MaxFileBytes) throw new InvalidDataException("Invalid Eden checkpoint length.");
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        using var envelope = JsonDocument.Parse(bytes);
        var body = envelope.RootElement.GetProperty("Data");
        var hash = envelope.RootElement.GetProperty("Sha256").GetString();
        if (Hash(body) != hash) throw new InvalidDataException("Eden checkpoint checksum mismatch.");
        var data = body.Deserialize<FruCheckpointData>() ?? throw new InvalidDataException("Missing Eden checkpoint data.");
        if (data.Format != Version || data.Entry != FullEntry)
            throw new InvalidDataException("Only full-entry automatic offline Eden histories can be loaded.");
        if (data.Frame is < 1 or > LastFrame || data.Inputs == null || data.Inputs.Length > data.Frame * 8 ||
            data.World.ValueKind != JsonValueKind.Object || data.TraceHash?.Length != 64)
            throw new InvalidDataException("Invalid Eden checkpoint state or replay length.");
        if (data.ReadbackFrames is not { Length: > 0 } marks || marks.Length > data.Frame || marks[^1] != data.Frame)
            throw new InvalidDataException("Invalid checkpoint readback frames.");
        for (int i = 0; i < marks.Length; i++)
            if (marks[i] <= (i == 0 ? 0 : marks[i - 1])) throw new InvalidDataException("Unordered checkpoint readback frames.");
        return data;
    }

    private static string Hash(JsonElement body) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body)));

    internal void Write(string path)
    {
        var data = JsonSerializer.SerializeToElement(this);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Data = data, Sha256 = Hash(data) });
        if (bytes.Length > MaxFileBytes) throw new InvalidDataException("Eden checkpoint exceeds the file size limit.");
        var destination = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".fru-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, destination, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
