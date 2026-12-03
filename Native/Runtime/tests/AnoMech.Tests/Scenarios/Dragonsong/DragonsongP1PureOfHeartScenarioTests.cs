using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// The Mogu order baits healers first: H1 and H2 take wave 1 (19.5s) beside Ser Charibert and carry
// Skyblind west of the group, where the puddles go off at 27.4s.
public class DragonsongP1PureOfHeartScenarioTests
{
    // 1y due east of Ser Charibert: nearer than either ranged bait (2y at 68° and 112°), whose cones miss it.
    private static readonly Vector2 BesideCharibert = new(-10f, 5f);

    [Test]
    public void BaitingTwiceDiesToBrightwing()
        => Negative<DragonsongP1PureOfHeartScenario>(PartyRole.RegenHealer)
            .TeleportAt(24f, to: BesideCharibert)
            .ShouldKill(ActionId.Brightwing, PartyRole.RegenHealer);

    [Test]
    public void StayingOnTheDroppedPuddleDiesToSkyblind()
        => Negative<DragonsongP1PureOfHeartScenario>(PartyRole.RegenHealer)
            .FreezeAt(25f)
            .ShouldKill(ActionId.Skyblind, PartyRole.RegenHealer);

    [Test]
    public void LeavingThePrisonDiesToTheWall()
        => Negative<DragonsongP1PureOfHeartScenario>(PartyRole.CasterDps)
            .TeleportAt(12f, to: new Vector2(5, 0))
            .ShouldKill(ActionId.PlanarPrisonWall, PartyRole.CasterDps);
}
