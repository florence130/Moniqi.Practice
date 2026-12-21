using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// P4.5 keeps P1.5's clock and bait order (see DragonsongP1PureOfHeartScenarioTests).
public class DragonsongP45RescueScenarioTests
{
    [TestCase(PartyRole.PhysRangedDps)]
    [TestCase(PartyRole.CasterDps)]
    public void RangedPairLeavesTheBrightwingBaitBeforeThePreviousPoolDetonates(PartyRole local)
    {
        var staged = false;
        var previousDrop = Vector3.Zero;
        var run = ScenarioRun.Execute(typeof(DragonsongP45RescueScenario), 0, 2026, new()
        {
            PlayerRole = local,
            BeforeScenario = world => world.Numbers = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P4.5", [], [])
                { SourceOwnsActions = true, SourceOwnsP1Support = true },
            StopAt = 30.5f,
            Probe = probe =>
            {
                if (probe.Crossed(24.8f)) previousDrop = probe.Member(PartyRole.RegenHealer)!.Position;
                if (!probe.Crossed(26.6f)) return;
                Assert.That(previousDrop.X, Is.LessThan(-15f));
                foreach (var seat in new[] { PartyRole.PhysRangedDps, PartyRole.CasterDps })
                {
                    var position = probe.Member(seat)!.Position;
                    Assert.That(position.X, Is.GreaterThan(-10f));
                    Assert.That(Vector3.Distance(previousDrop, position), Is.GreaterThan(4.1f));
                }
                staged = true;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(staged, Is.True);
    }

    [Test]
    public void BaitingTwiceDiesToBrightwing()
        => Negative<DragonsongP45RescueScenario>(PartyRole.RegenHealer)
            .TeleportAt(24f, to: new Vector2(-10f, 5f))
            .ShouldKill(ActionId.Brightwing, PartyRole.RegenHealer);

    // Out of the prison toward Haurchefant: the wall, before the spear lands.
    [Test]
    public void LeavingThePrisonTowardTheSpearDiesToTheWall()
        => Negative<DragonsongP45RescueScenario>(PartyRole.CasterDps)
            .TeleportAt(12f, to: new Vector2(8, 0))
            .ShouldKill(ActionId.PlanarPrisonWall, PartyRole.CasterDps);
}
