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

    [DataContract]
    internal sealed class KeepaliveProfile
    {
        [DataMember(IsRequired = true)] public string GameVersion { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public string ExecutableSha256 { get; private set; } = string.Empty;
        [DataMember(IsRequired = true)] public ushort Opcode { get; private set; }
    }

    [DataMember(IsRequired = true)] public KeepaliveProfile KeepaliveReference { get; private set; } = null!;

    internal void RequireKeepaliveProfile()
    {
        if (KeepaliveReference == null || KeepaliveReference.Opcode == 0 || !string.Equals(KeepaliveReference.ExecutableSha256, ExecutableSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Moniqi has no verified keepalive profile for CN client {GameVersion}.");
    }

    private static CnClientRelease Read()
    {
        using var stream = typeof(CnClientRelease).Assembly.GetManifestResourceStream("Moniqi.CnClientBuild.json")
            ?? throw new InvalidDataException("Missing embedded CN client build.");
        return new DataContractJsonSerializer(typeof(CnClientRelease)).ReadObject(stream) as CnClientRelease
            ?? throw new InvalidDataException("Invalid embedded CN client build.");
    }
}
