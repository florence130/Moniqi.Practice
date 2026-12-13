using System;
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AnoMech.Control;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class PracticeCompatibilityConnectionTests
{
    [Test]
    public async Task DiagnosticPluginAnswersAcrossReconnectsWithoutSchedulingPractice()
    {
        const string reason = "国服心跳配置尚未通过 Moniqi 兼容检查。";
        using var runtime = new ControlRuntime(() => true);
        var name = "moniqi-compat-test-" + Guid.NewGuid().ToString("N");
        using var server = new ControlPipeServer(runtime, name);
        await server.Ready.WaitAsync(TimeSpan.FromSeconds(5));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        string? previousSession = null;
        string? runtimeId = null;
        var commandId = Guid.NewGuid().ToString("D");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(timeout.Token);
            var hello = await Exchange(pipe, Request("hello"), timeout.Token);
            Assert.That(hello.ok, Is.True);
            Assert.That(hello.session, Is.Not.Empty.And.Not.EqualTo(previousSession));
            if (previousSession != null)
            {
                var stale = await Exchange(pipe, Request("status", previousSession), timeout.Token);
                Assert.That(stale.code, Is.EqualTo("session"));
                Assert.That(hello.snapshot.runtimeId, Is.EqualTo(runtimeId));
            }
            else
            {
                Assert.That(hello.snapshot.state, Is.EqualTo("starting"));
                runtime.ReportCompatibilityFailure(reason);
            }
            previousSession = hello.session;
            runtimeId = hello.snapshot.runtimeId;
            var status = await Exchange(pipe, Request("status", hello.session), timeout.Token);
            Assert.That(status.ok, Is.True);
            Assert.That(status.snapshot.state, Is.EqualTo("compatibility"));
            Assert.That(status.snapshot.blockReason, Is.EqualTo(reason));
            Assert.That(status.snapshot.pluginVersion, Is.EqualTo(typeof(ControlRuntime).Assembly.GetName().Version!.ToString()));
            Assert.That(status.snapshot.capabilities, Is.Empty);
            var enter = Request("command", hello.session);
            enter.requestId = commandId;
            enter.command = new ControlCommand { action = "enter", runtimeId = runtimeId, expectedGeneration = status.snapshot.generation };
            var rejected = await Exchange(pipe, enter, timeout.Token);
            Assert.That(rejected.ok, Is.False);
            Assert.That(rejected.message, Is.EqualTo(reason));
            Assert.That(rejected.receipt, Is.Null);
            runtime.Tick();
            var receipt = Request("receipt", hello.session);
            receipt.queryCommandId = commandId;
            Assert.That((await Exchange(pipe, receipt, timeout.Token)).code, Is.EqualTo("unknown"));
        }
        Assert.That(runtime.SnapshotsCaptured, Is.Zero);
    }

    [Test]
    public async Task TwoRoomControlsDeliverOnlyToTheirSelectedRuntime()
    {
        var a = new PracticeAdapter();
        var b = new PracticeAdapter();
        using var first = new ControlRuntime(a, () => true);
        using var second = new ControlRuntime(b, () => true);
        first.Tick();
        second.Tick();
        var prefix = Guid.NewGuid().ToString("N");
        var nameA = prefix + ControlContract.ProcessPipe(123);
        var nameB = prefix + ControlContract.ProcessPipe(456);
        using var serverA = new ControlPipeServer(first, nameA);
        using var serverB = new ControlPipeServer(second, nameB);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await Task.WhenAll(serverA.Ready, serverB.Ready).WaitAsync(timeout.Token);
        using var pipeA = new NamedPipeClientStream(".", nameA, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var pipeB = new NamedPipeClientStream(".", nameB, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(pipeA.ConnectAsync(timeout.Token), pipeB.ConnectAsync(timeout.Token));
        var helloA = await Exchange(pipeA, Request("hello"), timeout.Token);
        var helloB = await Exchange(pipeB, Request("hello"), timeout.Token);
        Assert.That(helloA.snapshot.runtimeId, Is.Not.EqualTo(helloB.snapshot.runtimeId));
        var request = Request("command", helloB.session);
        request.command = new() { action = "openRooms", runtimeId = helloB.snapshot.runtimeId, expectedGeneration = helloB.snapshot.generation };
        Assert.That((await Exchange(pipeB, request, timeout.Token)).ok, Is.True);
        first.Tick();
        second.Tick();
        Assert.That(a.Starts, Is.Zero);
        Assert.That(b.Starts, Is.EqualTo(1));
    }

    [Test]
    public void DesktopRoomStatusIsNegotiatedAndRequestsKeepTheirRoomInputs()
    {
        var adapter = new PracticeAdapter();
        using var runtime = new ControlRuntime(adapter, () => true);
        runtime.Tick();
        var old = runtime.OpenConnection().Process(Request("hello"));
        Assert.That(JsonSerializer.Serialize(old, ControlJson.Options), Does.Not.Contain("\"room\":"));
        var connection = runtime.OpenConnection();
        var request = Request("hello");
        request.queryCommandId = ControlContract.DesktopRoomsFeature;
        var hello = connection.Process(request);
        Assert.That(hello.snapshot.room.members, Is.EqualTo(new[] { "Host", "Guest" }));
        var join = Request("command", hello.session);
        join.command = new() { action = "joinRoom", runtimeId = hello.snapshot.runtimeId, expectedGeneration = hello.snapshot.generation,
            roomOptions = new() { invite = "MQ1-C0A8012A-1ED2-ABCD23" } };
        Assert.That(connection.Process(join).ok, Is.True);
        runtime.Tick();
        Assert.That(adapter.Invite, Is.EqualTo(join.command.roomOptions.invite));
    }

    private sealed class PracticeAdapter : IRuntimeControlAdapter
    {
        public long Revision => 0;
        public int Starts { get; private set; }
        public string? Invite { get; private set; }
        public RuntimeSnapshot Capture() => new() { state = "ready", room = new() { members = ["Host", "Guest"] }, capabilities = ["command.start", "command.openRooms", "command.joinRoom"] };
        public void Tick() { }
        public void Begin(ControlCommand command, Action<ControlOutcome> completed)
        {
            Invite = command.roomOptions?.invite;
            Starts++;
            completed(new(true, "started"));
        }
    }

    [Test]
    public async Task ConnectedConsoleCanStartPracticeAfterTheFirstSnapshotOnTheSamePipe()
    {
        using var runtime = new ControlRuntime(() => true);
        var name = "moniqi-startup-test-" + Guid.NewGuid().ToString("N");
        using var server = new ControlPipeServer(runtime, name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await server.Ready.WaitAsync(timeout.Token);
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(timeout.Token);
        var hello = await Exchange(pipe, Request("hello"), timeout.Token);
        Task<ControlResponse> Start(long generation)
        {
            var request = Request("command", hello.session);
            request.command = new() { action = "start", runtimeId = hello.snapshot.runtimeId, expectedGeneration = generation };
            return Exchange(pipe, request, timeout.Token);
        }

        Assert.That(hello.snapshot.state, Is.EqualTo("starting"));
        Assert.That((await Start(hello.snapshot.generation)).receipt, Is.Null);
        var adapter = new PracticeAdapter();
        runtime.Attach(adapter);
        Assert.That((await Start(hello.snapshot.generation)).code, Is.EqualTo("unavailable"));
        runtime.Tick();
        var ready = await Exchange(pipe, Request("status", hello.session), timeout.Token);
        Assert.That(ready.session, Is.EqualTo(hello.session));
        Assert.That(ready.snapshot.runtimeId, Is.EqualTo(hello.snapshot.runtimeId));
        Assert.That(ready.snapshot.state, Is.EqualTo("ready"));
        Assert.That((await Start(hello.snapshot.generation)).code, Is.EqualTo("rejected"));
        Assert.That((await Start(ready.snapshot.generation)).code, Is.EqualTo("queued"));
        runtime.Tick();
        Assert.That(adapter.Starts, Is.EqualTo(1));
        runtime.Dispose();
        Assert.That((await Exchange(pipe, Request("status", hello.session), timeout.Token)).code, Is.EqualTo("closed"));
        Assert.Throws<ObjectDisposedException>(() => runtime.Attach(adapter));
    }

    private static ControlRequest Request(string operation, string session = "") => new()
    { requestId = Guid.NewGuid().ToString("D"), operation = operation, session = session };

    private static async Task<ControlResponse> Exchange(NamedPipeClientStream pipe, ControlRequest request, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(request, ControlJson.Options);
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await pipe.WriteAsync(header, token);
        await pipe.WriteAsync(payload, token);
        await pipe.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        Assert.That(length, Is.InRange(1, ControlContract.MaxFrameBytes));
        var response = new byte[length];
        await pipe.ReadExactlyAsync(response, token);
        return JsonSerializer.Deserialize<ControlResponse>(response, ControlJson.Options)!;
    }
}
