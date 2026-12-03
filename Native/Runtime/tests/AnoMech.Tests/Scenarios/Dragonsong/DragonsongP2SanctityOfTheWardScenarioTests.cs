using System.Globalization;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP2SanctityOfTheWardScenarioTests
{
    // Each knight leaves its first sphere where it started, 5y east or west of the middle; it goes off
    // 2.35s after the charge leaves.
    [Test]
    public void StandingOnAKnightsStartDiesToItsSphere()
        => Negative<DragonsongP2SanctityOfTheWardScenario>(PartyRole.CasterDps)
            .TeleportAt(19.4f, to: new Vector2(5, 0))
            .ShouldKill(ActionId.BrightFlare, PartyRole.CasterDps);

    // The second summon against video 2: eight knights on the ring, "我乃人中之神！", then only this
    // half's three back on their spots.
    [Test]
    public void TheSecondSummonRingsEightKnightsAndLandsThisHalfsThree()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityOfTheWardScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var knights = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.BNpcBaseId != BNpcBaseId.KingThordan
                    && e.SpawnConfig.Visibility == SpawnVisibility.HiddenUntilShown).ToList();
                if (p.Crossed(2f))
                {
                    Assert.That(knights, Has.Count.EqualTo(8));
                    Assert.That(knights.Select(e => new Vector2(e.Position.X, e.Position.Z).Length()), Has.All.EqualTo(9f).Within(0.01f));
                    checks++;
                }
                if (p.Crossed(DragonsongP2SanctityOfTheWardScenario.KnightsLandAt + 0.5f))
                {
                    var adelphel = knights.Single(e => e.BNpcBaseId == BNpcBaseId.SerAdelphel);
                    Assert.That(adelphel.Position.X, Is.EqualTo(5f).Within(0.01f));
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
        var glory = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["kind"] == "yell" && r["id"] == NpcYellId.GodAmongMenP2.ToString()).ToList();
        Assert.That(glory, Has.Count.EqualTo(1));
        Assert.That(float.Parse(glory[0]["t"], CultureInfo.InvariantCulture), Is.EqualTo(DragonsongP2SanctityOfTheWardScenario.GodAmongMenAt).Within(0.05f));
    }
}
