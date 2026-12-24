#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;
using Moniqi.Workbench.Plugin.Transport;

namespace AnoMech.Control;

public sealed class ControlPipeServer : IDisposable
{
    private readonly ControlRuntime runtime;
    private readonly string name;
    private readonly bool optionalLegacyEndpoint;
    private readonly CancellationTokenSource stop = new();
    private readonly object gate = new();
    private NamedPipeServerStream? pipe;
    private int disposed;
    public Task Completion { get; }
    public Task Ready => ready.Task;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ControlPipeServer(ControlRuntime runtime, string pipeName = ControlContract.PipeName, bool optionalLegacyEndpoint = false)
    { this.runtime = runtime; name = pipeName; this.optionalLegacyEndpoint = optionalLegacyEndpoint; Completion = Task.Run(Run); }
    private async Task Run()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                NamedPipeServerStream listener;
                try { listener = LocalPipeSecurity.Create(name); }
                catch (Exception e) when (optionalLegacyEndpoint && (e is IOException or UnauthorizedAccessException)) { return; }
                using var current = listener;
                lock (gate)
                {
                    if (stop.IsCancellationRequested) break;
                    pipe = current;
                }
                ready.TrySetResult();
                try
                {
                    await current.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                    LocalPipeSecurity.VerifyLocalPeer(current);
                    var connection = runtime.OpenConnection();
                    while (current.IsConnected && !stop.IsCancellationRequested)
                    {
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                        deadline.CancelAfter(TimeSpan.FromSeconds(10));
                        var request = await Read(current, deadline.Token).ConfigureAwait(false);
                        var response = connection.Process(request);
                        await Write(current, response, deadline.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException or JsonException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidDataException) { }
                finally { lock (gate) if (pipe == current) pipe = null; }
            }
        }
        catch (Exception error)
        {
            if (!stop.IsCancellationRequested) runtime.RecordFault(PracticeFault.Control, error);
            ready.TrySetException(error);
            throw;
        }
        finally { ready.TrySetCanceled(); }
    }
    private static async Task<ControlRequest> Read(Stream stream, CancellationToken cancellation)
    {
        var header = new byte[4]; await stream.ReadExactlyAsync(header, cancellation).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > ControlContract.MaxFrameBytes) throw new InvalidDataException("Invalid control frame size.");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, cancellation).ConfigureAwait(false);
        return JsonSerializer.Deserialize<ControlRequest>(bytes, ControlJson.Options) ?? throw new JsonException("Null request.");
    }
    private static async Task Write(Stream stream, ControlResponse response, CancellationToken cancellation)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response, ControlJson.Options);
        // Prefer smaller acknowledged pages to truncating the user's report. The next poll
        // resumes at the first event the ACT plugin has not confirmed.
        while (bytes.Length > ControlContract.MaxFrameBytes && response.snapshot?.actHits is { } page)
        {
            if (page.hits.Length <= 1) response.snapshot.actHits = null;
            else page.hits = page.hits[..(page.hits.Length / 2)];
            bytes = JsonSerializer.SerializeToUtf8Bytes(response, ControlJson.Options);
        }
        // Trim only this response copy. Account for UTF-8 escaping and concurrent ACT payloads.
        while (bytes.Length > ControlContract.MaxFrameBytes && response.snapshot?.lastRun is { logs.Length: > 0 } report)
        {
            report.logs = report.logs[((report.logs.Length + 1) / 2)..];
            report.logsTruncated = true;
            bytes = JsonSerializer.SerializeToUtf8Bytes(response, ControlJson.Options);
        }
        if (bytes.Length > ControlContract.MaxFrameBytes) throw new InvalidDataException("Control response exceeds frame size.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        lock (gate) pipe?.Dispose();
        try
        {
            if (!Completion.Wait(TimeSpan.FromSeconds(2))) throw new InvalidOperationException("The old control pipe listener has not stopped; its ownership is retained.");
        }
        catch (AggregateException error) when (error.InnerExceptions.All(e => e is OperationCanceledException or ObjectDisposedException)) { }
        // A pipe disconnect or server stop never leaves the native session.
    }
}
