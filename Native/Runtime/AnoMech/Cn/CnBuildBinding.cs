using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace AnoMech.Cn;

internal static class CnBuildBinding
{
    internal static string VerifiedFramework { get; private set; } = "";

    internal static string Validate(string executableName, string executableHash, string ffcsHash, string dalamudHash)
    {
        var build = CnClientRelease.Current;
        if (!string.Equals(executableName, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(executableHash, build.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"国服游戏客户端与塔塔露帮手验证的 {build.GameVersion} 游戏文件不匹配。");

        // The public API level alone does not identify a compatible native layout.
        // A DLL from one release must never be accepted with structs from the other.
        static bool Matches(string actual, string expected) => expected is { Length: 64 } &&
            string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        if (Matches(dalamudHash, build.DalamudSha256) && Matches(ffcsHash, build.FfcsSha256)) return "blue";
        if (build.Soil is { } soil && Matches(dalamudHash, soil.DalamudSha256) && Matches(ffcsHash, soil.FfcsSha256)) return "soil";
        if (Matches(dalamudHash, build.DalamudSha256) || (build.Soil != null && Matches(dalamudHash, build.Soil.DalamudSha256)))
            throw new InvalidOperationException("FFXIVClientStructs.dll 与当前卫月不配套。请从帮手重新打开对应的登录入口。");
        throw new InvalidOperationException("当前卫月的 Dalamud.dll 尚未适配。请更新帮手，或使用「蓝月登录」。");
    }

    internal static string VerifyCurrentProcess()
    {
        var framework = typeof(Dalamud.Plugin.Services.IClientState).Assembly;
        using var dalamud = File.OpenRead(framework.Location);
        using var process = Process.GetCurrentProcess();
        var executable = process.MainModule?.FileName ?? throw new InvalidOperationException("Game executable path unavailable.");
        var ffcs = typeof(FFXIVClientStructs.FFXIV.Client.Game.Character.Character).Assembly;
        using var executableStream = File.OpenRead(executable);
        using var ffcsStream = File.OpenRead(ffcs.Location);
        var executableHash = Convert.ToHexString(SHA256.HashData(executableStream));
        var channel = Validate(Path.GetFileName(executable), executableHash, Convert.ToHexString(SHA256.HashData(ffcsStream)),
            Convert.ToHexString(SHA256.HashData(dalamud)));
        // The two supported frameworks reference different versions of Lumina. A correctly
        // paired installation still needs the plugin compiled for this particular host.
        ValidatePluginTarget(channel, framework.GetName().Version);
        VerifiedFramework = channel;
        return executableHash;
    }

    internal static void ValidatePluginTarget(string channel, Version? host)
    {
        var reference = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "Dalamud");
        if (host != null && reference.Version == host) return;
        var name = channel == "soil" ? "橙月" : "蓝月";
        throw new InvalidOperationException($"当前插件与{name}卫月不配套。请从帮手选择「{name}登录」重新安装对应插件。");
    }
}
