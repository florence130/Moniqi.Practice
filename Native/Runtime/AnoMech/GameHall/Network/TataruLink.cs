using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using AnoMech.Network;
using AnoMech.Multiplayer;

namespace Starlit.Online;

// Uses the Tataru relay handshake and authenticated envelope. Card rooms have their own
// application messages and cannot submit combat actions to the practice room manager.
internal sealed class TataruLink : IDisposable
{
    internal sealed record Message(Guid Peer,bool Host,byte[] Body);
    private sealed record Greeting(int RelayVersion,string[]? Capabilities,Guid PeerId,string? SessionCode);
    private static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,MaxDepth=8};
    private readonly CancellationTokenSource stop=new();
    private readonly ClientWebSocket socket=new();
    private readonly Channel<byte[]> outbound=Channel.CreateBounded<byte[]>(64);
    private readonly Channel<Message> inbound=Channel.CreateBounded<Message>(128);
    private readonly Task lifetime;
    private volatile string code="",error="";
    internal string Error=>error;
    internal string Diagnostic {get;private set;}="";
    internal string Code=>code;
    internal bool IsHost {get;}
    internal Guid Id {get;}
    internal bool Up=>Code.Length==RelayWire.CodeLength && Error.Length==0 && !disposed;
    internal static string Default=>DefaultRelay.Url;
    internal Task Ended=>lifetime;
    private volatile bool disposed;
    internal static bool ValidCode(string value)=>RelayWire.IsValidCode(value);
    internal static bool Endpoint(string value,out Uri uri)
    {
        uri=null!;
        if(!Uri.TryCreate(value,UriKind.Absolute,out var parsed) || string.IsNullOrWhiteSpace(parsed.Host) ||
            parsed.Scheme!="wss" && !(parsed.Scheme=="ws" && parsed.IsLoopback) || parsed.Query!="" || parsed.Fragment!="" || parsed.UserInfo!="" || parsed.Port<=0)return false;
        uri=parsed;return true;
    }
    internal TataruLink(string endpoint,string invite)
    {
        if(!Endpoint(endpoint,out var target))throw new ArgumentException("请使用 wss:// 中继地址。");
        IsHost=string.IsNullOrEmpty(invite);
        if(!IsHost && !ValidCode(invite))throw new ArgumentException("请检查 6 位邀请码。");
        var secret=RelayWire.NewSecret();Id=RelayWire.PeerId(secret);
        socket.Options.SetRequestHeader("X-AnoMech-Protocol",RelayWire.Version.ToString());
        socket.Options.SetRequestHeader("X-AnoMech-Peer-Secret",secret);
        socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(8);
        socket.Options.KeepAliveTimeout=TimeSpan.FromSeconds(12);
        var url=new Uri(target.AbsoluteUri.TrimEnd('/')+(IsHost?"/host":"/session/"+invite));
        lifetime=Task.Run(()=>Run(url,invite));
    }
    internal bool TryRead(out Message packet)=>inbound.Reader.TryRead(out packet!);
    internal void Send(byte[] bytes)
    {
        if(!Up)return;
        if(bytes.Length is 0 or >16384 || !outbound.Writer.TryWrite(bytes))Fail("发送队列已满，请重新加入。");
    }
    private void Fail(string reason){if(disposed)return;error=reason;stop.Cancel();}
    private async Task<byte[]> Receive(WebSocketMessageType kind,int limit,CancellationToken token)
    {
        var buffer=new byte[limit];int size=0;int pieces=0;
        while(true)
        {
            var data=await socket.ReceiveAsync(buffer.AsMemory(size),token).ConfigureAwait(false);
            if(data.MessageType==WebSocketMessageType.Close)throw new EndOfStreamException();
            if(data.MessageType!=kind || ++pieces>32 || !data.EndOfMessage && data.Count+size>=limit)throw new InvalidDataException();
            size+=data.Count;if(data.EndOfMessage)return buffer[..size];
        }
    }
    private async Task Run(Uri url,string invite)
    {
        using var transport=new HttpMessageInvoker(new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=!url.IsLoopback});
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(13));
            await socket.ConnectAsync(url,transport,timeout.Token).ConfigureAwait(false);
            var greeting=JsonSerializer.Deserialize<Greeting>(await Receive(WebSocketMessageType.Text,4096,timeout.Token),Json);
            if(greeting==null || greeting.RelayVersion!=RelayWire.Version || greeting.PeerId!=Id ||
                greeting.Capabilities?.Contains("authenticatedIdentity")!=true || greeting.Capabilities?.Contains("roomModeration")!=true ||
                IsHost && !ValidCode(greeting.SessionCode??""))throw new InvalidDataException();
            code=IsHost?greeting.SessionCode!:invite;
            var sending=WriteLoop();var reading=ReadLoop();
            var completed=await Task.WhenAny(sending,reading).ConfigureAwait(false);
            if(completed==sending && disposed && !sending.IsFaulted && socket.State==WebSocketState.Open)
            {
                using var close=new CancellationTokenSource(1000);
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"",close.Token).ConfigureAwait(false);
            }
            stop.Cancel();
            try{await Task.WhenAll(sending,reading).ConfigureAwait(false);}catch(OperationCanceledException) when(disposed){}
            if(!disposed && error.Length==0)error="已与中继断开。";
        }
        catch(Exception ex)
        {
            if(!disposed)
            {
                for(Exception? cause=ex;cause!=null;cause=cause.InnerException)
                    Diagnostic+=" "+cause.GetType().Name+" "+(cause switch {WebSocketException w=>w.WebSocketErrorCode.ToString(),
                        HttpRequestException h=>h.HttpRequestError+" "+h.StatusCode,System.Net.Sockets.SocketException s=>s.SocketErrorCode.ToString(),_=>""});
                if(url.AbsolutePath.EndsWith("/host") && ex is WebSocketException ws)
                    Diagnostic+=" "+string.Join(",",System.Text.RegularExpressions.Regex.Matches(ws.Message,"\\b[1-5][0-9]{2}\\b").Select(m=>m.Value));
            }
            if(!disposed && error.Length==0) error=ex switch
            {
                EndOfStreamException=>code.Length==0?"房间不存在、已关闭或拒绝连接。":"中继已断开，请重新连接。",
                InvalidDataException or JsonException=>"中继版本不兼容，请检查地址。",
                OperationCanceledException=>"连接超时，请检查网络和中继地址。",
                _=>"无法连接中继，请检查网络和服务器地址。"
            };
        }
        finally{stop.Cancel();outbound.Writer.TryComplete();inbound.Writer.TryComplete();socket.Dispose();}
    }
    private async Task ReadLoop()
    {
        var budget=new TrafficBudget(180,512*1024);
        while(!stop.IsCancellationRequested)
        {
            var frame=await Receive(WebSocketMessageType.Binary,16384+RelayWire.PrefixBytes,stop.Token).ConfigureAwait(false);
            if(frame.Length<=RelayWire.PrefixBytes || frame[0]>1 || frame[21]!=0 || (frame[0]==1)==IsHost)continue;
            var id=new Guid(frame.AsSpan(5,16));if(id==Guid.Empty || id==Id || BitConverter.ToUInt32(frame,1)==0)continue;
            var body=RelayWire.Decode(frame[RelayWire.PrefixBytes..],false,budget,16384);
            if(!inbound.Writer.TryWrite(new(id,frame[0]==1,body)))throw new InvalidDataException();
        }
    }
    private async Task WriteLoop()
    {
        await foreach(var bytes in outbound.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(6000);
            await socket.SendAsync(bytes.AsMemory(),WebSocketMessageType.Text,true,timeout.Token).ConfigureAwait(false);
        }
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;outbound.Writer.TryComplete();
        if(code.Length==0)stop.Cancel();else stop.CancelAfter(1800);
    }
}
