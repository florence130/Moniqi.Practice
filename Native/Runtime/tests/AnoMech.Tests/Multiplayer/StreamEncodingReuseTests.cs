using System.Net.WebSockets;
using System.Text.Json;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class StreamEncodingReuseTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void FirstSendAndGapReplayKeepTheSameEightSeatPacketAndRoomEvents(bool compress)
    {
        var host = new SessionStream(Guid.NewGuid(), true, 42, () => 1000);
        var peers = Enumerable.Range(1, 7).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var peer in peers) host.Hello(peer, 17, -1);
        var packets = Enumerable.Range(1, 8).Select(i => (GamePacket)new SetPosPacket((uint)i, i, 0, -i, 0.25f)).ToList();
        var events = new RoomEvents(Guid.NewGuid(), 1, ["00|cast|start"]);
        var frame = host.Prepare(new GamePacketsMessage(packets, events));
        var expected = RelayClient.Encode(frame.Message, compress);
        var raw = JsonSerializer.SerializeToUtf8Bytes(frame.Message);
        Assert.That(frame.Json, Is.EqualTo(raw));

        // Live collections can change after numbering. Neither path may serialize them again.
        packets.Clear();
        events.Lines[0] = "changed";
        var sent = RelayClient.Encode(frame, compress);
        Assert.That(sent.Type, Is.EqualTo(compress ? WebSocketMessageType.Binary : WebSocketMessageType.Text));
        Assert.That(sent.Bytes, Is.EqualTo(expected.Bytes));
        if (!compress) Assert.That(sent.Bytes, Is.SameAs(frame.Json));
        Assert.That(RelayWire.Decode(sent.Bytes, compress, new TrafficBudget()), Is.EqualTo(raw));
        var received = (GamePacketsMessage)RelayClient.Read(sent.Bytes, compress, true, host.Self, new TrafficBudget())!;
        Assert.That(received.Packets.Count, Is.EqualTo(8));
        Assert.That(received.Events!.Lines, Is.EqualTo(new[] { "00|cast|start" }));
        Assert.That((received.Seq, received.Epoch), Is.EqualTo((1L, 0L)));

        foreach (var peer in peers.Skip(1)) host.Pong(peer, 17, 0, 1);
        Assert.That(host.Logged, Is.EqualTo(1));
        Assert.That(JsonSerializer.SerializeToUtf8Bytes(host.Resend(peers[0], 1).Single()), Is.EqualTo(raw));
        host.Pong(peers[0], 17, 0, 1);
        Assert.That(host.Logged, Is.Zero);
    }

    [Test]
    public void SmallFirstSendSurvivesImmediateTrimAndPeerEpochSurvivesReconnect()
    {
        var host = new SessionStream(Guid.NewGuid(), true, 19, () => 1000);
        var start = host.Prepare(new StartMessage());
        Assert.That(host.Logged, Is.Zero);
        var sent = RelayClient.Encode(start, true);
        Assert.That(sent.Type, Is.EqualTo(WebSocketMessageType.Text));
        Assert.That(sent.Bytes, Is.SameAs(start.Json));
        Assert.That(sent.Bytes, Is.EqualTo(JsonSerializer.SerializeToUtf8Bytes(start.Message)));

        var peer = new SessionStream(Guid.NewGuid(), false, 23, () => 1000);
        var entered = peer.Prepare(new EnteredMessage(peer.Self));
        Assert.That((entered.Message.Seq, entered.Message.Epoch), Is.EqualTo((1L, 23L)));
        var replay = peer.State(host.Self, 23, host.Sent, 0).Single();
        Assert.That(RelayClient.Encode(replay, false).Bytes, Is.EqualTo(entered.Json));
    }

    [Test]
    public void PrivateInputsAndUnsequencedUpdatesBypassThePublicLog()
    {
        var host = new SessionStream(Guid.NewGuid(), true, 19, () => 1000);
        var owner = Guid.NewGuid();
        host.Hello(owner, 17, -1);
        var input = JsonSerializer.SerializeToElement(new { op = "create", id = "seat", padding = new string('x', 300) });
        var batch = new SeatInputsMessage(owner, Guid.NewGuid(), Guid.NewGuid(), 1, [input]);
        var frame = host.Prepare(batch);
        var sent = RelayClient.Encode(frame, true);
        Assert.That(frame.Json, Is.Null);
        Assert.That(sent.Type, Is.EqualTo(WebSocketMessageType.Text));
        Assert.That(RelayWire.SeatDestination(sent.Bytes), Is.EqualTo(owner));
        Assert.That(host.Prepare(new RolesSnapshotMessage([], batch.Pull)).Json, Is.Null);
        Assert.That(host.Logged, Is.Zero);
        Assert.That(host.Prepare(new StartMessage()).Message.Seq, Is.EqualTo(1));
        var peer = new SessionStream(owner, false, 17, () => 1000);
        var choices = new SeatChoicesMessage(owner, batch.Pull, batch.Stream, 1, 1, ["skill"]);
        Assert.That(peer.Prepare(choices).Json, Is.Null);
        Assert.That(peer.Sent, Is.Zero);
    }
}
