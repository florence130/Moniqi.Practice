using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Ucob.P5Exaflares;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class LastRunTests
{
    private const string EmptyTower = "Morn Afah's Edge: an execution tower was empty.";

    [Test]
    public void WholePullSurvivesPhaseChangesAndExcludesLimitBreak()
    {
        var pull = new PullStatistics("one", "duty", "P1");
        var meter = new PracticeDamageMeter { Pull = pull };
        pull.Seat(7, 25, true);
        meter.BeginPhase("P1");
        meter.Add(4, 22, false, false, 200, 10);
        meter.BeginPhase("P2");
        meter.Add(4, 22, false, false, 100, 20);
        meter.Add(7, 25, true, true, 700, 24);
        meter.BeginPhase("Wipe");
        pull.Failed("首领狂暴（40328）。", true, 25);
        meter.Add(4, 22, false, false, 50, 26);
        var result = pull.Finish(false, true, true, false, true, 30)!;
        Assert.That(result.rows.Select(r => r.role), Is.EqualTo(Enumerable.Range(0, 8)));
        Assert.That(result.rows.Single(r => r.player).role, Is.EqualTo(7));
        Assert.That(result.rows[7].job, Is.EqualTo(25));
        Assert.That(result.rows[4].damage, Is.EqualTo(300));
        Assert.That(result.rows.Sum(r => r.damage), Is.EqualTo(300));
        Assert.That(result.seconds, Is.EqualTo(15));
        Assert.That(result.phase, Is.EqualTo("P2"));
        Assert.That(result.outcome, Is.EqualTo("enrage"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EarlierIssueAndFirstVictimDoNotAssignBlame(bool common)
    {
        var pull = new PullStatistics("one", "duty", "P1");
        pull.Failed("earlier enrage", false, 1);
        pull.Death(0, "火焰", common ? 4 : 2, false);
        pull.Death(6, common ? "火焰" : "跌落场外", 4, false);
        var report = pull.Finish(false, true, true, false, true, 4)!;
        Assert.That(report.outcome, Is.EqualTo("wipe"));
        Assert.That(report.summary, Does.Contain("责任未明").And.Not.Contain("MT"));
        if (common) Assert.That(report.summary, Does.Contain("火焰"));
        else Assert.That(report.rows[6].advice, Is.EqualTo("远离场边"));
    }

    [TestCase(10, false, true)]
    [TestCase(9, false, false)]
    [TestCase(10, true, false)]
    public void TowerRequiresUniqueContemporaneousEvidence(int time, bool conflict, bool assigned)
    {
        var pull = new PullStatistics("one", "duty", "P7");
        pull.Death(1, "其他技能", 3, false);
        pull.ReportMissedTower(6, time);
        if (conflict) pull.ReportMissedTower(4, time);
        pull.Failed(EmptyTower, true, 10);
        var report = pull.Finish(false, true, true, false, true, 15)!;
        Assert.That(report.summary, Does.Contain("剑塔").And.Not.Contain("ST"));
        Assert.That(report.summary.Contains("D3"), Is.EqualTo(assigned));
        Assert.That(report.summary.Contains("责任未明"), Is.EqualTo(!assigned));
        if (assigned) Assert.That(report.rows[6].advice, Is.EqualTo("按顺序进塔"));
    }

    [TestCase("Meteor Impact: a Holy Meteor survived its detonation.", "圣陨石")]
    [TestCase("Haurchefant was defeated before the spear was destroyed.", "奥尔什方")]
    [TestCase("首领狂暴（40263）。", "保护目标")]
    public void DifferentTerminalReasonDiscardsTowerEvidence(string reason, string translated)
    {
        var pull = new PullStatistics("one", "duty", "phase");
        pull.ReportMissedTower(4, 10);
        pull.Failed(reason, true, 10);
        var report = pull.Finish(false, true, false, false, true, 15)!;
        Assert.That(report.outcome, Is.EqualTo("failed"));
        Assert.That(report.summary, Does.Contain(translated).And.Contain("责任未明").And.Not.Contain("D1"));
    }

    [Test]
    public void CorroboratedTankRuleProvidesAdvice()
    {
        const string reason = "龙息：坦克未处于本侧最前方";
        var pull = new PullStatistics("one", "duty", "phase");
        pull.Death(1, reason, 10, false);
        pull.Failed(reason, true, 10);
        var report = pull.Finish(false, true, false, false, true, 15)!;
        Assert.That(report.summary, Does.Contain("ST"));
        Assert.That(report.rows[1].advice, Is.EqualTo("站本侧最前"));
    }

    [Test]
    public void CancelledFreezeAndSameFrameStopDoNotManufactureDpsOrBlame()
    {
        var pull = new PullStatistics("one", "duty", "phase");
        pull.Failed(EmptyTower, true, 1);
        pull.Resume();
        pull.Hit(4, 22, false, 100, 2);
        var result = pull.Finish(false, false, false, false, true, 2)!;
        Assert.That(result.seconds, Is.Zero);
        Assert.That(result.outcome, Is.EqualTo("stopped"));
        pull.Resume();
        Assert.That(pull.Finish(true, false, false, false, false, 9), Is.Null);
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void ExplicitVictoryAfterMistakeRespectsPublishedDeathFreeze(bool death, bool waitForFreeze)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = game.Catalog.Scenarios.Single(s => s is UcobP5ExaflaresScenario);
        void Frame() => fake.Frame(1f / 60, game.Tick);
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        Frame();
        game.StartScenario(new RunScenarioParams(scenario, new LocalPartyProvider(), 0, 0, 1));
        Frame();
        var published = 0;
        game.LastRunReady += _ => published++;
        if (death) game.Kill(game.World.Party.Player!, "跌落场外");
        else game.World.Fail("分散重叠", freeze: false);
        if (waitForFreeze)
        {
            for (var i = 0; i < 330; i++) Frame();
            Assert.That(game.Paused, Is.True);
            Assert.That(published, Is.EqualTo(1));
            game.GodMode = true;
            Frame();
            Assert.That(game.Paused, Is.False);
        }
        var frozen = game.CaptureLastRun();
        game.World.SimEvents.Meter.Finish();
        Frame();
        var report = game.CaptureLastRun()!;
        Assert.That(published, Is.EqualTo(1));
        if (waitForFreeze)
        {
            Assert.That(report.outcome, Is.EqualTo(frozen!.outcome).And.Not.EqualTo("clear"));
            Assert.That(report.seconds, Is.EqualTo(frozen.seconds));
            Assert.That(report.summary, Is.EqualTo(frozen.summary));
        }
        else
        {
            Assert.That(report.outcome, Is.EqualTo("clear"));
            Assert.That(report.summary, Does.Contain("失误"));
        }
    }

    private sealed class RoomRoster : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = new LocalPartyProvider { RoleOverride = PartyRole.CasterDps }.Roster(playerJob).ToArray();
            slots[4] = new PuppetSlot(PartyPresets.Standard[4] with { ClassJob = 34 });
            return slots;
        }
    }

    [TestCase(SessionMode.Local)]
    [TestCase(SessionMode.Host)]
    [TestCase(SessionMode.Peer)]
    public void RestartAndExitPreserveDetachedHistory(SessionMode mode)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = game.Catalog.Scenarios.Single(s => s is UcobP5ExaflaresScenario);
        IPartyProvider provider = mode == SessionMode.Host ? new RoomRoster() : new LocalPartyProvider { RoleOverride = PartyRole.CasterDps };
        var run = new RunScenarioParams(scenario, provider, 0, 0, 1);
        void Frame() => fake.Frame(1f / 60, game.Tick);
        game.ZoneIn(scenario.Phase.Zone, mode);
        Frame();
        game.StartScenario(run);
        Frame();
        var id = game.World.Teaching.RunId;
        var count = 0;
        game.LastRunReady += result => { count++; result.rows[7].damage = 900; };
        game.World.SimEvents.Meter.Add(7, 25, true, false, 300, 0);
        if (mode == SessionMode.Peer)
        {
            var incoming = new LastRunSnapshot { runId = "host", rows = [new LastRunRow { role = 7, damage = 300 }] };
            game.AcceptLastRun(incoming);
            incoming.rows[0].damage = 0;
        }
        game.StartScenario(run);
        Frame();
        var saved = game.CaptureLastRun()!;
        Assert.That(saved.runId, Is.EqualTo(mode == SessionMode.Peer ? "host" : id));
        Assert.That(saved.rows.Single(r => r.role == 7).damage, Is.EqualTo(300));
        if (mode != SessionMode.Peer) Assert.That(saved.rows.Single(r => r.player).role, Is.EqualTo(7));
        if (mode == SessionMode.Host) Assert.That(saved.rows[4].job, Is.EqualTo(34));
        saved.rows.Single(r => r.role == 7).damage = 0;
        Assert.That(game.CaptureLastRun()!.rows.Single(r => r.role == 7).damage, Is.EqualTo(300));
        if (mode == SessionMode.Local)
        {
            game.World.Fail(EmptyTower, freeze: true);
            for (var i = 0; i < 330; i++) Frame();
            Assert.That(game.Paused, Is.True);
            Assert.That(game.CaptureLastRun()!.outcome, Is.EqualTo("failed"));
            game.GodMode = true;
            Frame();
            Assert.That(game.Paused, Is.False);
        }
        game.Leave();
        Frame();
        Assert.That(count, Is.EqualTo(mode == SessionMode.Peer ? 0 : 2));
        if (mode == SessionMode.Peer) Assert.That(game.CaptureLastRun()!.runId, Is.EqualTo("host"));
        else Assert.That(game.CaptureLastRun()!.outcome, Is.EqualTo(mode == SessionMode.Local ? "failed" : "exited"));
    }
}
