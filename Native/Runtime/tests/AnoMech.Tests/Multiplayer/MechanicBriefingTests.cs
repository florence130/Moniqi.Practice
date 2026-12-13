using System;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class MechanicBriefingTests
{
    [Test]
    public void DisabledHostStillProducesSeatInstructionsOnceAcrossPhaseChanges()
    {
        FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var teaching = game.World.Teaching;
        teaching.BeginRun();
        var count = 0;
        var previous = 0;
        void Capture(int id, float until, string title, Func<PartyRole, string> instruction)
        {
            Assert.That(id, Is.GreaterThan(previous));
            previous = id;
            Assert.That(instruction(PartyRole.MainTank), Is.EqualTo("接线"));
            Assert.That(instruction(PartyRole.CasterDps), Is.EqualTo("分摊"));
            count++;
        }
        Assert.That(teaching.BriefEnabled, Is.False);
        for (var phase = 0; phase < 2; ++phase)
        {
            teaching.Clear();
            teaching.Explain(0, 4, "点名", "", role => role.IsTank() ? "接线" : "分摊");
            teaching.DrainBriefings(Capture);
            teaching.BriefEnabled = !teaching.BriefEnabled;
            teaching.DrainBriefings(Capture);
        }
        using (var scope = game.Events.CreateScope())
            scope.Run(() => teaching.Explain(0, 5, "废弃", "", _ => throw new InvalidOperationException()));
        teaching.Explain(4, 5, "未来", "", _ => throw new InvalidOperationException());
        teaching.DrainBriefings(Capture);
        Assert.That(count, Is.EqualTo(2));
        Assert.That(teaching.Enabled, Is.False);
    }

    [Test]
    public void PeerChecksIdentitySeatExpiryReplayAndRestart([Values] PartyRole role)
    {
        var peer = Guid.NewGuid();
        var other = (PartyRole)(((int)role + 1) % 8);
        var inbox = new PeerBriefings();
        inbox.Begin("one", role);
        var brief = RoundTrip(new BriefingMessage("one", 7, 3, "机制",
            [new(Guid.NewGuid(), role, "其他玩家"), new(peer, other, "旧席位"), new(peer, role, "踩塔")]));
        Assert.That(inbox.Take(brief, peer, other, 1), Is.Null);
        Assert.That(inbox.Take(brief with { Lesson = 8 }, peer, role, 3), Is.Null);
        Assert.That(inbox.Take(brief, peer, role, 1), Is.EqualTo("踩塔"));
        inbox.Begin("one", role);
        Assert.That(inbox.Take(brief, peer, role, 1), Is.Null);
        inbox.Begin("two", role);
        Assert.That(inbox.Take(brief, peer, role, 1), Is.Null);
        Assert.That(inbox.Take(brief with { RunId = "two" }, peer, role, 1), Is.EqualTo("踩塔"));
        inbox.Clear();
        Assert.That(inbox.Take(brief, peer, role, 1), Is.Null);
    }

    [Test]
    public void SettlementRoundTripsAndMarksOnlyTheReceivingSeat()
    {
        var inbox = new PeerBriefings();
        inbox.Begin("one", PartyRole.CasterDps);
        var original = new LastRunSnapshot { runId = "one", duty = "龙诗", phase = "P1", seconds = 42,
            outcome = "团灭", summary = "踩塔", rows = [new() { role = 0, player = true },
                new() { role = 7, job = 25, damage = 5000000000L, advice = "进塔" }] };
        var message = RoundTrip(RunReportMessage.From(original));
        Assert.That(inbox.TakeReport(message with { RunId = "old" }, PartyRole.CasterDps), Is.Null);
        Assert.That(inbox.TakeReport(message, PartyRole.MainTank), Is.Null);
        var received = inbox.TakeReport(message, PartyRole.CasterDps)!;
        Assert.That(received.rows[0].player, Is.False);
        Assert.That(received.rows[1].player, Is.True);
        Assert.That(received.rows[1].damage, Is.EqualTo(5000000000L));
        Assert.That(received.rows[1].advice, Is.EqualTo("进塔"));
        Assert.That(original.rows[0].player, Is.True);
        Assert.That(inbox.TakeReport(message, PartyRole.CasterDps), Is.Null);
    }

    private static T RoundTrip<T>(T message) where T : MpMessage =>
        (T)JsonSerializer.Deserialize<MpMessage>(JsonSerializer.SerializeToUtf8Bytes<MpMessage>(message))!;
}
