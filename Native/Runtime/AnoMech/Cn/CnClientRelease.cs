#nullable enable
using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace AnoMech.Cn;

[DataContract]
internal sealed class CnClientRelease
{
    internal static readonly CnClientRelease Current = Read();

    [DataMember(IsRequired = true)] public string GameVersion { get; private set; } = string.Empty;
    [DataMember(IsRequired = true)] public string ExecutableSha256 { get; private set; } = string.Empty;
    [DataMember(IsRequired = true)] public string FfcsSha256 { get; private set; } = string.Empty;
    [DataMember(IsRequired = true)] public string FfcsVersion { get; private set; } = string.Empty;
    [DataMember(IsRequired = true)] public string DalamudSha256 { get; private set; } = string.Empty;
    [DataMember] public string? HashListSha256 { get; private set; }
    [DataMember(IsRequired = true)] public string DalamudVersion { get; private set; } = string.Empty;
    [DataMember(IsRequired = true)] public string MinimumDalamudVersion { get; private set; } = string.Empty;
    [DataMember(IsRequired = true)] public string LuminaVersion { get; private set; } = string.Empty;

    [DataContract]
    internal sealed class BluePair
    {
        [DataMember(IsRequired = true)] public string DalamudVersion { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string ArchiveSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string HashListSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string DalamudSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string FfcsSha256 { get; private set; } = string.Empty;
    }
    [DataMember] public BluePair[]? PreviousBlue { get; private set; }

    [DataContract]
    internal sealed class SoilBuild
    {
        [DataMember(IsRequired = true)] public string Release { get; private set; } = string.Empty;
        [DataMember] public long ArchiveAssetId { get; private set; }
        [DataMember(IsRequired = true)] public string DalamudVersion { get; private set; } = string.Empty;
        [DataMember] public string? LuminaVersion { get; private set; }
        [DataMember] public string? LuminaSha256 { get; private set; }
        [DataMember(IsRequired = true)] public string DalamudSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string FfcsVersion { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string FfcsSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string ArchiveSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string HashListSha256 { get; private set; } = string.Empty;
    }

    [DataMember] public SoilBuild? Soil { get; private set; }
    [DataMember] public SoilBuild[]? CompatibleSoil { get; private set; }
    [DataMember] public SoilBuild[]? PreviousSoil { get; private set; }

    // Recognize existing installations across ABI changes without accepting those pairs at runtime.
    internal System.Collections.Generic.IEnumerable<SoilBuild> SoilDistributions
    {
        get
        {
            foreach (var build in SoilBuilds) yield return build;
            if (PreviousSoil != null)
                foreach (var build in PreviousSoil) yield return build;
        }
    }

    // CompatibleSoil contains reviewed file sets. PreviousSoil is discovery-only.
    internal System.Collections.Generic.IEnumerable<SoilBuild> SoilBuilds
    {
        get
        {
            if (Soil == null) yield break;
            yield return Soil;
            if (CompatibleSoil == null) yield break;
            foreach (var build in CompatibleSoil)
                if (CnFrameworkPatch.AcceptsDalamud(Version.Parse(build.DalamudVersion)) &&
                    CnFrameworkPatch.SameNativeFamily(Version.Parse(Soil.FfcsVersion), Version.Parse(build.FfcsVersion)) &&
                    (build.LuminaVersion == null || build.LuminaVersion == Soil.LuminaVersion || build.LuminaSha256?.Length == 64))
                    yield return build;
        }
    }

    [DataContract]
    internal sealed class KeepaliveProfile
    {
        [DataMember(IsRequired = true)] public string GameVersion { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string ExecutableSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public ushort Opcode { get; private set; }
        [DataMember] public string PacketContract { get; private set; } = string.Empty;
    }

    [DataMember(IsRequired = true)] public KeepaliveProfile KeepaliveReference { get; private set; } = null!;

    internal string? LegacyZoneUnavailableReason(string runningExecutableSha256)
    {
        if (KeepaliveReference == null || KeepaliveReference.Opcode == 0 || KeepaliveReference.PacketContract != "cn-zoneup-48-v1")
            return $"塔塔露帮手缺少客户端 {GameVersion} 的练习场心跳配置。";
        if (!string.Equals(KeepaliveReference.ExecutableSha256, runningExecutableSha256, StringComparison.OrdinalIgnoreCase))
            return $"当前客户端无法使用塔塔露帮手的旧版场地服务（参考版本 {KeepaliveReference.GameVersion}）。";
        return null;
    }

    internal static string DescribeCompatibilityFailure(string reason)
    {
        if (reason.StartsWith("Moniqi has no verified keepalive profile for CN client ", StringComparison.Ordinal))
            return "塔塔露帮手尚未适配此国服客户端，练习暂不可用。";
        if (reason == "The CN keepalive opcode did not match the pinned packet contract.")
            return "国服客户端的心跳消息编号与练习插件保存的版本不符。";
        return reason;
    }

    private static CnClientRelease Read()
    {
        using var stream = typeof(CnClientRelease).Assembly.GetManifestResourceStream("Moniqi.CnClientBuild.json")
            ?? throw new InvalidDataException("Missing embedded CN client build.");
        return new DataContractJsonSerializer(typeof(CnClientRelease)).ReadObject(stream) as CnClientRelease
            ?? throw new InvalidDataException("Invalid embedded CN client build.");
    }
}
