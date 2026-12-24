using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Security.Cryptography;

namespace AnoMech.Cn;

internal static class CnBuildBinding
{
    internal static string VerifiedFramework { get; private set; } = "";
    internal enum Mismatch { Game, Framework, Structs, Plugin }
    private static readonly object MismatchKey = new();
    internal static Mismatch? FailureOf(Exception error) => error.Data[MismatchKey] as Mismatch?;
    private static InvalidOperationException Rejected(Mismatch component, string message)
    {
        var error = new InvalidOperationException(message);
        error.Data[MismatchKey] = component;
        return error;
    }

    internal static string Validate(string executableName, string executableHash, string ffcsHash, string dalamudHash,
        Version? hostVersion = null, Version? structsVersion = null)
    {
        var build = CnClientRelease.Current;
        if (!string.Equals(executableName, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(executableHash, build.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
            throw Rejected(Mismatch.Game, $"国服游戏客户端与塔塔露帮手验证的 {build.GameVersion} 游戏文件不匹配。");

        // The public API level alone does not identify a compatible native layout.
        // A DLL from one release must never be accepted with structs from the other.
        static bool Matches(string actual, string expected) => expected is { Length: 64 } &&
            string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        if (Matches(dalamudHash, build.DalamudSha256) && Matches(ffcsHash, build.FfcsSha256)) return "blue";
        var knownFramework = Matches(dalamudHash, build.DalamudSha256);
        foreach (var blue in build.PreviousBlue ?? [])
        {
            if (!Matches(dalamudHash, blue.DalamudSha256)) continue;
            if (Matches(ffcsHash, blue.FfcsSha256)) return "blue";
            knownFramework = true;
        }
        foreach (var soil in build.SoilBuilds)
        {
            if (!Matches(dalamudHash, soil.DalamudSha256)) continue;
            if (Matches(ffcsHash, soil.FfcsSha256)) return "soil";
            knownFramework = true;
        }
        var mismatch = knownFramework ? "FFXIVClientStructs.dll 与当前卫月不配套" : "当前卫月的 Dalamud.dll 未通过文件校验";
        var target = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "Dalamud").Version;
        var expected = build.Soil is { } orange && PluginChannel == "soil"
            ? $"橙月 {string.Join("、", build.SoilBuilds.Select(b => b.Release))}（Dalamud {target}，FFXIVClientStructs {orange.FfcsVersion}）"
            : $"蓝月（Dalamud {target}，FFXIVClientStructs {build.FfcsVersion}）";
        throw Rejected(knownFramework ? Mismatch.Structs : Mismatch.Framework,
            $"{mismatch}。已加载 Dalamud {hostVersion}，FFXIVClientStructs {structsVersion}。此插件适配{expected}。请在帮手选择对应登录入口更新，重启游戏。");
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
        var channel = ValidateLoaded(Path.GetFileName(executable), executableHash, Convert.ToHexString(SHA256.HashData(ffcsStream)),
            Convert.ToHexString(SHA256.HashData(dalamud)), framework, ffcs);
        VerifiedFramework = channel;
        return executableHash;
    }

    private static string PluginChannel => typeof(CnBuildBinding).Assembly.GetReferencedAssemblies()
        .Single(a => a.Name == "FFXIVClientStructs").Version?.ToString() == CnClientRelease.Current.Soil?.FfcsVersion ? "soil" : "blue";

    internal static string ValidateLoaded(string executable, string gameHash, string structsHash, string hostHash,
        Assembly framework, Assembly structs)
    {
        var version = framework.GetName().Version;
        var root = Path.GetDirectoryName(framework.Location);
        if (string.IsNullOrEmpty(root) || !string.Equals(root, Path.GetDirectoryName(structs.Location), StringComparison.OrdinalIgnoreCase))
            throw Rejected(Mismatch.Structs, "卫月和游戏结构库来自不同目录，请从对应登录入口修复。");
        string channel;
        try
        {
            channel = Validate(executable, gameHash, structsHash, hostHash, version, structs.GetName().Version);
        }
        catch (InvalidOperationException ex) when (FailureOf(ex) is Mismatch.Framework or Mismatch.Structs)
        {
            channel = PluginChannel;
            ValidatePatch(channel, gameHash, structsHash, hostHash, framework, structs);
            ValidatePluginTarget(channel, version);
            return channel;
        }
        ValidatePluginTarget(channel, version);
        var build = CnClientRelease.Current;
        if (hostHash != (channel == "soil" ? build.Soil!.DalamudSha256 : build.DalamudSha256))
        {
            var legacy = build.SoilBuilds.FirstOrDefault(b => b.DalamudSha256 == hostHash);
            if (legacy?.LuminaSha256 is { } expected && CnFrameworkPatch.Digest(Path.Combine(root, "Lumina.dll")) != expected)
                throw Rejected(Mismatch.Framework, "橙月数据组件与已核对的发行包不一致，请从橙月登录入口修复。");
            CheckReferences(typeof(CnBuildBinding).Assembly);
        }
        return channel;
    }

    internal static void ValidatePatch(string channel, string gameHash, string structsHash, string hostHash,
        Assembly framework, Assembly structs)
    {
        var root = Path.GetDirectoryName(framework.Location)!;
        var patch = CnFrameworkPatch.Read(root, channel, advertised: framework.GetName().Version);
        if (patch == null || patch.Game != gameHash || patch.Dalamud != hostHash)
            throw Rejected(Mismatch.Framework, "尚未核对本次卫月更新。请在帮手中选择对应登录入口，完成官方组件校验后重启游戏。");
        if (patch.Structs != structsHash || !string.Equals(root, Path.GetDirectoryName(structs.Location), StringComparison.OrdinalIgnoreCase))
            throw Rejected(Mismatch.Structs, "已加载的游戏结构库与核对过的卫月组件不一致，请从对应登录入口修复。");
        CheckReferences(typeof(CnBuildBinding).Assembly);
    }

    // Resolve the plugin's actual host member references before starting native practice.
    // Reading metadata and resolving tokens does not invoke any game or framework methods.
    internal static unsafe void CheckReferences(Assembly plugin)
    {
        try
        {
            // The launcher can load plugins from a stream, leaving Assembly.Location empty.
            if (!plugin.TryGetRawMetadata(out var bytes, out var length)) throw new BadImageFormatException();
            var metadata = new MetadataReader(bytes, length);
            var module = plugin.ManifestModule;
            bool IsHostType(EntityHandle handle)
            {
                while (handle.Kind == HandleKind.TypeReference)
                    handle = metadata.GetTypeReference((TypeReferenceHandle)handle).ResolutionScope;
                return handle.Kind == HandleKind.AssemblyReference &&
                    metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)handle).Name) is
                        "Dalamud" or "FFXIVClientStructs" or "Lumina" or "Lumina.Excel" or "Dalamud.Bindings.ImGui" or "InteropGenerator.Runtime";
            }
            foreach (var type in metadata.TypeReferences)
                if (IsHostType(type)) module.ResolveType(MetadataTokens.GetToken(type));
            foreach (var member in metadata.MemberReferences)
                if (IsHostType(metadata.GetMemberReference(member).Parent))
                    module.ResolveMember(MetadataTokens.GetToken(member));
            GC.KeepAlive(plugin);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException or BadImageFormatException
            or IOException or ArgumentException or NotSupportedException)
        {
            throw Rejected(Mismatch.Plugin, "卫月更新后无法解析练习插件依赖的接口。请在帮手中检查适配更新。");
        }
    }

    internal static void ValidatePluginTarget(string channel, Version? host)
    {
        var reference = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "Dalamud");
        if (channel == PluginChannel && reference.Version?.Major == host?.Major && CnFrameworkPatch.AcceptsDalamud(host)) return;
        var name = channel == "soil" ? "橙月" : "蓝月";
        if (channel == PluginChannel)
            throw Rejected(Mismatch.Plugin, $"{name}卫月 {host} 超出支持范围。当前插件支持 API {reference.Version?.Major}，最低版本 {CnClientRelease.Current.MinimumDalamudVersion}。请检查卫月或帮手更新。");
        throw Rejected(Mismatch.Plugin, $"当前插件与{name}卫月不配套。请从帮手选择「{name}登录」重新安装对应插件。");
    }
}
