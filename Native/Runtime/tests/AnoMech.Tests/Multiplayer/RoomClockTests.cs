using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class RoomClockTests
{
    [Test]
    public void ALongFrameCannotSetTheTransitBaselineForTheRestOfThePull()
    {
        var filter = new MultiplayerManager.RoomPingFilter();
        const double origin = -912345.25;
        for (var i = 0; i < 8; ++i) Assert.That(filter.Correction(origin, 0), Is.Zero);
        Assert.That(filter.Correction(origin - 3.95, 3.95f), Is.Zero);
        for (var i = 1; i <= 12; ++i)
            Assert.That(filter.Correction(origin + i * .25, -i * .25f), Is.Zero);
        Assert.That(filter.Correction(origin, 1.2f), Is.Zero);
        Assert.That(filter.Correction(origin, 1.2f), Is.EqualTo(1.2f));
        filter.Reset();
        Assert.That(filter.Correction(origin + 9, 0), Is.Zero);
        Assert.That(filter.Correction(origin + 9, 0), Is.Zero);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void QueuedTrafficDoesNotShiftTheGuestsClock(bool alreadyAhead, bool download)
    {
        using var scope = new TestClient.RoomScope();
        var link = TestRelay.Perfect with { HostFps = 25, PeerFps = 30, DownloadLatency = .04 };
        var room = new MultiplayerRun(1079, new(PartyRole.CasterDps), [new(PartyRole.MeleeDpsA)], link, link, manualPulls: true);
        var h = room.Host;
        var p = room.Peers.Single();
        var duty = ProjectRoomDuty.All.Single(d => d.Id == (alreadyAhead ? "fru.p3" : "fru.p2"));
        foreach (var c in new[] { h, p })
        {
            c.Fake.BattleCharas.Player.Level = 100;
            c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)35 : (byte)30;
            c.Game.GodMode = true;
        }
        try
        {
            room.Lobby(new(h.Seat), [new(p.Seat)]);
            h.Do(() => h.Multiplayer.SelectRoomScenario(duty.Id));
            room.RunUntil(() => p.Multiplayer.Session.ScenarioIndex == duty.WireId && p.Multiplayer.OwnAiConfirmed, 5, "duty");
            h.Do(() => h.Multiplayer.StartScenario(new(h.Multiplayer.RoomChoice(duty), 0, 0, 1079, null)));
            room.RunUntil(() => h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "opening");
            h.Do(() => Assert.That(h.Multiplayer.BeginCountdown(10), Is.True));
            room.RunUntil(() => p.Game.ActiveScenario != null && h.Game.Events.Elapsed >= 1, 12, "countdown");
            var pull = h.Multiplayer.Session.PullId;
            var fired = 0;
            p.Do(() => p.Game.Events.Add(6, () => ++fired));
            if (alreadyAhead) p.Game.Events.Advance(1.35f);
            var previous = p.Game.Events.Elapsed;
            float maximumLatency = 0, maximumLead = 0, maximumLag = 0, countdownError = 0;
            var observed = 0;
            if (!download) room.Relay.DelayUploads(1, 1.35);
            void Until(float end)
            {
                room.RunUntil(() =>
                {
                    var clock = p.Game.Events.Elapsed;
                    if (clock < previous) Assert.Fail("A running clock moved backwards.");
                    previous = clock;
                    maximumLatency = Math.Max(maximumLatency, p.Multiplayer.GetPeerStatus(p.PeerId)?.LatencyMs ?? 0);
                    maximumLead = Math.Max(maximumLead, clock - h.Game.Events.Elapsed);
                    maximumLag = Math.Max(maximumLag, h.Game.Events.Elapsed - clock);
                    if (!alreadyAhead && h.Game.Events.Elapsed is > 3f and < 9f)
                    {
                        p.Do(() =>
                        {
                            if (p.Multiplayer.PeerCountdownRemaining() is not { } remaining) return;
                            ++observed;
                            countdownError = Math.Max(countdownError, Math.Abs(remaining - (10 - h.Game.Events.Elapsed)));
                        });
                    }
                    return h.Game.Events.Elapsed >= end;
                }, end + 2, "continued encounter clock");
            }
            Until(5.5f);
            if (download)
            {
                for (var i = 1; i <= 16; ++i)
                {
                    room.Relay.DelayDownloads(1, i * .25);
                    Until(5.5f + i);
                }
                Until(27f);
                room.Relay.DelayDownloads(1, 0);
                Until(35f);
                Assert.That(maximumLatency, Is.GreaterThan(3900));
                Assert.That(maximumLag, Is.LessThan(.1f));
            }
            else
            {
                room.Relay.DelayUploads(1, 0);
                Until(18f);
            }
            Assert.That(maximumLatency, Is.GreaterThan(1200), "the real RTT remains visible in room details");
            if (!alreadyAhead)
            {
                Assert.That(observed, Is.GreaterThan(0));
                Assert.That(countdownError, Is.LessThan(.25f));
                Assert.That(maximumLead, Is.LessThan(.3f));
            }
            Assert.That(p.Game.Events.Elapsed - h.Game.Events.Elapsed, Is.InRange(-.05f, .25f));
            Assert.That(fired, Is.EqualTo(1));
            Assert.That(p.Multiplayer.Session.PullId, Is.EqualTo(pull));
            Assert.That(room.Relay.Rejected, Is.Empty);
            h.Do(() => h.Game.Reset());
            room.RunUntil(() => !p.Multiplayer.IsRunning && !h.Multiplayer.IsRunning, 5, "reset");
        }
        finally
        {
            p.Do(p.Multiplayer.LeaveSession);
            h.Do(h.Multiplayer.LeaveSession);
        }
    }
}
