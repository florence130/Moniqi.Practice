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

    internal static string DescribeCompatibilityFailure(string reason)
    {
        if (reason.StartsWith("Moniqi has no verified keepalive profile for CN client ", StringComparison.Ordinal))
            return "Moniqi 尚未验证此国服客户端的心跳配置，练习暂不可用。";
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
