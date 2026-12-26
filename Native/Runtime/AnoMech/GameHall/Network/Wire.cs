using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starlit.Online;

// Table coordinates and sheet rows only. The sender never names a destination actor.
internal sealed record TableAvatar(PartyAppearance? Look, bool Sitting, float X, float Z, float Yaw,
    RoomEmotes Motion = default, long GestureId = 0)
{
    internal bool Valid() => (Look == null || Look.Valid) && X * X + Z * Z <= 16 * 16 &&
        MathF.Abs(Yaw) <= MathF.Tau && GestureId >= 0 && (Motion.Gesture == 0 || GestureId > 0) &&
        (!Sitting || Motion.Loop is 0 or 50 && !Motion.WeaponDrawn);
    internal TableAvatar Held() => Motion.Gesture == 0 ? this : this with { Motion = Motion.Held };
}
internal sealed record Player(string Name, bool Human, bool Ready, bool Owner, TableAvatar? Avatar = null);
internal sealed record TableView(Player[] Players, SeatSnapshot? Game)
{
    // The host is always at physical chair zero. Hand, score and UI indices stay viewer-relative.
    internal int MyChair => (3 - Array.FindIndex(Players, p => p.Owner)) % 3;
    internal bool Valid()=>Players is {Length:3} && Players.All(p=>p!=null && Names.Valid(p.Name) &&
        (p.Human?(Game==null || p.Ready) && p.Avatar?.Valid()!=false:!p.Ready && !p.Owner && p.Avatar==null)) &&
        Players.Count(p=>p.Owner)==1 && Players[0].Human && (Game==null || Game.Valid());
}
internal static class Names
{
    internal static bool Valid(string? name)=>name is {Length:>0 and <=8} && name.All(c=>char.IsLetterOrDigit(c) || c is '-' or '_' or '·');
}
internal sealed record Request(string Action,int Revision=0,int Bid=0,ulong Cards=0,TableAvatar? Avatar=null);
internal sealed record Reply(TableView? Table=null,string? Error=null,bool Closed=false);
internal sealed record Envelope(string Protocol,Guid To,long Sequence,byte[]? Key=null,byte[]? Data=null,string? Alias=null,string? Denied=null);
internal static class Wire
{
    internal const string Protocol="starlit.ddz.3";
    internal static readonly JsonSerializerOptions Json=new(){MaxDepth=12,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    internal static byte[] Encode(Envelope message)=>JsonSerializer.SerializeToUtf8Bytes(message,Json);
    internal static Envelope? Decode(byte[] input)
    {
        try{return JsonSerializer.Deserialize<Envelope>(input,Json) is {Protocol:Protocol,Sequence:>=0} m ? m:null;}
        catch(JsonException){return null;}
    }
}

// Each seat's private view remains bound to that seat across link replacement.
internal sealed class SeatChannel : IDisposable
{
    private readonly Guid me,other;
    private readonly AesGcm outbound,inbound;
    private long sent,received;
    internal SeatChannel(ECDiffieHellman mine,Guid self,Guid peer,byte[] remoteKey)
    {
        if(remoteKey.Length!=91 || self==Guid.Empty || peer==Guid.Empty || self==peer)throw new InvalidDataException();
        using var remote=ECDiffieHellman.Create();remote.ImportSubjectPublicKeyInfo(remoteKey,out int read);
        if(read!=remoteKey.Length || remote.ExportParameters(false).Curve.Oid.Value!=ECCurve.NamedCurves.nistP256.Oid.Value)throw new InvalidDataException();
        AesGcm Create(Guid from,Guid to)
        {
            byte[] key=mine.DeriveKeyFromHash(remote.PublicKey,HashAlgorithmName.SHA256,from.ToByteArray(),to.ToByteArray());
            try{return new(key,16);}finally{CryptographicOperations.ZeroMemory(key);}
        }
        me=self;other=peer;outbound=Create(me,other);inbound=Create(other,me);
    }
    internal byte[] Write<T>(T payload,byte[]? publicKey=null)
    {
        byte[] raw=JsonSerializer.SerializeToUtf8Bytes(payload,Wire.Json);
        byte[] data=new byte[28+raw.Length];RandomNumberGenerator.Fill(data.AsSpan(0,12));
        var seq=++sent;
        outbound.Encrypt(data.AsSpan(0,12),raw,data.AsSpan(28),data.AsSpan(12,16),BitConverter.GetBytes(seq));
        return Wire.Encode(new(Wire.Protocol,other,seq,publicKey,data));
    }
    internal T? Read<T>(Envelope m) where T:class
    {
        if(m.To!=me || m.Sequence<=received || m.Data is not {Length:>28 and <=8192} data)return null;
        Span<byte> raw=stackalloc byte[data.Length-28];
        try
        {
            inbound.Decrypt(data.AsSpan(0,12),data.AsSpan(28),data.AsSpan(12,16),raw,BitConverter.GetBytes(m.Sequence));
            var result=JsonSerializer.Deserialize<T>(raw,Wire.Json);received=m.Sequence;return result;
        }
        catch(Exception e) when(e is CryptographicException or JsonException){return null;}
    }
    public void Dispose(){outbound.Dispose();inbound.Dispose();}
}
