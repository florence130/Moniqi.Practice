using System;
using AnoMech.Control;

namespace AnoMech.Multiplayer;

internal static class RoomAlias
{
    internal static string ForLocal(string? value) => string.IsNullOrWhiteSpace(value)
        ? "冒险者" + Guid.NewGuid().ToString("N")[..6]
        : PracticePresentation.NormalizeAlias(value);

    // A legacy Hello can contain the game name even when it is a valid room alias.
    internal static bool Verified(PeerBuildInfo? build) =>
        build is { Version: not "unknown", Checksum: { Length: 16 } } && build == PluginBuildInfo.Local;

    internal static PeerBuildInfo ReadBuild(string? version, string? checksum)
    {
        var cleanVersion = NetGuard.Clean(version);
        var cleanChecksum = NetGuard.Clean(checksum);
        return new(cleanVersion, cleanVersion == version && cleanChecksum == checksum ? cleanChecksum : "unknown");
    }

    internal static string FromPeer(string? value, PeerBuildInfo? build) => Verified(build) ? FromPeer(value) : "冒险者";

    // Invalid wire names need the same safe fallback on every client and every lobby refresh.
    internal static string FromPeer(string? value)
    {
        if (value is not { Length: <= 31 }) return "冒险者";
        var name = value.Trim();
        return PracticePresentation.IsValidAlias(name) ? name : "冒险者";
    }
}
