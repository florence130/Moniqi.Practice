using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Umad.P3BlackHole;
using AnoMech.Scenarios.Umad.P3Full;

namespace AnoMech.Tests;

public sealed class BlackHoleMovementTests
{
    [TestCase(UmadP3BlackHoleAi.TetherOrder.DpsSupportAccretion)]
    [TestCase(UmadP3BlackHoleAi.TetherOrder.SupportDpsAccretion)]
    public void PracticeStrategyCanScheduleTwoWorldsBeforeEitherWaveStarts(UmadP3BlackHoleAi.TetherOrder order)
    {
        FakeGame.Install();
        using var first = CreateWorld(106);
        using var second = CreateWorld(1409);
        var strategy = new UmadP3BlackHoleAi(order);
        var options = new UmadP3BlackHoleStateOverrides();
        options.KefkaPositions[0] = Direction.E;
        var left = new UmadP3BlackHoleState(first, options);
        options.KefkaPositions[0] = Direction.W;
        var right = new UmadP3BlackHoleState(second, options);
        strategy.Run(left, first);
        strategy.Run(right, second);
        AssertSeparateWaves(first, left, second, right, 0);
    }

    [Test]
    public void FullStrategyBindsEachDelayedBlackHoleWaveToItsOwnWorld()
    {
        FakeGame.Install();
        using var first = CreateWorld(106);
        using var second = CreateWorld(1409);
        var strategy = new UmadP3FullAi();
        var left = new UmadP3FullState(first, new());
        var right = new UmadP3FullState(second, new());
        strategy.Run(left, first);
        strategy.Run(right, second);
        AssertSeparateWaves(first, left.BlackHole, second, right.BlackHole,
            UmadP3FullScenario.PreTargetableDurationSec + UmadP3FullScenario.BlackHoleBaseSec);
    }

    private static SimWorld CreateWorld(int seed)
    {
        var world = new SimWorld(new EventScheduler());
        world.Reseed(seed);
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        return world;
    }

    private static void AssertSeparateWaves(SimWorld first, UmadP3BlackHoleState left,
        SimWorld second, UmadP3BlackHoleState right, float offset)
    {
        var sentinel = left.KefkaPosition[0].Rotate(1);
        left.ScenarioObjects.TetherSortFrom = sentinel;
        right.ScenarioObjects.TetherSortFrom = sentinel;
        first.Events.Tick(offset + 25.18f);
        Assert.That(left.ScenarioObjects.TetherSortFrom, Is.EqualTo(left.KefkaPosition[0]));
        Assert.That(right.ScenarioObjects.TetherSortFrom, Is.EqualTo(sentinel));
        second.Events.Tick(offset + 25.18f);
        Assert.That(right.ScenarioObjects.TetherSortFrom, Is.EqualTo(right.KefkaPosition[0]));
        Assert.That(left.ScenarioObjects.TetherSortFrom, Is.EqualTo(left.KefkaPosition[0]));
    }
}
