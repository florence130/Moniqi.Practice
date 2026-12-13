using System.Linq;
using AnoMech.Core.Game;

namespace AnoMech.Tests;

public sealed class LastRunLogTests
{
    [Test]
    public void BurstKeepsAllSeatsAndCriticalEventsWithoutChangingTotals()
    {
        var pull = new PullStatistics("burst", "duty", "P1");
        var meter = new PracticeDamageMeter { Pull = pull };
        for (var i = 0; i < 8; ++i) meter.Add(i, 25, i == 0, false, 10, 10, 7, 0x40000001);
        pull.Death(3, "致死技能", 11, false);
        pull.Failed("演练失败", true, 12);
        pull.Resume();
        meter.BeginPhase("P2");
        for (var i = 0; i < 100; ++i) meter.Add(0, 25, true, false, 2, 13 + i, 8, 0x40000002);
        var result = pull.Finish(false, false, false, true, true, 115)!;
        Assert.That(result.logs, Has.Length.EqualTo(64));
        Assert.That(result.logsTruncated, Is.True);
        Assert.That(result.logs.Select(e => e.time), Is.Ordered);
        Assert.That(result.logs.Where(e => e.kind == "hit").Select(e => e.role).Distinct(), Is.EquivalentTo(Enumerable.Range(0, 8)));
        Assert.That(result.logs.Single(e => e.kind == "death").target, Is.EqualTo("H2"));
        Assert.That(result.logs.Single(e => e.kind == "failure").role, Is.EqualTo(-1));
        Assert.That(result.logs.Last().time, Is.EqualTo(102));
        Assert.That(result.logs.Last().actionId, Is.EqualTo(8u));
        Assert.That(result.logs.Last().target, Is.EqualTo("#40000002"));
        Assert.That(result.rows.Sum(r => r.damage), Is.EqualTo(280));
    }

    [Test]
    public void TerminalFilterAndLimitBreakMatchSeatStatistics()
    {
        var pull = new PullStatistics("terminal", "duty", "P1");
        var meter = new PracticeDamageMeter { Pull = pull };
        meter.Add(1, 21, false, true, 500, 5);
        meter.Add(1, 21, false, false, 20, 6);
        pull.Failed("停止", true, 7);
        pull.Death(1, "同刻", 7, false);
        meter.Add(1, 21, false, false, 900, 8);
        var result = pull.Finish(false, true, false, false, false, 9)!;
        Assert.That(result.logs.Select(e => e.kind), Is.EqualTo(new[] { "hit", "failure", "death" }));
        Assert.That(result.logs.Select(e => e.time), Is.EqualTo(new[] { 1f, 2f, 2f }));
        Assert.That(result.logs.Sum(e => e.damage), Is.EqualTo(result.rows[1].damage));
        Assert.That(result.rows[1].damage, Is.EqualTo(20));
        Assert.That(result.logsTruncated, Is.False);
        Assert.That(pull.Finish(false, false, false, false, false, 10), Is.Null);
    }

    [Test]
    public void NoHitPreservesPreventionAndBoundedTextWithoutSplittingSurrogates()
    {
        var pull = new PullStatistics("empty", "duty", "P1");
        pull.Death(0, new string('a', 47) + "😀extra", 1, true);
        pull.Failed("one\r\ntwo", false, 2);
        var result = pull.Finish(false, false, false, true, true, 3)!;
        Assert.That(result.logs.Select(e => e.kind), Is.EqualTo(new[] { "prevented", "issue" }));
        Assert.That(result.logs[0].action, Is.EqualTo(new string('a', 47)));
        Assert.That(result.logs[1].action, Is.EqualTo("one  two"));
        Assert.That(result.logs.All(e => e.time == 0), Is.True);
        var history = new LastRunHistory();
        history.Store(result);
        result.logs[0].action = "changed";
        Assert.That(history.Capture()!.logs[0].action, Is.EqualTo(new string('a', 47)));
    }
}
