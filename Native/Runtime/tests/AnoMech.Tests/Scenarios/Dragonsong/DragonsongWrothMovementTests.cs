using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Tests;

public sealed class DragonsongWrothMovementTests
{
    [TestCase(1266887202)]
    [TestCase(1650228614)]
    [TestCase(1847523517)]
    [TestCase(712154203)]
    [TestCase(521453902)]
    public void PlannedRouteClearsOriginalCrossSnapshotsWithTheNativePlayerSeat(int seed)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, seed,
            new ScenarioRunOptions { AlwaysWriteArtifacts = true });
        Assert.That(run.Passed, Is.True, run.ToString());
    }
}
