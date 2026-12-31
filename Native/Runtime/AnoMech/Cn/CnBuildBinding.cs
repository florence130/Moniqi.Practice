using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace AnoMech.Cn;

internal static class CnBuildBinding
{
    internal static string VerifiedFramework { get; private set; } = "";
    internal enum Mismatch { Game, Framework, Structs, Plugin, Dependency, Version }
    private static readonly object MismatchKey = new();
    internal static Mismatch? FailureOf(Exception error) => error.Data[MismatchKey] as Mismatch?;
    private static InvalidOperationException Rejected(Mismatch component, string message, Exception? cause = null)
    {
        var error = new InvalidOperationException(message, cause);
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

    // Both loaders may ship the same Dalamud or native revision. Their managed
    // Lumina contracts differ, and the reference belongs to the plugin itself.
    internal static string PluginChannel
    {
        get
        {
            var major = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "Lumina").Version?.Major;
            var build = CnClientRelease.Current;
            var blue = major == Version.Parse(build.LuminaVersion).Major;
            var soil = Version.TryParse(build.Soil?.LuminaVersion, out var orange) && major == orange.Major;
            if (blue == soil) throw Rejected(Mismatch.Plugin, "无法识别插件的卫月渠道，请检查帮手安装包。");
            return soil ? "soil" : "blue";
        }
    }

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
        // An updater can replace the host after the desktop has handed off login.
        catch (InvalidOperationException ex) when (FailureOf(ex) is Mismatch.Framework or Mismatch.Structs)
        {
            var repository = framework.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value;
            channel = RepositoryChannel(repository) ?? PluginChannel;
            ValidatePluginTarget(channel, version);
            var patch = CnFrameworkPatch.Read(root, channel);
            if (patch != null) ValidateReceipt(patch, gameHash, structsHash, hostHash, framework, structs);
            else ValidateLocalHost(root, channel, framework, structs, hostHash, structsHash);
            return channel;
        }
        ValidatePluginTarget(channel, version);
        var build = CnClientRelease.Current;
        var soil = build.SoilBuilds.FirstOrDefault(b => b.DalamudSha256 == hostHash && b.FfcsSha256 == structsHash);
        var list = soil?.HashListSha256 ?? (hostHash == build.DalamudSha256 ? build.HashListSha256 :
            build.PreviousBlue?.FirstOrDefault(b => b.DalamudSha256 == hostHash)?.HashListSha256);
        if (!ReviewedDependencies(root, list, soil?.LuminaSha256))
            CheckReferences(typeof(CnBuildBinding).Assembly);
        return channel;
    }

    // Both channels can ship identical version numbers. A known publisher identifies
    // the loaded fork, but never substitutes for the file or compatibility checks.
    internal static string? RepositoryChannel(string? repository)
    {
        var url = repository?.TrimEnd('/');
        if (url?.EndsWith(".git", StringComparison.OrdinalIgnoreCase) == true) url = url[..^4];
        if (string.Equals(url, "https://github.com/ottercorp/Dalamud", StringComparison.OrdinalIgnoreCase)) return "blue";
        if (string.Equals(url, "https://github.com/Dalamud-DailyRoutines/Dalamud", StringComparison.OrdinalIgnoreCase)) return "soil";
        return null;
    }

    // These exact sets are exercised with the publisher's loader before inclusion.
    // Avoid resolving every optional member during plugin initialization on those hosts.
    internal static bool ReviewedDependencies(string root, string? list, string? lumina)
    {
        try
        {
            byte[] bytes;
            try
            {
                using var file = File.OpenRead(Path.Combine(root, "hashes.json"));
                if (file.Length > 1048576) return false;
                bytes = new byte[file.Length];
                file.ReadExactly(bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only the shortcut is unavailable. Resolve the actual host interfaces instead.
                return false;
            }
            // A new list still has to describe the files on disk. Only the exact
            // reviewed set may skip resolving the actual plugin references.
            if (!MatchesManifest(root, bytes, includeHost: true))
                throw Rejected(Mismatch.Dependency, "卫月依赖清单不完整，请从对应登录入口修复。");
            return Convert.ToHexString(SHA256.HashData(bytes)) == list &&
                (lumina == null || CnFrameworkPatch.Digest(Path.Combine(root, "Lumina.dll")) == lumina);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw Rejected(Mismatch.Dependency, "卫月依赖文件缺失或无法读取。请从对应登录入口修复。", ex);
        }
    }

    private static readonly string[] Dependencies =
        ["Lumina.dll", "Lumina.Excel.dll", "Dalamud.Bindings.ImGui.dll", "InteropGenerator.Runtime.dll"];

    // A local list detects mixed updates. It never authorizes an executable or a download.
    internal static bool MatchesManifest(string root, byte[] bytes, bool includeHost)
    {
        using var reader = new StreamReader(new MemoryStream(bytes));
        using var manifest = JsonDocument.Parse(reader.ReadToEnd());
        var names = includeHost ? Dependencies.Concat(["Dalamud.dll", "FFXIVClientStructs.dll"]) : Dependencies;
        if (manifest.RootElement.ValueKind != JsonValueKind.Object) return false;
        foreach (var name in names)
        {
            if (!manifest.RootElement.TryGetProperty(name, out var digest) || digest.ValueKind != JsonValueKind.String)
                return false;
            using var input = File.OpenRead(Path.Combine(root, name));
            if (!string.Equals(Convert.ToHexString(MD5.HashData(input)), digest.GetString(), StringComparison.OrdinalIgnoreCase))
                throw Rejected(Mismatch.Dependency, $"卫月组件 {name} 与文件清单不符。请从对应登录入口修复。");
        }
        return true;
    }

    private static bool SameModule(Assembly loaded, string file, string hash)
    {
        using var input = File.OpenRead(file);
        if (Convert.ToHexString(SHA256.HashData(input)) != hash) return false;
        input.Position = 0;
        using var image = new PEReader(input);
        var metadata = image.GetMetadataReader();
        return loaded.ManifestModule.ModuleVersionId == metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }

    private static void ValidateLocalHost(string root, string channel, Assembly framework, Assembly structs,
        string hostHash, string structsHash)
    {
        try
        {
            var library = Path.Combine(root, "FFXIVClientStructs.dll");
            if (!SameModule(framework, Path.Combine(root, "Dalamud.dll"), hostHash) ||
                !SameModule(structs, library, structsHash))
                throw Rejected(Mismatch.Framework, "卫月组件在加载后发生变化，请重启游戏。");
            if (!CnFrameworkPatch.CompatibleComponents(root, channel))
                throw Rejected(Mismatch.Dependency, "卫月渠道或依赖文件不匹配，请检查登录入口和卫月组件。");
            using var list = File.OpenRead(Path.Combine(root, "hashes.json"));
            if (list.Length is <= 0 or > 1048576) throw new InvalidDataException();
            var bytes = new byte[list.Length];
            list.ReadExactly(bytes);
            if (!MatchesManifest(root, bytes, includeHost: true)) throw new InvalidDataException();
            var build = CnClientRelease.Current;
            if (!LoadedNativeLayout.Matches(library, structsHash, channel == "soil" ? build.SoilNativeLayout : build.BlueNativeLayout))
                throw Rejected(Mismatch.Structs, "卫月更新改变了练习所需的游戏结构，请检查帮手更新。");
            CheckReferences(typeof(CnBuildBinding).Assembly);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
            or BadImageFormatException or TypeLoadException or ArgumentException or NotSupportedException)
        {
            throw Rejected(Mismatch.Dependency, "无法核对本机卫月组件或文件清单，请从对应登录入口修复。", ex);
        }
    }

    internal static void ValidatePatch(string channel, string gameHash, string structsHash, string hostHash,
        Assembly framework, Assembly structs)
    {
        var root = Path.GetDirectoryName(framework.Location)!;
        var patch = CnFrameworkPatch.Read(root, channel);
        ValidateReceipt(patch, gameHash, structsHash, hostHash, framework, structs);
    }

    private static void ValidateReceipt(CnFrameworkPatch? patch, string gameHash, string structsHash, string hostHash,
        Assembly framework, Assembly structs)
    {
        var root = Path.GetDirectoryName(framework.Location)!;
        if (patch == null || patch.Game != gameHash || patch.Dalamud != hostHash)
            throw Rejected(Mismatch.Framework, "尚未核对本次卫月更新。请在帮手中选择对应登录入口，完成官方组件校验后重启游戏。");
        if (patch.Structs != structsHash || !string.Equals(root, Path.GetDirectoryName(structs.Location), StringComparison.OrdinalIgnoreCase))
            throw Rejected(Mismatch.Structs, "已加载的游戏结构库与核对过的卫月组件不一致，请从对应登录入口修复。");
        if (!ReviewedDependencies(root, patch.List, patch.Lumina))
            throw Rejected(Mismatch.Dependency, "卫月依赖清单有变化，请从对应登录入口修复。");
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
            throw Rejected(Mismatch.Dependency, "卫月依赖文件缺失或接口不兼容。请从对应登录入口修复，仍失败时请检查帮手更新。", ex);
        }
    }

    internal static void ValidatePluginTarget(string channel, Version? host)
    {
        if (channel == PluginChannel && host != null) return;
        var name = channel == "soil" ? "橙月" : "蓝月";
        if (channel == PluginChannel)
            throw Rejected(Mismatch.Version, $"无法读取{name}卫月的程序集信息，请检查卫月组件。");
        throw Rejected(Mismatch.Plugin, $"当前插件与{name}卫月不配套。请从帮手选择「{name}登录」重新安装对应插件。");
    }
}
