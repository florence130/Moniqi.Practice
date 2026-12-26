using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed class RemotePoseTrackTests
{
    [Test]
    public void JitterBurstAndStopStayBoundedWithoutAdvancingTheEncounter()
    {
        var track = new RemotePoseTrack();
        var time = 45_000_000L;
        float last = 0;
        var movingFrames = 0;
        for (int tick = 0; tick < 125; ++tick)
        {
            // One pause followed by three samples delivered in the same frame.
            if (tick == 60)
                foreach (var t in new[] { 50, 55 })
                    track.Push(new(.06f * t, 0, 0), new(6, 0, 0), time + 10 * t);
            if (tick <= 100 && tick % 5 == 0 && tick is not (50 or 55))
                track.Push(new(.06f * tick, 0, 0), tick < 100 ? new(6, 0, 0) : default, time + 10 * tick);
            var position = track.Advance(.01f, 0).X;
            Assert.That(position - last, Is.InRange(-.001f, .18f), $"Frame {tick}");
            Assert.That(position, Is.LessThanOrEqualTo(6.01f));
            if (position > last) movingFrames++;
            last = position;
        }
        Assert.That(last, Is.EqualTo(6).Within(.001));
        Assert.That(movingFrames, Is.GreaterThan(90));
        Assert.That(track.Velocity, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void RepeatedPacketCannotKeepRunningAndRapidDisplacementsDoNotExtrapolate()
    {
        var track = new RemotePoseTrack();
        for (int i = 0; i < 100; i++)
        {
            track.Push(Vector3.Zero, new(6, 0, 0), 1000 + i * 20);
            Assert.That(track.Advance(.02f, .06f).X, Is.InRange(0, .721f));
        }
        Assert.That(track.Velocity, Is.EqualTo(Vector3.Zero));
        track.Push(new(28, 0, 0), new(60, 0, 0), 3020);
        Assert.That(track.Advance(.15f, .06f).X, Is.EqualTo(28));
        track.Clear();
        track.Push(new(-5, 0, 0), default, 22);
        Assert.That(track.Advance(.01f, .06f).X, Is.EqualTo(-5));
    }

    [Test]
    public void ClaimedSeatGlidesWhileMechanicsReadLatestPositionAndForcedTeleportDiscardsTheWalk()
    {
        var fake = FakeGame.Install();
        var actor = new SimPartyNpc(fake.BattleCharas.LocalPlayer, new Coordinates(() => Vector3.Zero),
            PartyRole.RegenHealer, 24, "healer", ObstacleField.Empty);
        var walk = actor.SimulatedWalk!;
        walk.Seed(new(Vector3.Zero, 0));
        for (int i = 1; i <= 60; ++i)
        {
            var position = new Vector3(i * .1f, 0, 0);
            walk.ApplyOwnerPose(new(position, .3f), new(6, 0, 0), false, 1000 + i * 17);
            Assert.That(actor.Position, Is.EqualTo(position));
            Assert.That(actor.Rotation, Is.EqualTo(.3f));
            walk.Tick(1f / 60, new(true, false, false));
        }
        var packets = fake.Timeline.Rows;
        Assert.That(packets.Count(row => row["kind"] == "move"), Is.InRange(10, 19));
        Assert.That(packets.Any(row => row["kind"] == "set_pos"), Is.False);
        Assert.That(walk.ReportedVelocity.X, Is.EqualTo(6));
        walk.Force(new ForcedMove.Teleport(new(new(1, 0, 1), .8f)));
        for (int i = 0; i < 30; ++i) walk.Tick(.02f, new(true, false, false));
        Assert.That(actor.Position, Is.EqualTo(new Vector3(1, 0, 1)));
        Assert.That(walk.ReportedVelocity, Is.EqualTo(Vector3.Zero));
        Assert.That(packets[^1]["kind"], Is.EqualTo("set_pos"));
    }
}
