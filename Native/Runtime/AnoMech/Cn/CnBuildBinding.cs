using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace AnoMech.Cn;

internal static class CnBuildBinding
{
    internal static void Validate(string executableName, string executableHash, string gameVersion, string ffcsHash, string ffcsVersion)
    {
        if (!string.Equals(executableName, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(executableHash, CnClientRelease.Current.ExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
            gameVersion != CnClientRelease.Current.GameVersion || !string.Equals(ffcsHash, CnClientRelease.Current.FfcsSha256, StringComparison.OrdinalIgnoreCase) ||
            ffcsVersion != CnClientRelease.Current.FfcsVersion)
            throw new InvalidOperationException("AnoMech CN candidate requires the pinned game executable, game version and FFXIVClientStructs build. No native initialization was authorized.");
    }

    internal static void VerifyCurrentProcess()
    {
        VerifyDalamud(typeof(Dalamud.Plugin.Services.IClientState).Assembly.Location);
        using var process = Process.GetCurrentProcess();
        var executable = process.MainModule?.FileName ?? throw new InvalidOperationException("Game executable path unavailable.");
        var ffcs = typeof(FFXIVClientStructs.FFXIV.Client.Game.Character.Character).Assembly;
        using var executableStream = File.OpenRead(executable);
        using var ffcsStream = File.OpenRead(ffcs.Location);
        Validate(Path.GetFileName(executable), Convert.ToHexString(SHA256.HashData(executableStream)),
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(executable)!, "ffxivgame.ver")).Trim(),
            Convert.ToHexString(SHA256.HashData(ffcsStream)), ffcs.GetName().Version?.ToString() ?? "");
    }

    internal static void ValidateDalamudHash(string hash)
    {
        if (!string.Equals(hash, CnClientRelease.Current.DalamudSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The CN service binding requires the pinned Dalamud assembly.");
    }

    private static void VerifyDalamud(string path)
    {
        using var stream = File.OpenRead(path);
        ValidateDalamudHash(Convert.ToHexString(SHA256.HashData(stream)));
    }
}
