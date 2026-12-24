using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Top;

namespace AnoMech.Tests;

public sealed class LocalVictoryReturnTests
{
    [Test]
    public void EdenReturnsAfterEightIdleSecondsFromDutyCompletion()
    {
        var policy = new LocalVictoryReturn();
        var run = new object();
        policy.Start(run, SessionMode.Local, "start", "fru", "FruEncounterScenario");
        bool Due(long now, bool complete) => policy.Due(run, SessionMode.Local, complete, false, false, now);
        Assert.That(Due(0, false), Is.False);
        Assert.That(Due(10000, true), Is.False);
        Assert.That(Due(17999, true), Is.False);
        Assert.That(Due(18000, true), Is.True);
        Assert.That(Due(26000, true), Is.False);
    }

    [TestCase("fru", "FruEncounterScenario")]
    [TestCase("dragonsong", "DragonsongP1KnightsScenario")]
    [TestCase("top", TopControlDuty.StackChasesFire)]
    [TestCase("top", TopControlDuty.FireChasesStack)]
    public void ActivePresentationOrPendingCommandRestartsTheIdleWindow(string duty, string phase)
    {
        var policy = new LocalVictoryReturn();
        var run = new object();
        policy.Start(run, SessionMode.Local, "start", duty, phase);
        bool Due(long now, bool clear = true, bool playing = false, bool busy = false) =>
            policy.Due(run, SessionMode.Local, clear, playing, busy, now);
        Assert.That(Due(0, clear: false), Is.False);
        Assert.That(Due(9000, clear: false), Is.False);
        Assert.That(Due(10000), Is.False);
        Assert.That(Due(12000, playing: true), Is.False);
        Assert.That(Due(80000, playing: true), Is.False);
        Assert.That(Due(81000), Is.False);
        Assert.That(Due(89000, busy: true), Is.False);
        Assert.That(Due(90000), Is.False);
        Assert.That(Due(97999), Is.False);
        Assert.That(Due(98000), Is.True);
        Assert.That(Due(108000), Is.False);
    }

    [TestCase("jump", "fru", "FruEncounterScenario", SessionMode.Local)]
    [TestCase("restart", "dragonsong", "DragonsongP1KnightsScenario", SessionMode.Local)]
    [TestCase("start", "fru", "FruEncounterScenario.P5", SessionMode.Local)]
    [TestCase("start", "dragonsong", "DragonsongP7Scenario", SessionMode.Local)]
    [TestCase("start", "fru", "FruEncounterScenario", SessionMode.Host)]
    [TestCase("start", "dragonsong", "DragonsongP1KnightsScenario", SessionMode.Peer)]
    [TestCase("start", "top", TopControlDuty.StackChasesFire, SessionMode.Host)]
    [TestCase("start", "top", TopControlDuty.FireChasesStack, SessionMode.Peer)]
    [TestCase("restart", "top", TopControlDuty.StackChasesFire, SessionMode.Local)]
    [TestCase("jump", "top", TopControlDuty.FireChasesStack, SessionMode.Local)]
    [TestCase("start", "top", TopControlDuty.Opening, SessionMode.Local)]
    [TestCase("start", "top", TopControlDuty.PantokratorStack, SessionMode.Local)]
    [TestCase("start", "top", TopControlDuty.PantokratorFire, SessionMode.Local)]
    [TestCase("start", "top", TopControlDuty.P6, SessionMode.Local)]
    public void OnlyFullSoloStartsOwnTheExit(string action, string duty, string phase, SessionMode mode)
    {
        var policy = new LocalVictoryReturn();
        var run = new object();
        policy.Start(run, mode, action, duty, phase);
        Assert.That(policy.Due(run, SessionMode.Local, true, false, false, 0), Is.False);
        Assert.That(policy.Due(run, SessionMode.Local, true, false, false, 12000), Is.False);
    }

    [Test]
    public void ReplacementRunCancelsPendingExit()
    {
        var policy = new LocalVictoryReturn();
        var run = new object();
        policy.Start(run, SessionMode.Local, "start", "fru", "FruEncounterScenario");
        Assert.That(policy.Due(run, SessionMode.Local, true, false, false, 0), Is.False);
        Assert.That(policy.Due(new object(), SessionMode.Local, true, false, false, 9000), Is.False);
        Assert.That(policy.Due(run, SessionMode.Local, true, false, false, 18000), Is.False);
    }
}
