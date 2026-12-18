using System.Numerics;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// First cycle: spots up (the tanks' tower at 8y south), Ice at the exaflares and the towers.
public class DragonsongP7ScenarioTests
{
    [TestCase("ARCANE_CIRCLE", false, true)]
    [TestCase("EMBOLDEN", false, true)]
    [TestCase("BATTLE_VOICE", true, true)]
    [TestCase("CHAIN_STRATAGEM", true, true)]
    [TestCase("MANAFICATION", false, false)]
    public void FinalBuffSelectionKeepsUnmanagedPolicy(string key, bool original, bool managed)
    {
        Assert.That(DragonsongFight.FinalRaidBuff(key, false), Is.EqualTo(original));
        Assert.That(DragonsongFight.FinalRaidBuff(key, true), Is.EqualTo(managed));
    }

    [TestCase(false, true, PartyRole.MainTank)]
    [TestCase(true, false, PartyRole.OffTank)]
    [TestCase(false, false, PartyRole.OffTank)]
    [TestCase(true, true, PartyRole.OffTank)]
    public void FinalTowerSupportFollowsAvailableInvulnerability(bool main, bool off, PartyRole expected) =>
        Assert.That(DragonsongP7Scenario.FinalTowerSupportTarget(main, off), Is.EqualTo(expected));

    private static void Fixed(DragonsongP7StateOverrides o)
    {
        o.FirstUp = true;
        o.FirstIce = [true, true, false];
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Selected90GigaflareReturnsToMeleeWithoutCrossingTheProximityOrInOutBoundary(bool ice)
    {
        // Exercise every triangle orientation and ordering, every seat and the full jitter radius.
        foreach (var flip in new[] { -1f, 1f })
        foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 },
            new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } })
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            Vector3[] triangle = [new(0, 0, 14 * flip), new(12.12f * flip, 0, -7 * flip), new(-12.12f * flip, 0, -7 * flip)];
            var cycle = new DragonsongP7Cycle(0, true, [0, 0, 0], [true, true, ice], order.Select(i => triangle[i]).ToArray(), 5);
            Vector3? previous = null;
            for (var index = 0; index < 3; index++)
            {
                var point = DragonsongP7MoguAi.GigaflareSpot(cycle, index, role, true);
                Assert.That(Vector3.Distance(point, cycle.Gigaflares[index]) - .3f, Is.GreaterThan(10), "Full jitter clears the original fatal proximity.");
                if (index == 0)
                {
                    Assert.That(point, Is.EqualTo(DragonsongP7MoguAi.GigaflareSpot(cycle, index, role, false)), "Opening Flames/Ice position is preserved.");
                    if (ice) Assert.That(point.Length() + .3f, Is.LessThan(8));
                    else Assert.That(point.Length() - .3f, Is.GreaterThan(8));
                }
                else
                {
                    Assert.That(point.Length() + .3f, Is.LessThan(7.5), "Later explosions restore near-boss output.");
                    Assert.That(Vector3.Distance(previous!.Value, point) + .6f, Is.LessThan(3.5f * 8.3f), "Sprint reaches each stop before the next blast.");
                    Assert.That(DragonsongP7MoguAi.GigaflareSpot(cycle, index, role, false).Length(), Is.GreaterThan(10), "Unowned path retains its original radius.");
                }
                previous = point;
            }
        }
    }

    [TestCase(90, 0, 270)]
    [TestCase(180, 135, 90)]
    [TestCase(90, 90, 315)]
    public void Selected90FlamesKeepsTheThreeFieldOpeningsInMelee(int a, int b, int c)
    {
        foreach (var turn in new[] { 0, 180 })
        {
            var cycle = new DragonsongP7Cycle(0, turn == 0, [a + turn, b + turn, c + turn], [false, false, false], [], 5);
            var original = DragonsongP7MoguAi.PlanExaflares(cycle)!;
            var saved = original.ToArray();
            var path = DragonsongP7MoguAi.MeleeExaflares(cycle, original);
            Assert.That(original, Is.EqualTo(saved));
            Assert.That(path.Skip(2), Is.EqualTo(saved.Skip(2)));
            Assert.That(path[0].Length(), Is.GreaterThanOrEqualTo(9.5f));
            for (var k = 0; k < 2; k++)
            {
                Assert.That(path[k].Length() + .2f, Is.LessThan(11f));
                Assert.That(Vector3.Distance(path[k], path[k + 1]), Is.LessThanOrEqualTo(10f));
                foreach (var blast in cycle.Explosions(k))
                    Assert.That(Vector3.Distance(path[k], blast) - .2f, Is.GreaterThan(6.5f));
            }
        }
    }

    [Test]
    public void ExaflareOpeningPreservesIceAndUnreachableRoutes()
    {
        var cycle = new DragonsongP7Cycle(0, true, [90, 0, 270], [true, false, false], [], 5);
        var ice = DragonsongP7MoguAi.PlanExaflares(cycle)!;
        Assert.That(DragonsongP7MoguAi.MeleeExaflares(cycle, ice), Is.SameAs(ice));
        var remote = new Vector3[] { new(-18, 0, 16), new(-18, 0, 16), new(-18, 0, 16) };
        Assert.That(DragonsongP7MoguAi.MeleeExaflares(cycle with { Ice = [false, false, false] }, remote), Is.SameAs(remote));
    }

    [Test]
    public void SecondExaflareHoldsTheStardiverLandingFromTheNativePull()
    {
        var cycle = new DragonsongP7Cycle(78.88f, true, [0f, 0f, 0f], [false, false, false], [], 6);
        var safeStop = new Vector3(-7.1f, 0, -11.2f);
        Assert.That(Vector3.Distance(safeStop, cycle.Spots[0]), Is.GreaterThan(7f));
        Assert.That(DragonsongP7MoguAi.UnsafeExaflareJump(cycle, 86.9f, safeStop, 8.5f), Is.True);
        Assert.That(DragonsongP7MoguAi.UnsafeExaflareJump(cycle, 86.9f, new Vector3(0, 0, -12), 10f), Is.False);
        Assert.That(DragonsongP7MoguAi.UnsafeExaflareJump(cycle, cycle.Step(5) + 1f, safeStop, 8.5f), Is.False);
    }

    // 15y south as Ice of Ascalon goes off: out of its 8y.
    [Test]
    public void OutsideForIceDies()
        => Negative<DragonsongP7Scenario>(PartyRole.MainTank)
            .Overrides<DragonsongP7StateOverrides>(Fixed)
            .TeleportAt(10.5f, to: new Vector2(0, 15))
            .ShouldKill(ActionId.IceOfAscalon, PartyRole.MainTank);

    // D1 catches the first Trinity and stays put: the second finds it again.
    [Test]
    public void CatchingTrinityTwiceDies()
        => Negative<DragonsongP7Scenario>(PartyRole.MeleeDpsA)
            .Overrides<DragonsongP7StateOverrides>(Fixed)
            .FreezeAt(19.2f)
            .ShouldKill(ActionId.TrinityBoth, PartyRole.MeleeDpsA);

    [Test]
    public void NonTankInTheTanksTowerDies()
        => Negative<DragonsongP7Scenario>(PartyRole.CasterDps)
            .Overrides<DragonsongP7StateOverrides>(Fixed)
            .TeleportAt(30.5f, to: new Vector2(0, 7.5f))
            .ShouldKill(ActionId.AkhMornsEdgeTankTowerRest, PartyRole.CasterDps);
}
