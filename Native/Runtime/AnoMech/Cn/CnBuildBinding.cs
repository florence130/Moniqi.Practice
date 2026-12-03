using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace AnoMech.Cn;

internal static class CnBuildBinding
{
    internal static void Validate(string executableName, string executableHash, string ffcsHash)
    {
        if (!string.Equals(executableName, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(executableHash, CnClientRelease.Current.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"国服游戏客户端与 Moniqi 验证的 {CnClientRelease.Current.GameVersion} 游戏文件不匹配。");
        if (!string.Equals(ffcsHash, CnClientRelease.Current.FfcsSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("当前卫月的 FFXIVClientStructs.dll 与 Moniqi 验证的文件不匹配。");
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
            Convert.ToHexString(SHA256.HashData(ffcsStream)));
    }

    internal static void ValidateDalamudHash(string hash)
    {
        if (!string.Equals(hash, CnClientRelease.Current.DalamudSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("当前卫月的 Dalamud.dll 与 Moniqi 验证的文件不匹配。");
    }

    private static void VerifyDalamud(string path)
    {
        using var stream = File.OpenRead(path);
        ValidateDalamudHash(Convert.ToHexString(SHA256.HashData(stream)));
    }
}
