using System.Text.Json;
using System.Threading.Channels;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class LanMotionTests
{
    [Test]
    public void ABackloggedWriterKeepsTheLatestPoseOnEachSideOfEveryOrderedEvent()
    {
        var pull = Guid.NewGuid();
        var peer = Guid.NewGuid();
        var queue = Channel.CreateBounded<LanRoomConnection.WriteFrame>(new BoundedChannelOptions(128) { SingleReader = true });
        var bytes = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Enqueue(MpMessage message, int length, TaskCompletionSource? finished = null)
        {
            bytes += length;
            Assert.That(queue.Writer.TryWrite(new(new byte[length], finished, LanMotion.Of(message))), Is.True);
        }
        SelfPoseMessage At(int frame, int group) =>
            new(peer, frame / 10f, 0, 0, 0, 4, 0, false, pull) { Frame = frame, MotionGroup = group };
        for (var i = 1; i <= 40; ++i) Enqueue(At(i, 1), i);
        Enqueue(new GamePacketsMessage([]) { Pull = pull, Seq = 1 }, 111);
        for (var i = 41; i <= 70; ++i) Enqueue(At(i, 1), i);
        Enqueue(At(71, 71) with { VX = 0 }, 71);
        for (var i = 72; i <= 80; ++i) Enqueue(At(i, 72), i);
        Enqueue(At(81, 72) with { Pull = Guid.NewGuid() }, 81);
        Enqueue(At(82, 72) with { Seq = 2 }, 82);
        Enqueue(At(83, 72), 83);
        Enqueue(new GamePacketsMessage([]) { Pull = pull, Seq = 3 }, 112, done);
        var output = new List<int>();
        while (queue.Reader.TryRead(out var first))
        {
            var frame = first.Latest(queue.Reader, ref bytes);
            output.Add(frame.Packet.Length);
            bytes -= frame.Packet.Length;
            frame.Done?.TrySetResult();
        }
        Assert.That(output, Is.EqualTo(new[] { 40, 111, 70, 71, 80, 81, 82, 83, 112 }));
        Assert.That(bytes, Is.Zero);
        Assert.That(done.Task.IsCompletedSuccessfully, Is.True);
    }

    [Test]
    public void StopsTurnsControlChangesAndForcedMovesCannotBePacedAway()
    {
        var pose = new SelfPoseMessage(Guid.NewGuid(), 0, 0, 0, 0, 6, 0, false, Guid.NewGuid());
        var next = pose with { X = .1f };
        Assert.That(LanMotion.Continuous(pose, next), Is.True);
        foreach (var changed in new[]
        {
            next with { VX = 0 }, next with { VX = -6 }, next with { Jumping = true },
            next with { AppliedMove = 1 }, next with { Life = 1 }, next with { Preparing = true },
            next with { SteeringManually = true }, next with { X = 20 }, next with { AutoTarget = 2 },
            next with { SeatRevision = Guid.NewGuid() }, next with { Pull = Guid.NewGuid() }
        }) Assert.That(LanMotion.Continuous(pose, changed), Is.False);
        var host = new RoleState(PartyRole.MainTank, 0, 0, 0, 0, 0, 4, false);
        var guest = new RoleState(PartyRole.OffTank, 0, 0, 0, 0, 0, 0, false);
        Assert.That(LanMotion.Continuous([host, guest], [host with { Z = .1f }, guest]), Is.True);
        foreach (var changed in new[]
        {
            guest with { X = 1 }, guest with { Life = 1 }, guest with { Teleport = 2 },
            guest with { Jumping = true }, guest with { Navigation = new(1, 0, 0, 6, .2f, null, null) }
        }) Assert.That(LanMotion.Continuous([host, guest], [host, changed]), Is.False);
    }

    [Test]
    public void OnlyANewerSampleOfTheSameUnnumberedMotionGroupCanReplaceAFrame()
    {
        var pull = Guid.NewGuid();
        var packet = new RolesSnapshotMessage([], pull) { Frame = 17, MotionGroup = 15, SampleMs = 100 };
        var next = packet with { Frame = 18, SampleMs = 126 };
        var stamp = LanMotion.Of(packet);
        var received = JsonSerializer.Deserialize<MpMessage>(JsonSerializer.Serialize<MpMessage>(next))!;
        Assert.That(stamp.SupersededBy(LanMotion.Of(received)), Is.True);
        foreach (var other in new MpMessage[]
        {
            packet, next with { Frame = 12 }, next with { Seq = 22 }, next with { MotionGroup = 0 },
            next with { MotionGroup = 18, Raise = new(PartyRole.ShieldHealer, 2, PartyRole.MainTank, 3) },
            next with { MotionGroup = 18, HeldBoss = 0x40001000, HeldGeneration = 5 },
            next with { Pull = Guid.NewGuid() }, new GamePacketsMessage([]) { Pull = pull },
            new SelfPoseMessage(Guid.NewGuid(), 1, 0, 0, 0, 0, 0, false, pull) { Frame = 18, MotionGroup = 15 }
        }) Assert.That(stamp.SupersededBy(LanMotion.Of(other)), Is.False);
    }
}
