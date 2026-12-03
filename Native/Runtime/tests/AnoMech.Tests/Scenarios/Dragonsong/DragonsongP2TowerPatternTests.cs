using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP2TowerPatternTests
{
    [Test]
    public void GenerationIncludesBothObservedTowerPopulationsAndReproducesSeeds()
    {
        var populations = new HashSet<string>();
        var doubledSets = new HashSet<string>();
        for (var seed = 0; seed < 2048; seed++)
        {
            var state = new DragonsongP2SanctityMeteorsState(new Rng(seed));
            var repeated = new DragonsongP2SanctityMeteorsState(new Rng(seed));
            Assert.That(state.OuterTowers, Is.EqualTo(repeated.OuterTowers));
            Assert.That(state.InnerTowers, Is.EqualTo(repeated.InnerTowers));
            Assert.That(state.Prey, Is.EqualTo(repeated.Prey));
            Assert.That(state.OuterTowers.Count + state.InnerTowers.Count, Is.EqualTo(8));
            Assert.That(state.OuterTowers.Distinct().Count(), Is.EqualTo(state.OuterTowers.Count));
            Assert.That(state.InnerTowers.Distinct().Count(), Is.EqualTo(state.InnerTowers.Count));
            Assert.That(state.OuterTowers.All(b => b % 30 == 0), Is.True);
            Assert.That(state.InnerTowers.All(b => (b - 45) % 90 == 0), Is.True);
            var quadrants = Enumerable.Range(0, 4).Select(q => state.OuterTowers.Count(b =>
                MathF.Abs(MathF.IEEERemainder(b - q * 90, 360)) <= 30)).ToArray();
            Assert.That(quadrants, Is.All.InRange(1, 2));
            Assert.That(quadrants.Count(n => n == 1), Is.EqualTo(state.InnerTowers.Count));
            populations.Add($"{state.OuterTowers.Count}/{state.InnerTowers.Count}");
            doubledSets.Add(string.Concat(Enumerable.Range(0, 4).Where(q => quadrants[q] == 2)));
        }
        Assert.That(populations, Is.EquivalentTo(new[] { "5/3", "6/2" }));
        Assert.That(doubledSets.Count, Is.EqualTo(10));
    }

    private static IEnumerable<TestCaseData> CompleteRuns()
        => Enumerable.Range(0, 32).Select(seed => new TestCaseData(seed));

    [TestCaseSource(nameof(CompleteRuns))]
    public void FullMeteorMechanicClearsWithEightVisibleTowers(int seed)
    {
        var checkedLayout = false;
        var result = ScenarioRun.Execute(typeof(DragonsongP2SanctityMeteorsScenario), 0, seed, new ScenarioRunOptions
        {
            Probe = probe =>
            {
                if (!probe.Crossed(2f)) return;
                var towers = probe.World.Children.OfType<SimEnemy>()
                    .Where(e => e.IsActive && e.Casting.IsCasting && e.Casting.ActionId == ActionId.ConvictionMeteorAoe).ToArray();
                Assert.That(towers, Has.Length.EqualTo(8));
                var outer = towers.Count(e => new Vector2(e.Position.X, e.Position.Z).Length() > 12);
                Assert.That(outer, Is.AnyOf(5, 6));
                checkedLayout = true;
            },
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checkedLayout, Is.True);
    }
}
