using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.P4PerfectAlexander;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Tests;

public sealed partial class TeaMechanicWindowTests
{
    private static ScenarioRun Follow(Fragment fragment, int seed, float stop, Action<ScenarioProbe>? probe = null,
        float frame = .05f)
    {
        var run = ScenarioRun.Execute(typeof(Fragment), 0, seed, new()
        {
            CreateScenario = () => fragment, FrameSeconds = frame, WriteArtifactsOnFailure = false,
            StopAt = stop, Probe = probe, PlayerRole = PartyRole.MainTank
        });
        Assert.That(run.Failure, Is.Null, run.ToString());
        return run;
    }

    private static void Successful(ScenarioRun run) =>
        Assert.That(run.Passed, Is.True, $"{run.Seed} @ {run.Elapsed:F2} " +
            string.Join(", ", run.Deaths.Select(d => $"{d.Time:F2} {d.Role}: {d.Cause} ({d.ActionId})")) +
            string.Join(", ", run.MechanicFailures));

    private static SimCharacter AtSeat(ScenarioProbe probe, int seat) => probe.World.Party.Get(seat)!;
    private static void Place(SimCharacter actor, Vector2 point)
    {
        actor.StopMoving();
        actor.SetPosition(Xz(point));
    }

    private static void AtPoint(SimCharacter actor, Vector2 expected, float tolerance = .55f) =>
        Assert.That(Vector2.Distance(Flat(actor), expected), Is.LessThan(tolerance),
            $"{((ISimPartyMember)actor).Role} at {Flat(actor)} expected {expected}");

    [Test]
    public void RoomKnowsEveryTeaStageActionAndProjectionLink()
    {
        foreach (var action in Enum.GetValues<TeaSkill>())
            Assert.That(SimAssets.IsKnown(SimAssetKind.Action, (uint)action), Is.True, action.ToString());
        Assert.That(SimAssets.IsKnown(SimAssetKind.Tether, 98), Is.True);
    }

    [TestCase(178, "16270435")]
    [TestCase(0, "36245071")]
    public void FinalWordPlacesTheBeaconsAndWalksSixFollowersBetweenOppositeSwords(int seed, string roles)
    {
        var fragment = new Fragment(Window.Word);
        var checks = 0;
        Successful(Follow(fragment, seed, 28, probe =>
        {
            SimCharacter Slot(int i) => AtSeat(probe, roles[i] - '0');
            if (probe.Crossed(18.6f))
            {
                AtPoint(Slot(0), new(0, -17.9f));
                AtPoint(Slot(4), new(0, 13.75f));
                for (var i = 0; i < 8; i++)
                {
                    if (i % 4 != 0) AtPoint(Slot(i), new(0, 11));
                    Assert.That(Slot(i).HasStatus((ushort)(i < 4 ? i == 0 ? 2153 : 2152 : i == 4 ? 2155 : 2154)), Is.True);
                }
                checks++;
            }
            if (probe.Crossed(21.6f) || probe.Crossed(23.9f))
            {
                AtPoint(Slot(0), new(0, -17.9f));
                AtPoint(Slot(4), new(0, 13.75f));
                for (var i = 0; i < 8; i++)
                    if (i % 4 != 0) AtPoint(Slot(i), new(0, probe.Time < 22 ? 1.75f : -7.5f), .9f);
                checks++;
            }
        }));
        Assert.That(checks, Is.EqualTo(3));
        Assert.That(fragment.Count(TeaSkill.Retribution), Is.Zero);
    }

    [TestCase(178, 18561u)]
    [TestCase(0, 18560u)]
    public void ActingInPlaceFailsBothTheStillAndTheMovingInstruction(int seed, uint expected)
    {
        var fragment = new Fragment(Window.Word);
        var run = Follow(fragment, seed, 17.3f, probe =>
        {
            if (probe.Time is < 14 or > 16.15f) return;
            var actor = (SimNpc)AtSeat(probe, 6);
            actor.StopMoving();
            actor.OwnerActing = true;
        });
        Assert.That(run.Deaths.Select(d => ((int)d.Role, d.ActionId)), Is.EqualTo(new[] { (6, (uint?)expected) }));
    }

    [TestCase(1, -11f)]
    [TestCase(5, 7f)]
    public void MarchPunishesOnlyTheFollowerWhoTouchesLightOrLeavesDark(int role, float z)
    {
        var fragment = new Fragment(Window.Word);
        var run = Follow(fragment, 178, 24.6f, probe =>
        {
            if (probe.Crossed(19.3f)) Place(AtSeat(probe, "16270435"[role] - '0'), new(0, z));
        });
        Assert.That(run.Deaths.Select(d => ((int)d.Role, d.ActionId)),
            Is.EqualTo(new[] { ("16270435"[role] - '0', (uint?)TeaSkill.Retribution) }));
    }

