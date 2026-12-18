using System.Net.WebSockets;
using System.Text.Json;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class SeatRotationRoutingTests
{
    [Test]
    public void OnlyOwnerReceivesPrivateJobInputsWithoutHolesInPublicSequence()
    {
        var owner = Guid.NewGuid();
        var host = new SessionStream(Guid.NewGuid(), true, 1, () => 1000);
        var feed = new MultiplayerManager.SeatFeed(owner, Guid.NewGuid(), "seat");
        feed.Inputs.Add(JsonSerializer.SerializeToElement(new { op = "create", id = "seat", padding = new string('x', 300) }));
        var first = host.Number(new StartMessage());
        var batch = host.Number(feed.TakeBatch());
        var encoded = RelayClient.Encode(batch, true);
        Assert.That(encoded.Type, Is.EqualTo(WebSocketMessageType.Text));
        Assert.That(RelayWire.SeatDestination(encoded.Bytes), Is.EqualTo(owner));
        Assert.That(RelayWire.SeatDestination(encoded.Bytes.AsSpan(0, 29)), Is.Null);
        Assert.That(RelayWire.SeatDestination(RelayClient.Encode(first, false).Bytes), Is.Null);
        Assert.That(batch.Seq, Is.Zero);
        Assert.That(host.Number(new StartMessage()).Seq, Is.EqualTo(first.Seq + 1));
    }

    [Test]
    public void LostPrivateInputsReplayInOrderWithBoundedHistory()
    {
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "seat");
        using var seat = new SeatRotation();
        var batches = Enumerable.Range(1, 100).Select(_ => feed.TakeBatch()).ToArray();
        Assert.That(seat.RequestGap(batches[0], 500), Is.False);
        Assert.That(seat.RequestGap(batches[1], 501), Is.True);
        Assert.That(seat.RequestGap(batches[2], 502), Is.False);
        Assert.That(feed.Replay(1, 900), Is.Empty);
        Assert.That(feed.Replay(98, 1000).Select(b => b.Serial), Is.EqualTo(new[] {98,99,100}));
        Assert.That(feed.Replay(98, 1020), Is.Empty);
    }
}
