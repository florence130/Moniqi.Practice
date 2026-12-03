using AnoMech.Control;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class PracticeJobPreparationCommandTests
{
    [Test]
    public void PendingFramesDoNotCommitAndOneReadyResultCannotReplay()
    {
        var polls = 0; var commits = 0; var cancels = 0;
        var command = new PracticeJobPreparationCommand(() => true,
            () => new(++polls < 3 ? "pending" : "ready", "row readiness", 38, polls < 3 ? 0 : 1, 1),
            () => commits++, () => cancels++, () => "confirmed snapshot");
        Assert.That(command.Tick(), Is.Null); Assert.That(command.Tick(), Is.Null);
        Assert.That(commits, Is.Zero);
        var done = command.Tick();
        Assert.That(done!.Succeeded, Is.True); Assert.That(done.Message, Is.EqualTo("confirmed snapshot"));
        Assert.That(command.Tick(), Is.SameAs(done)); command.Cancel();
        Assert.That(commits, Is.EqualTo(1)); Assert.That(polls, Is.EqualTo(3)); Assert.That(cancels, Is.Zero);
    }

    [TestCase("failed")]
    [TestCase("cancelled")]
    public void TerminalNativePreparationNeverCommits(string state)
    {
        var commits = 0; var cancels = 0;
        var command = new PracticeJobPreparationCommand(() => true,
            () => new(state, "original data remains unchanged", 38, 0, 1),
            () => commits++, () => cancels++, () => throw new Exception("No snapshot before commit"));
        var done = command.Tick();
        Assert.That(done!.Succeeded, Is.False); Assert.That(done.Message, Does.Contain("unchanged"));
        command.Tick(); command.Cancel();
        Assert.That(commits, Is.Zero); Assert.That(cancels, Is.EqualTo(1));
    }

    [Test]
    public void ChangedReadyWorldCancelsBeforePollingOrCommit()
    {
        var command = new PracticeJobPreparationCommand(() => false,
            () => throw new Exception("Must not poll another world"),
            () => Assert.Fail("Must not commit another world"), () => { }, () => "");
        Assert.That(command.Tick()!.Succeeded, Is.False);
        Assert.That(command.Tick()!.Message, Does.Contain("world"));
    }

    [Test]
    public void CommitFailureRetainsTerminalFailureWithoutReplay()
    {
        var commits = 0; var cancels = 0;
        var command = new PracticeJobPreparationCommand(() => true, () => new("ready", "", 38, 1, 1),
            () => { commits++; throw new InvalidOperationException("Partial commit restored by native owner"); },
            () => cancels++, () => "");
        Assert.That(command.Tick()!.Message, Does.Contain("Partial commit"));
        Assert.That(command.Tick()!.Succeeded, Is.False);
        Assert.That(commits, Is.EqualTo(1)); Assert.That(cancels, Is.EqualTo(1));
    }

    [Test]
    public void CancellationBeforeTickPreventsAllSubsequentWork()
    {
        var cancels = 0;
        var command = new PracticeJobPreparationCommand(() => throw new Exception("No further work"),
            () => throw new Exception("No poll"), () => Assert.Fail("No commit"), () => cancels++, () => "");
        command.Cancel(); command.Cancel();
        Assert.That(command.Tick()!.Succeeded, Is.False); Assert.That(cancels, Is.EqualTo(1));
    }
}