    [TestCase(178, 38.6f, 44.7f)]
    [TestCase(1, 44.7f, 38.6f)]
    public void OpticalSightSeparatesSameHalfTargetsAndUsesEightDistinctSpreads(int seed, float spread, float stack)
    {
        var fragment = new Fragment(Window.Sight);
        var positions = new Vector2[] { new(0, -11), new(8, -6), new(-9, -7), new(0, 0),
            new(-11, 4), new(13, 2), new(0, 11), new(9, 9) };
        var checks = 0;
        Successful(Follow(fragment, seed, 46.3f, probe =>
        {
            if (probe.Crossed(spread - .3f))
            {
                for (var i = 0; i < 8; i++) AtPoint(AtSeat(probe, i), positions[i]);
                checks++;
            }
            if (!probe.Crossed(stack - .3f)) return;
            foreach (var z in new[] { -6.5f, 6.5f })
                Assert.That(probe.World.Party.AllMembers().Count(m => Within(Flat(m), new(0, z), .6f)), Is.EqualTo(4));
            checks++;
        }));
        Assert.That(checks, Is.EqualTo(2));
        var singles = fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Individual).ToArray();
        Assert.That(singles.Select(h => h.Hits.Single()).Distinct().Count(), Is.EqualTo(8));
        var groups = fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Collective).ToArray();
        Assert.That(groups.Select(h => h.Hits.Count), Is.EqualTo(new[] { 4, 4 }));
        Assert.That(groups.SelectMany(h => h.Hits).Distinct().Count(), Is.EqualTo(8));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OpticalSightAllowsThreeFiveButDetonatesALoneMarker(bool solo)
    {
        var fragment = new Fragment(Window.Sight);
        var run = Follow(fragment, 1, 40.5f, probe =>
        {
            if (!probe.Crossed(38.3f)) return;
            var first = Flat(AtSeat(probe, 6));
            var other = Flat(AtSeat(probe, 5));
            var teammates = probe.World.Party.AllMembers().Where(m => m != AtSeat(probe, 6) && Within(Flat(m), first, 1))
                .Take(solo ? 3 : 1).ToArray();
            foreach (var member in teammates) Place(member, other);
        });
        Assert.That(fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Collective).Select(h => h.Hits.Count),
            Is.EquivalentTo(solo ? new[] { 1, 7 } : new[] { 3, 5 }));
        Assert.That(fragment.Count(TeaSkill.Faithlessness), Is.EqualTo(solo ? 1 : 0));
        if (solo) Assert.That(run.Deaths, Has.Count.EqualTo(8));
        else Successful(run);
    }

    [Test]
    public void OverlappingSpreadsTriggerMagicVulnerabilityOnBothPlayers()
    {
        var fragment = new Fragment(Window.Sight);
        var run = Follow(fragment, 178, 40.3f, probe =>
        {
            if (probe.Crossed(38.2f)) Place(AtSeat(probe, 4), Flat(AtSeat(probe, 5)));
        });
        Assert.That(run.Deaths.Select(d => (int)d.Role), Is.EquivalentTo(new[] { 4, 5 }));
    }

    [Test]
    public void OpticalSpreadRepeatsOneTargetWhenOnlySevenRemain()
    {
        var fragment = new Fragment(Window.Sight);
        var run = Follow(fragment, 178, 40.3f, probe =>
        {
            if (probe.Crossed(32)) ((SimPartyNpc)AtSeat(probe, 7)).OnKilled(false);
        });
        var singles = fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Individual)
            .Select(h => ((ISimPartyMember)h.Hits.Single()).Role).ToArray();
        Assert.That(singles, Has.Length.EqualTo(8));
        Assert.That(singles.Distinct().Select(role => (int)role), Is.EquivalentTo(Enumerable.Range(0, 7)));
        Assert.That(run.Deaths.Single().Role, Is.EqualTo(singles.GroupBy(r => r).Single(g => g.Count() == 2).Key));
    }

    [TestCase(178, "13520647", -22.5f, true, true)]
    [TestCase(10, "21034576", 22.5f, true, false)]
    [TestCase(3, "64231705", 22.5f, false, true)]
    [TestCase(5, "15276304", -22.5f, false, false)]
    public void AlphaUsesTheUnlitCloneWithIndependentSwords(int seed, string order, float safe, bool first, bool second)
    {
        var fragment = new Fragment(Window.Alpha);
        var checks = 0;
        Successful(Follow(fragment, seed, 100, probe =>
        {
            SimCharacter Slot(int i) => AtSeat(probe, order[i] - '0');
            if (probe.Crossed(56)) Slot(5).RemoveStatus(StatusId.EnigmaCodex);
            if (probe.Crossed(70))
            {
                var links = probe.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId == 98).ToArray();
                Assert.That(links, Has.Length.EqualTo(7));
                Assert.That(links.Any(t => t.A == Slot(5)), Is.False);
                checks++;
            }
            if (probe.Crossed(87.5f))
            {
                var axis = Clock(safe, 1);
                AtPoint(Slot(0), axis * 16.8f);
                for (var i = 1; i < 8; i++)
                {
                    var p = Flat(Slot(i));
                    Assert.That(Vector2.Dot(axis, p), Is.EqualTo(-16.8f).Within(.55f));
                    Assert.That((axis.X * p.Y - axis.Y * p.X) * (i <= 3 ? -1 : 1), Is.GreaterThan(1.95f));
                }
                checks++;
            }
            if (probe.Crossed(89.5f) || probe.Crossed(93.5f))
            {
                Assert.That(fragment.Perfect.RequiresStillness(Slot(1)), Is.EqualTo(!(probe.Time < 90 ? first : second)));
                checks++;
            }
        }));
        Assert.That(checks, Is.EqualTo(4));
        Assert.That(fragment.Resolved.Single(h => h.Action.ActionId == (uint)TeaSkill.Obloquy).Hits, Has.Count.EqualTo(1));
        Assert.That(fragment.Resolved.Single(h => h.Action.ActionId == ActionId.PlaintOfSolidarity).Hits, Has.Count.EqualTo(4));
        Assert.That(fragment.Resolved.Where(h => h.Action.ActionId == ActionId.PlaintOfSeverity).Select(h => h.Hits.Count),
            Is.EqualTo(new[] { 1, 1, 1 }));
        Assert.That(fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Cross).Select(h => h.Hits.Count),
            Is.EqualTo(new[] { 0, 0, 0 }));
    }

    [TestCase(178, "41560273", 180, false)]
    [TestCase(42, "04126735", 180, true)]
    [TestCase(8, "07413265", 90, false)]
    [TestCase(2, "36542170", 270, true)]
    public void BetaSeparatesThreeJumpBaitsThenResolvesSightBeforeTheDonut(int seed, string order, int donut, bool spread)
    {
        var fragment = new Fragment(Window.Beta);
        Vector2[] baits = [new(17.9f, 0), new(0, 17), new(-17, 0)];
        int[] angles = [0, 315, 45, 90, 270, 225, 180, 135];
        var checks = 0;
        Successful(Follow(fragment, seed, 200, probe =>
        {
            SimCharacter Slot(int index) => AtSeat(probe, order[index] - '0');
            if (probe.Crossed(151.4f))
            {
                foreach (var point in baits)
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Count(e => e.IsActive &&
                        e.BNpcBaseId == BNpcBaseId.PerfectAlexander && Within(Flat(e), point, .3f)), Is.EqualTo(1));
                checks++;
            }
            if (probe.Crossed(175.1f))
            {
                AtPoint(Slot(0), new(0, -17.9f));
                AtPoint(Slot(4), baits[0]);
                foreach (var i in new[] { 1, 2, 3, 5 }) AtPoint(Slot(i), new(14.5f, -3.5f));
                AtPoint(Slot(6), new(14.5f, 3.5f));
                AtPoint(Slot(7), new(14.5f, 0));
                var links = probe.World.Children.OfType<SimTether>().Where(t => t.IsActive).ToArray();
                Assert.That(links.Single(t => t.TetherId == TetherId.HouseArrest).A, Is.SameAs(Slot(1)));
                Assert.That(links.Single(t => t.TetherId == TetherId.RestrainingOrder).A, Is.SameAs(Slot(2)));
                checks++;
            }
            if (probe.Crossed(181.3f))
            {
                foreach (var i in new[] { 0, 1, 2, 3, 5 }) AtPoint(Slot(i), new(0, -16.5f));
                AtPoint(Slot(4), baits[0]);
                AtPoint(Slot(6), baits[1]);
                AtPoint(Slot(7), baits[2]);
                checks++;
            }
            if (probe.Crossed(185.4f))
            {
                AtPoint(AtSeat(probe, 2), Vector2.Zero);
                AtPoint(AtSeat(probe, 3), Vector2.Zero);
                checks++;
            }
            if (probe.Crossed(188.4f))
            {
                for (var i = 0; i < 8; i++)
                    AtPoint(Slot(i), spread ? order[i] == '3' ? Vector2.Zero : Clock(angles[i], 11) : new(0, i < 4 ? -6 : 6));
                checks++;
            }
            if (probe.Crossed(193.3f))
            {
                foreach (var actor in probe.World.Party.AllMembers()) AtPoint(actor, Clock(donut, donut == 90 ? 17.9f : 17));
                checks++;
            }
        }));
        Assert.That(checks, Is.EqualTo(6));
        var jumps = fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Jump).ToArray();
        Assert.That(jumps.Select(h => (int)((ISimPartyMember)h.Hits.Single()).Role),
            Is.EqualTo(new[] { order[4] - '0', order[6] - '0', order[7] - '0' }));
        Assert.That(fragment.Resolved.Single(h => h.Action.ActionId == ActionId.PlaintOfSolidarity).Hits, Has.Count.EqualTo(5));
        Assert.That(fragment.Count(TeaSkill.Individual), Is.EqualTo(spread ? 8 : 0));
        Assert.That(fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Collective).Select(h => h.Hits.Count),
            Is.EqualTo(spread ? Array.Empty<int>() : new[] { 4, 4 }));
        Assert.That(fragment.Resolved.Single(h => h.Action.ActionId == (uint)TeaSkill.Radiant).Hits, Is.Empty);
    }

    [Test]
    public void BetaJumpUsesTheFarthestPlayerAtTheActualSnapshot()
    {
        var fragment = new Fragment(Window.Beta);
        Successful(Follow(fragment, 178, 183.6f, probe =>
        {
            if (!probe.Crossed(182.2f)) return;
            Place(AtSeat(probe, 3), new(0, -16.5f));
            Place(AtSeat(probe, 6), new(-17.7f, 0));
        }));
        var jumps = fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.Jump).ToArray();
        Assert.That(jumps.Select(h => (int)((ISimPartyMember)h.Hits.Single()).Role), Is.EqualTo(new[] { 0, 7, 6 }));
        Assert.That(jumps[2].Origin.Position.X, Is.EqualTo(-17.7f).Within(.1f));
    }

    [TestCase(0, "021", 0, 8, -8, 8)]
    [TestCase(2, "201", 0, 8, 8, 8)]
    [TestCase(3, "012", 8, 8, 8, 0)]
    [TestCase(5, "210", 8, 0, 8, 8)]
    [TestCase(6, "102", 8, 8, 0, 8)]
    [TestCase(16, "120", -8, 8, 0, 8)]
    public void JudgmentCrossesFromThirdToFirstAfterTheFirstExplosion(int seed, string order, int x, int z, int endX, int endZ)
    {
        var fragment = new Fragment(Window.Judgment);
        var wait = new Vector2(x, z);
        var share = new Vector2(endX, endZ);
        Assert.That(PerfectAlexander.TrineRoute(order[0] - '0', order[2] - '0'), Is.EqualTo((wait, share)));
        var checks = 0;
        var cells = new HashSet<Vector2>();
        Successful(Follow(fragment, seed, 23.6f, probe =>
        {
            if (probe.Crossed(17.1f) || probe.Crossed(19) || probe.Crossed(22.1f))
            {
                foreach (var actor in probe.World.Party.AllMembers()) AtPoint(actor, probe.Time < 18 ? wait : share);
                checks++;
            }
            for (var wave = 0; wave < 3; wave++)
            {
                if (!probe.Crossed(17.9f + 2 * wave)) continue;
                var lit = fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.AlmightyHit)
                    .Select(h => new Vector2(h.Origin.Position.X, h.Origin.Position.Z)).Where(p => cells.Add(p)).ToArray();
                Assert.That(lit.Length, Is.InRange(8, 9));
                Assert.That(lit, Does.Contain(new Vector2((order[wave] - '1') * 8, 8)));
                Assert.That(lit.Contains(new(8, 0)), Is.EqualTo(order[wave] == '0'));
                checks++;
            }
        }));
        Assert.That(checks, Is.EqualTo(6));
        Assert.That(cells, Has.Count.EqualTo(25));
        Assert.That(fragment.Count(TeaSkill.AlmightyHit), Is.EqualTo(25));
        Assert.That(fragment.Resolved.Where(h => h.Action.ActionId == (uint)TeaSkill.AlmightyHit).SelectMany(h => h.Hits), Is.Empty);
        Assert.That(fragment.Resolved.Single(h => h.Action.ActionId == (uint)TeaSkill.Grace).Hits, Has.Count.EqualTo(8));
    }
}
