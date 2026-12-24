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

// Desktop and plugin share the same patch boundary. The desktop authenticates the
// distribution first. The game thread only reads a local, per-user verification receipt.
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

    internal bool NeedsReview => Structs != BaselineStructs &&
        !(Channel == "soil" && CnClientRelease.Current.SoilBuilds.Any(b => b.FfcsSha256 == Structs)) &&
        !(Channel == "blue" && CnClientRelease.Current.PreviousBlue?.Any(b => b.FfcsSha256 == Structs) == true);
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("Moniqi.CnFrameworkPatch.v1");

    internal static bool AcceptsDalamud(Version? current)
    {
        var minimum = Version.Parse(CnClientRelease.Current.MinimumDalamudVersion);
        return current != null && current.Major == minimum.Major && current >= minimum;
    }

    internal static bool SameNativeFamily(Version baseline, Version? current) =>
        current != null && current.Revision >= 0 && current.Major == baseline.Major &&
        current.Minor == baseline.Minor && current.Build == baseline.Build;

    internal static bool AcceptsVersions(string channel, Version? host, Version? structs, Version? lumina)
    {
        var build = CnClientRelease.Current;
        if (channel != "blue" && channel != "soil" || channel == "soil" && build.Soil == null) return false;
        var soil = channel == "soil" ? build.Soil : null;
        var native = Version.Parse(soil?.FfcsVersion ?? build.FfcsVersion);
        return AcceptsDalamud(host) && SameNativeFamily(native, structs) &&
            lumina?.Major == Version.Parse(soil?.LuminaVersion ?? build.LuminaVersion).Major;
    }

    internal static string Digest(string file)
    {
        using var hash = SHA256.Create();
        using var input = File.OpenRead(file);
        return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
    }

    internal static CnFrameworkPatch? Inspect(string root, string channel, string archive, string list,
        Version? advertised = null)
    {
        if (archive?.Length != 64 || list?.Length != 64) return null;
        Version? Identity(string name)
        {
            var identity = AssemblyName.GetAssemblyName(Path.Combine(root, name + ".dll"));
            return identity.Name == name ? identity.Version : null;
        }
        var host = Identity("Dalamud");
        var structs = Identity("FFXIVClientStructs");
        var lumina = Identity("Lumina");
        if ((advertised != null && host != advertised) || !AcceptsDalamud(host) ||
            Identity("Lumina.Excel")?.Major != 7 || Identity("InteropGenerator.Runtime")?.Major != 1 ||
            Identity("Dalamud.Bindings.ImGui")?.Major != 1) return null;
        var build = CnClientRelease.Current;
        if (channel != "blue" && channel != "soil" || channel == "soil" && build.Soil == null) return null;
        var patch = new CnFrameworkPatch {
            Channel = channel, Game = build.ExecutableSha256,
            BaselineStructs = channel == "soil" ? build.Soil!.FfcsSha256 : build.FfcsSha256,
            Archive = archive, List = list, Dalamud = Digest(Path.Combine(root, "Dalamud.dll")),
            Structs = Digest(Path.Combine(root, "FFXIVClientStructs.dll")),
            Lumina = Digest(Path.Combine(root, "Lumina.dll"))
        };
        if (AcceptsVersions(channel, host, structs, lumina)) return patch;
        // The reviewed older Orange SDK used an unversioned Lumina. Only its exact
        // library and native pair may use that exception, even on a publisher repack.
        return channel == "soil" && build.SoilBuilds.Any(b =>
            b.LuminaSha256 == patch.Lumina && b.FfcsSha256 == patch.Structs &&
            b.LuminaVersion == lumina?.ToString() && b.FfcsVersion == structs?.ToString()) ? patch : null;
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

    internal static CnFrameworkPatch? Read(string root, string channel, string? archive = null, Version? advertised = null)
    {
        try
        {
            var digest = Digest(Path.Combine(root, "hashes.json"));
            var file = ReceiptPath(root, digest);
            if (file == null || !File.Exists(file) || new FileInfo(file).Length > 8192) return null;
            var record = Decode(ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser));
            if (record == null || record.Channel != channel || (archive != null && record.Archive != archive)) return null;
            var actual = Inspect(root, channel, record.Archive, digest, advertised);
            return record.Matches(actual) ? record : null;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
            ex is CryptographicException || ex is SerializationException || ex is BadImageFormatException)
        { return null; }
    }

#if NETFRAMEWORK
    internal void Save(string root)
    {
        var file = ReceiptPath(root, List) ?? throw new InvalidDataException("卫月组件目录无效。");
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
