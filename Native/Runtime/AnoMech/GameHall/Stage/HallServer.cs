using System.Threading;
using System.Threading.Tasks;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using Starlit.Hall;

namespace Starlit.Stage;

// A single outstanding call with an expiry. No game services are used on the pipe thread.
internal sealed class HallServer : IDisposable
{
    private sealed record Call(HallCommand Request,CancellationToken Expiry,TaskCompletionSource<HallState> Result);
    private static readonly JsonSerializerOptions Json = new(){MaxDepth=6,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private readonly CancellationTokenSource stop=new();
    private readonly Task listener;
    private Call? pending;
    internal HallServer()=>listener=Task.Run(Listen);
    private async Task Listen()
    {
        var token=stop.Token;
        while(!token.IsCancellationRequested)
        {
            try
            {
                using var pipe=new NamedPipeServerStream(HallProtocol.Pipe(Environment.ProcessId),PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.CurrentUserOnly|PipeOptions.Asynchronous,8192,8192);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(2400);
                var request=JsonSerializer.Deserialize<HallCommand>(await HallProtocol.Read(pipe,deadline.Token).ConfigureAwait(false),Json);
                if(request==null || request.Operation is not {Length:>0 and <=12} || request.Session is not {Length:<=36} ||
                    request.Address is not {Length:<=384} || request.Invite is not {Length:<=160} || request.Nickname is not {Length:<=16})continue;
                var call=new Call(request,deadline.Token,new(TaskCreationOptions.RunContinuationsAsynchronously));
                Interlocked.Exchange(ref pending,call);
                try
                {
                    var response=await call.Result.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
                    await HallProtocol.Write(pipe,JsonSerializer.Serialize(response,Json),deadline.Token).ConfigureAwait(false);
                }
                finally{Interlocked.CompareExchange(ref pending,null,call);}
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or OperationCanceledException or JsonException or InvalidDataException)
            {
                if(token.IsCancellationRequested)break;
                await Task.Delay(80).ConfigureAwait(false);
            }
        }
    }
    internal void Tick(Func<HallCommand,HallState> handle)
    {
        var call=Interlocked.Exchange(ref pending,null);
        if(call==null || call.Expiry.IsCancellationRequested)return;
        try{call.Result.TrySetResult(handle(call.Request));}
        catch{call.Result.TrySetResult(new(){Error="牌室暂时无法处理，请查看游戏提示。"});throw;}
    }
    public void Dispose()
    {
        stop.Cancel();Interlocked.Exchange(ref pending,null)?.Result.TrySetCanceled();
        _=listener.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}
