using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using AnoMech.Core;

namespace AnoMech.Multiplayer;

// Checksum hashes the DLL itself: a local dev build shares its version number with the
// release it was built from, and a build mismatch means differing scenario/protocol logic.
internal static class PluginBuildInfo
{
    public static string Version { get; } = ComputeVersion();
    private static readonly (string Local, string? Paired) Builds = ComputeChecksums();
    public static string Checksum => Builds.Local;
    internal static PeerBuildInfo Local { get; } = new(Version, Checksum);
    public static string ShortChecksum { get; } = Checksum.Length >= 6 ? Checksum[..6] : Checksum;

    private static string ComputeVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? "unknown" : $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
    }

    internal static bool Matches(PeerBuildInfo? build) => Matches(build, Local, Builds.Paired);

    internal static bool Matches(PeerBuildInfo? build, PeerBuildInfo local, string? paired) =>
        build is { Version: not "unknown", Checksum.Length: 16 } && build.Version == local.Version &&
        local.Checksum.Length == 16 && (build.Checksum == local.Checksum || build.Checksum == paired);

    private static (string, string?) ComputeChecksums()
    {
        try
        {
            // Assembly.Location is empty under Dalamud (plugins load from bytes);
            // AssemblyLocation is the real path.
            var path = Plugin.PluginInterface?.AssemblyLocation?.FullName ?? Assembly.GetExecutingAssembly().Location;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return ("unknown", null);
            using var stream = File.OpenRead(path);
            // A desktop update can replace the file while the previous plugin is still loaded.
            using (var image = new PEReader(stream, PEStreamOptions.LeaveOpen))
            {
                var metadata = image.GetMetadataReader();
                if (metadata.GetGuid(metadata.GetModuleDefinition().Mvid) != typeof(PluginBuildInfo).Module.ModuleVersionId)
                    return ("unknown", null);
            }
            stream.Position = 0;
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            var folder = Path.GetDirectoryName(path)!;
            var paired = ReadPair(Path.ChangeExtension(path, ".json"), hash, Version);
            // Some framework versions rewrite the plugin manifest during a reload.
            var profile = Directory.GetParent(folder)?.Parent;
            if (paired == null && profile?.Name == "installedPlugins" && profile.Parent != null)
                paired = ReadPair(Path.Combine(profile.Parent.FullName, "moniqi-release.json"), hash, Version);
            return (hash[..16], paired);
        }
        catch (Exception e)
        {
            DiagnosticLog.Warn($"[Multiplayer] Failed to checksum plugin DLL: {e.Message}");
            return ("unknown", null);
        }
    }

    // Keep sending the actual DLL checksum. Only the other exact binary packaged
    // with this one is eligible, including for names, seat claims and reconnects.
    internal static string? ReadPair(string path, string localHash, string version)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var input = File.OpenRead(path);
            if (input.Length > 65536) return null;
            using var reader = new StreamReader(input);
            using var doc = JsonDocument.Parse(reader.ReadToEnd(), new JsonDocumentOptions { MaxDepth = 16 });
            if (!doc.RootElement.TryGetProperty("roomBuilds", out var pair) ||
                !pair.TryGetProperty("version", out var v) || v.GetString() != version ||
                !pair.TryGetProperty("blue", out var blue) || !pair.TryGetProperty("soil", out var soil)) return null;
            var a = blue.GetString();
            var b = soil.GetString();
            if (!Valid(a) || !Valid(b) || a == b) return null;
            return a == localHash ? b![..16] : b == localHash ? a![..16] : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return null; }

        static bool Valid(string? hash) => hash?.Length == 64 && hash.AsSpan().IndexOfAnyExcept("0123456789ABCDEF") < 0;
    }
}
