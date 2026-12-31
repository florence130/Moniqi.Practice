using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AnoMech.Cn;
using Mono.Cecil;
using Moniqi.Compatibility;

namespace Moniqi.Desktop;

// Read the selected plugin's metadata without executing the plugin or its adapter.
internal sealed class NativeLayoutVerification
{
    internal readonly string Expected;
    internal readonly bool ChecksLoadedHost;
    private readonly byte[] plugin;

    private NativeLayoutVerification(string expected, byte[] bytes, bool checksLoadedHost)
    {
        Expected = expected;
        plugin = bytes;
        ChecksLoadedHost = checksLoadedHost;
    }

    private const string Reader = "Mono.Cecil, Version=0.11.6.0, Culture=neutral, PublicKeyToken=50cebf1cceb9d05e";
    private static readonly Assembly Desktop = typeof(NativeLayoutVerification).Assembly;
    private static readonly Lazy<Assembly> EmbeddedReader = new Lazy<Assembly>(() => {
        using var resource = Desktop.GetManifestResourceStream("Moniqi.Metadata.Cecil.dll");
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);
        var reader = Assembly.Load(bytes.ToArray());
        if (reader.FullName != Reader) throw new InvalidDataException("帮手内置元数据读取器不匹配。");
        return reader;
    });

    private static Assembly Resolve(object sender, ResolveEventArgs args) =>
        args.Name == Reader && (args.RequestingAssembly == null || args.RequestingAssembly == Desktop) ? EmbeddedReader.Value : null;

    internal static NativeLayoutVerification FromPlugin(byte[] bytes, bool soil)
    {
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try { return ReadPlugin(bytes, soil); }
        finally { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static NativeLayoutVerification ReadPlugin(byte[] bytes, bool soil)
    {
        using var input = new MemoryStream(bytes, false);
        using var module = ModuleDefinition.ReadModule(input);
        var resource = module.Resources.OfType<EmbeddedResource>().SingleOrDefault(r => r.Name == "Moniqi.CnClientBuild.json")
            ?? throw new InvalidDataException("插件缺少国服兼容性清单。");
        using var stream = resource.GetResourceStream();
        var build = CnClientRelease.Decode(stream);
        var current = CnClientRelease.Current;
        var expected = soil ? build.SoilNativeLayout : build.BlueNativeLayout;
        var major = module.AssemblyReferences.SingleOrDefault(a => a.Name == "Lumina")?.Version.Major;
        var blueReference = Version.TryParse(build.LuminaVersion, out var blueVersion) && major == blueVersion.Major;
        var soilReference = Version.TryParse(build.Soil?.LuminaVersion, out var soilVersion) && major == soilVersion.Major;
        if (module.Assembly.Name.Name != "tataruhelper" || build.ExecutableSha256 != current.ExecutableSha256 ||
            blueReference == soilReference || soilReference != soil || expected?.Length != 64 || !expected.All(Uri.IsHexDigit))
            throw new InvalidDataException("插件的游戏版本、卫月渠道或结构清单与当前配置不匹配。");
        var resources = module.Resources.OfType<EmbeddedResource>().Select(r => r.Name).ToArray();
        var checksLoadedHost = resources.Contains("Moniqi.NativeReferences.tsv") &&
            resources.Contains("Moniqi.Metadata.Moniqi.NativeLayout.dll") && resources.Contains("Moniqi.Metadata.Mono.Cecil.dll");
        return new NativeLayoutVerification(expected, bytes, checksLoadedHost);
    }

    internal bool Accept(string root, CnFrameworkPatch patch)
    {
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try { return patch.AcceptLayout(ReadFingerprint(root), Expected); }
        finally { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string ReadFingerprint(string root)
    {
        using var stream = new MemoryStream(plugin, false);
        return NativeLayout.Fingerprint(Path.Combine(root, "FFXIVClientStructs.dll"), NativeLayout.References(stream));
    }
}
