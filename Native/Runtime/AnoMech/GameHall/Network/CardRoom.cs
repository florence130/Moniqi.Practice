using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Cryptography;
using AnoMech.Network;

namespace Starlit.Online;

// Pumped only by the game's framework thread. The link's workers just frame bytes.
internal sealed partial class CardRoom : IDisposable
{
    private sealed record Guest(SeatChannel Channel,TrafficBudget Budget)
    {
        internal long LastSeen=Environment.TickCount64;
    }
    private readonly TataruLink link;
    private readonly string alias;
    private readonly ECDiffieHellman exchange=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] publicKey;
    private readonly Dictionary<Guid,Guest> peers=[];
    private readonly Match? match;
    private SeatChannel? toHost;
    private Guid owner;
    private bool greeted,disposed;
    private long lastPulse,lastResponse;
    private string failure="";
    internal TableView? View {get;private set;}
    internal string Code=>link.Code;
    internal bool IsHost=>link.IsHost;
    internal bool Connected=>link.Up && View!=null && failure.Length==0;
    internal bool CanStart=>Connected && match?.CanStart==true;
    internal bool CanNext=>IsHost && View?.Game?.Step==Step.Finished;
    internal bool AllowBot {get;}
    internal string Failure=>failure.Length!=0?failure:link.Error;
    internal Task Ended=>link.Ended;
    internal string Diagnostic=>link.Diagnostic;
    internal string Notice {get;private set;}="";
    internal string Status=>Failure.Length>0?Failure:!link.Up?"正在连接塔塔露中继…":View==null?"正在申请牌桌席位…":
        View.Game!=null?View.Game.Step==Step.Finished?"本局已结算":"牌局进行中":
        !View.Players[0].Ready?"进入牌室后，点击牌桌入座准备。":CanStart?"牌友已准备，请房主开始发牌。":
        IsHost?"等待牌友加入并入座。":"已准备，等待房主发牌。";
    internal CardRoom(string address,string code,string name,bool allowBot)
    {
        if(!Names.Valid(name))throw new ArgumentException("牌桌昵称请用 1 至 8 个汉字、字母或数字。");
        alias=name;AllowBot=allowBot;publicKey=exchange.ExportSubjectPublicKeyInfo();link=new(address,code);
        if(IsHost){match=new(link.Id,name,allowBot);owner=link.Id;}
    }
    private void Publish()
    {
        View=match!.View(link.Id);
        foreach(var (id,peer) in peers)link.Send(peer.Channel.Write(new Reply(match.View(id)),publicKey));
    }
    private void Drop(Guid id)
    {
        if(!peers.Remove(id,out var guest))return;
        guest.Channel.Dispose();match!.Release(id);Publish();
    }
    private void HostPacket(Guid sender,Envelope m)
    {
        if(m is {Sequence:0,Key:{Length:91} key,Alias:not null} && m.To==Guid.Empty && Names.Valid(m.Alias))
        {
            if(peers.ContainsKey(sender))return;
            if(peers.Count>=2 || match!.Game!=null)
            {
                link.Send(Wire.Encode(new(Wire.Protocol,sender,0,Denied:match!.Game!=null?"playing":"full")));return;
            }
            var channel=new SeatChannel(exchange,link.Id,sender,key);
            if(!match.Join(sender,m.Alias)){channel.Dispose();return;}
            peers.Add(sender,new(channel,new(30,64*1024)));Publish();return;
        }
        if(!peers.TryGetValue(sender,out var peer))return;
        peer.Budget.Message();
        if(peer.Channel.Read<Request>(m) is not {} request)return;
        peer.LastSeen=Environment.TickCount64;
        if(request.Action=="leave"){Drop(sender);return;}
        if(request.Action=="sync"){link.Send(peer.Channel.Write(new Reply(match!.View(sender))));return;}
        if(match!.Apply(sender,request))Publish();
        else link.Send(peer.Channel.Write(new Reply(match.View(sender),"retry")));
    }
    private void GuestPacket(Guid sender,Envelope m)
    {
        if(m.To!=link.Id || owner!=Guid.Empty && sender!=owner)return;
        if(toHost==null)
        {
            if(m.Denied!=null){failure=m.Denied=="playing"?"该桌已经开局。":"牌桌已满。";return;}
            if(m.Key is not {Length:91})return;
            toHost=new SeatChannel(exchange,link.Id,sender,m.Key);owner=sender;
        }
        if(toHost.Read<Reply>(m) is not { } reply)return;
        if(reply.Closed){failure="房主已解散牌桌。";return;}
        if(reply.Table==null || !reply.Table.Valid() || reply.Table.Players[0].Owner || reply.Table.Players[0].Name!=alias ||
            (reply.Table.Game?.Revision??0)<(View?.Game?.Revision??0))return;
        View=reply.Table;lastResponse=Environment.TickCount64;
        Notice=reply.Error==null?"":"牌况已刷新，请重新选择。";
    }
    internal bool Submit(Request request)
    {
        if(!Connected)return false;
        if(IsHost)
        {
            if(!match!.Apply(link.Id,request))return false;
            Publish();return true;
        }
        if(toHost==null || request.Action is "start" or "next")return false;
        link.Send(toHost.Write(request));return true;
    }
    internal void Pump(double delta)
    {
        // A normal relay close can race the final owner message. A guest should
        // process the already queued disband notification before reporting a loss.
        if(disposed || failure.Length!=0 || !link.Up && (!greeted || IsHost))return;
        long now=Environment.TickCount64;
        if(!greeted)
        {
            lastPulse=lastResponse=now;greeted=true;
            if(IsHost)Publish();else link.Send(Wire.Encode(new(Wire.Protocol,Guid.Empty,0,publicKey,Alias:alias)));
        }
        for(int i=0;i<32 && link.TryRead(out var p);i++)
        {
            if(Wire.Decode(p.Body) is not { } message)continue;
            try{if(IsHost)HostPacket(p.Peer,message);else GuestPacket(p.Peer,message);}
            catch(TrafficLimitException){if(IsHost)Drop(p.Peer);}
            catch(Exception ex) when(ex is InvalidDataException or CryptographicException or ArgumentException){/* Reject malformed data locally. */}
            if(failure.Length!=0)return;
        }
        if(!link.Up)return;
        if(IsHost)
        {
            foreach(var id in peers.Where(p=>now-p.Value.LastSeen>30000).Select(p=>p.Key).ToArray())Drop(id);
            if(match!.Tick(delta))Publish();
        }
        else
        {
            if(now-lastResponse>(View==null?12000:30000)){failure=View==null?"房主未响应，请检查邀请码与牌室版本。":"与房主的连接已超时。";return;}
            if(toHost!=null && now-lastPulse>4000){lastPulse=now;link.Send(toHost.Write(new Request("sync")));}
        }
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        if(toHost!=null){if(link.Up)link.Send(toHost.Write(new Request("leave")));toHost.Dispose();}
        foreach(var peer in peers.Values){if(link.Up)link.Send(peer.Channel.Write(new Reply(Closed:true)));peer.Channel.Dispose();}
        peers.Clear();link.Dispose();exchange.Dispose();
    }
}
