#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace AnoMech.Cn;

// The desktop authenticates distributions. Loaded hosts can also prove their
// compatibility in memory without creating an installation receipt.
[DataContract]
internal sealed class CnFrameworkPatch
{
    [DataMember] public string Channel { get; private set; } = "";
    [DataMember] public string Game { get; private set; } = "";
    [DataMember] public string BaselineStructs { get; private set; } = "";
    [DataMember] public string Archive { get; private set; } = "";
    [DataMember] public string List { get; private set; } = "";
    [DataMember] public string Dalamud { get; private set; } = "";
    [DataMember] public string Structs { get; private set; } = "";
    [DataMember] public string Lumina { get; private set; } = "";

    [DataMember(EmitDefaultValue = false)] public string? NativeLayout { get; private set; }
    [DataMember(EmitDefaultValue = false)] private string[]? VerifiedLayouts { get; set; }
    internal string ExpectedLayout => Channel == "soil" ? CnClientRelease.Current.SoilNativeLayout : CnClientRelease.Current.BlueNativeLayout;
    internal bool NeedsReview => Structs != BaselineStructs &&
        !(Channel == "soil" && CnClientRelease.Current.SoilBuilds.Any(b => b.FfcsSha256 == Structs)) &&
        !(Channel == "blue" && CnClientRelease.Current.PreviousBlue?.Any(b => b.FfcsSha256 == Structs) == true);
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("Moniqi.CnFrameworkPatch.v1");

    internal static string Digest(string file)
    {
        using var hash = SHA256.Create();
        using var input = File.OpenRead(file);
        return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
    }

    // Package labels and assembly versions can advance independently. The desktop
    // verifies publisher files and layout, the loaded plugin resolves its members.
    private static readonly string[] Components = { "Dalamud", "FFXIVClientStructs", "Lumina",
        "Lumina.Excel", "InteropGenerator.Runtime", "Dalamud.Bindings.ImGui" };
    internal static bool CompatibleComponents(string root, string channel) =>
        (channel == "blue" || channel == "soil" && CnClientRelease.Current.Soil != null) &&
        Components.All(name => AssemblyName.GetAssemblyName(Path.Combine(root, name + ".dll")).Name == name);

    internal static CnFrameworkPatch? Inspect(string root, string channel, string archive, string list)
    {
        if (archive?.Length != 64 || list?.Length != 64 || !CompatibleComponents(root, channel)) return null;
        var build = CnClientRelease.Current;
        return new CnFrameworkPatch {
            Channel = channel, Game = build.ExecutableSha256,
            BaselineStructs = channel == "soil" ? build.Soil!.FfcsSha256 : build.FfcsSha256,
            Archive = archive, List = list, Dalamud = Digest(Path.Combine(root, "Dalamud.dll")),
            Structs = Digest(Path.Combine(root, "FFXIVClientStructs.dll")),
            Lumina = Digest(Path.Combine(root, "Lumina.dll"))
        };
    }

    internal bool Matches(CnFrameworkPatch? other) => other != null &&
        Channel == other.Channel && Game == other.Game && BaselineStructs == other.BaselineStructs &&
        Archive == other.Archive && List == other.List && Dalamud == other.Dalamud &&
        Structs == other.Structs && Lumina == other.Lumina;

    internal static CnFrameworkPatch? Decode(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        return new DataContractJsonSerializer(typeof(CnFrameworkPatch)).ReadObject(input) as CnFrameworkPatch;
    }

    // Only publisher-managed addon/Hooks/<version> trees can carry a patch.
    // Keep receipts outside the publisher's tree and plugin discovery directories.
    private static string? ReceiptPath(string root, string digest)
    {
        var hooks = Directory.GetParent(root);
        if (!string.Equals(hooks?.Name, "Hooks", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(hooks?.Parent?.Name, "addon", StringComparison.OrdinalIgnoreCase) ||
            hooks?.Parent?.Parent == null) return null;
        return Path.Combine(hooks.Parent.Parent.FullName, "moniqi-install", "framework-" + digest + ".dat");
    }

    internal static CnFrameworkPatch? Read(string root, string channel, string? archive = null)
    {
        var record = ReadDistribution(root, channel, archive);
        return record != null && record.Covers(record.ExpectedLayout) ? record : null;
    }

    internal bool Covers(string layout) => NativeLayout == null || NativeLayout == layout ||
        VerifiedLayouts?.Contains(layout, StringComparer.Ordinal) == true;

    // A matching distribution can be rechecked offline against another plugin.
    internal static CnFrameworkPatch? ReadDistribution(string root, string channel, string? archive = null)
    {
        try
        {
            var digest = Digest(Path.Combine(root, "hashes.json"));
            var file = ReceiptPath(root, digest);
            if (file == null || !File.Exists(file) || new FileInfo(file).Length > 8192) return null;
            var record = Decode(ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser));
            if (record == null || record.Channel != channel || (archive != null && record.Archive != archive)) return null;
            var actual = Inspect(root, channel, record.Archive, digest);
            return record.Matches(actual) ? record : null;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
            ex is CryptographicException || ex is SerializationException || ex is BadImageFormatException)
        { return null; }
    }

#if NETFRAMEWORK
    // Persist the exact inspected surface so a later plugin requiring more fields
    // cannot inherit a narrower automatic approval from an earlier desktop.
    internal bool AcceptLayout(string? digest, string expected)
    {
        if (digest == null || digest.Length != 64 || digest != expected) return false;
        NativeLayout = digest;
        return true;
    }

    internal void Save(string root)
    {
        var file = ReceiptPath(root, List) ?? throw new InvalidDataException("卫月组件目录无效。");
        // The primary value is also read by earlier plugins. Keep prior, independently
        // checked surfaces only for exactly the same publisher files and game.
        if (NativeLayout != null && File.Exists(file))
        {
            var previous = ReadDistribution(root, Channel, Archive);
            if (previous?.NativeLayout != null && Matches(previous))
                VerifiedLayouts = new[] { previous.NativeLayout }.Concat(previous.VerifiedLayouts ?? Array.Empty<string>())
                    .Where(value => value?.Length == 64 && value != NativeLayout).Distinct(StringComparer.Ordinal).Take(8).ToArray();
        }
        using var output = new MemoryStream();
        new DataContractJsonSerializer(typeof(CnFrameworkPatch)).WriteObject(output, this);
        var data = ProtectedData.Protect(output.ToArray(), Purpose, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, data);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
#endif
}
