using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.P1LivingLiquid;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Tests;

public sealed class TeaLiquidWindowTests
{
    private static SimEnemy[] Actors(SimWorld world, uint id) => world.Children.OfType<SimEnemy>()
        .Where(enemy => enemy.IsActive && enemy.BNpcBaseId == id).ToArray();

    private static void NumericalWindow(float until, Action<LivingLiquid, ScenarioProbe> examine)
    {
        var scenario = new TeaP1OpeningScenario { Numerical = true };
        var run = ScenarioRun.Execute(typeof(TeaP1OpeningScenario), 0, 178, new()
        {
            CreateScenario = () => scenario, FrameSeconds = .05f, StopAt = until,
            WriteArtifactsOnFailure = false, Probe = probe =>
            {
                if (scenario.Stage is LivingLiquid stage) examine(stage, probe);
            }
        });
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(until - .05f), run.ToString());
    }

    [Test]
    public void SplitKeepsOddPointOnBodyWithoutCreditOrThreatForTheTransfer()
    {
        uint before = 0;
        long damage = 0;
        decimal threat = 0;
        var checkedSplit = false;
        NumericalWindow(21, (_, probe) =>
        {
            if (!probe.Crossed(18) && !probe.Crossed(20)) return;
            var world = probe.World;
            var main = world.Party.Get(0)!;
            var liquid = Actors(world, BNpcBaseId.LivingLiquid).Single();
            var events = world.SimEvents;
            if (probe.Crossed(18))
            {
                Assert.That(main.SplitCurrentHealth(), Is.Zero);
                Assert.That(liquid.HealthFloor, Is.EqualTo(1));
                liquid.ApplyDamage(501, 75, source: main);
                events.Dispatch();
                before = liquid.Health;
                Assert.That(before % 2, Is.EqualTo(1));
                damage = events.Meter.DamageForSeat(0);
                threat = events.Threat.Amount(liquid, main);
                return;
            }
            var hand = Actors(world, BNpcBaseId.LiquidHand).Single();
            Assert.That(hand.MaxHealth, Is.EqualTo(liquid.MaxHealth));
            Assert.That(hand.Health, Is.EqualTo(before / 2));
            Assert.That(liquid.Health, Is.EqualTo(hand.Health + 1));
            Assert.That(events.Meter.DamageForSeat(0), Is.EqualTo(damage));
            Assert.That(events.Threat.Amount(liquid, main), Is.EqualTo(threat));
            checkedSplit = true;
        });
        Assert.That(checkedSplit, Is.True);
    }

    [TestCase(10000u, 9501u, false)]
    [TestCase(10000u, 9500u, true)]
    [TestCase(9500u, 10000u, true)]
    [TestCase(9499u, 10000u, true)]
    public void HandOfPainFailsAtFivePercentOfSharedMaximum(uint body, uint arm, bool fails) =>
        Assert.That(LivingLiquid.ImbalancedHealth(body, arm, 10000), Is.EqualTo(fails));

    [Test]
    public void ASecondDollHittingTheSamePlayerWithinSixSecondsFailsTheParty()
    {
        var scenario = new TeaP1OpeningScenario();
        var observed = false;
        var result = ScenarioRun.Execute(typeof(TeaP1OpeningScenario), 0, 178, new()
        {
            CreateScenario = () => scenario, FrameSeconds = .05f, StopAt = 43, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(41)) return;
                var owner = probe.World.Party.Get(4)!;
                var other = Actors(probe.World, BNpcBaseId.JagdDoll).MaxBy(d => Vector3.DistanceSquared(d.Position, owner.Position))!;
                Assert.That(owner.HasStatus(706), Is.True);
                scenario.Stage!.Resolved(new(TeaHits.Hit(TeaSkill.Exhaust), other, new(other.Position, 0), [owner], [], [], 0));
                observed = true;
            }
        });
        Assert.That(observed, Is.True);
        Assert.That(result.MechanicFailures.Select(failure => failure.Reason), Has.Some.Contains("排气"));
    }

    [Test]
    public void ProvokeRequiresCurrentTankAndFreshConfirmation()
    {
        var checkedSwap = false;
        NumericalWindow(23, (stage, probe) =>
        {
            if (!probe.Crossed(22)) return;
            var boss = Actors(probe.World, BNpcBaseId.LivingLiquid).Single();
            var main = probe.World.Party.Get(0)!;
            var off = probe.World.Party.Get(1)!;
            stage.Ability(off, boss, 7533, 0);
            stage.Ability(probe.World.Party.Get(5)!, boss, 7533, 1);
            Assert.That(stage.Tank(boss), Is.SameAs(main));
            stage.Ability(off, boss, 7533, 1);
            Assert.That(stage.Tank(boss), Is.SameAs(off));
            stage.Ability(main, boss, 7533, 2);
            stage.Ability(off, boss, 7533, 1);
            Assert.That(stage.Tank(boss), Is.SameAs(main));
            Assert.That(stage.Tank(Actors(probe.World, BNpcBaseId.LiquidHand).Single()), Is.SameAs(off));
            checkedSwap = true;
        });
        Assert.That(checkedSwap, Is.True);
    }

    [Test]
    public void ConfirmedProvokeAndPeerShirkUseOneThreatTablePerBoss()
    {
        var observed = false;
        NumericalWindow(23, (stage, probe) =>
        {
            if (!probe.Crossed(22)) return;
            var world = probe.World;
            var boss = Actors(world, BNpcBaseId.LivingLiquid).Single();
            var hand = Actors(world, BNpcBaseId.LiquidHand).Single();
            var main = world.Party.Get(0)!;
            var off = world.Party.Get(1)!;
            var threat = world.SimEvents.Threat;
            threat.Damage(world, boss, main, 1000);
            threat.Damage(world, hand, off, 2000);
            stage.Ability(off, boss, 7533, 7);
            stage.Ability(off, boss, 7533, 7);
            Assert.That(PartyEnmity.Seats(world, boss)[0], Is.EqualTo(1));
            threat.Shirk(world, off, main, peerInput: 9);
            var before = threat.Amount(boss, off);
            Assert.That(before, Is.Positive);
            // Confirming Provoke twice would add a second point to the transferred balance.
            Assert.That(before / .75m, Is.EqualTo((threat.Amount(boss, main) - before / 3m) + 1m));
            Assert.That(stage.Tank(boss), Is.SameAs(main));
            Assert.That(stage.Tank(hand), Is.SameAs(off));
            Assert.That(threat.Amount(hand, off), Is.EqualTo(3m * threat.Amount(hand, main)));
            threat.Shirk(world, off, main, peerInput: 9);
            Assert.That(threat.Amount(boss, off), Is.EqualTo(before));
            var rage = Actors(world, BNpcBaseId.LiquidRage).First();
            stage.Ability(main, rage, 7533, 8);
            Assert.That(stage.Tank(rage), Is.Null);
            Assert.That(PartyEnmity.Seats(world, rage), Is.Empty);
            observed = true;
        });
        Assert.That(observed, Is.True);
    }

    [Test]
    public void FirstConfirmedHitBindsAndOnlyTheOwnersProjectileClearsTheWait()
    {
        SimCharacter? owner = null;
        NumericalWindow(37.3f, (stage, probe) =>
        {
            var world = probe.World;
            if (probe.Crossed(35))
            {
                var dolls = Actors(world, BNpcBaseId.JagdDoll);
                Assert.That(dolls, Has.Length.EqualTo(4));
                Assert.That(dolls.Select(stage.Tank), Is.All.Null);
                var doll = dolls[1];
                owner = world.Party.Get(5)!;
                var other = world.Party.Get(6)!;
                static DamageActorIdentity Identity(SimCharacter actor) => new(actor, actor.EntityId, actor.GameObjectId.Id);
                var stale = world.DamageContext with { Generation = world.DamageContext.Generation + 1 };
                stage.Damaged(new(null, 75, Identity(other), Identity(doll), doll.Health + 1, doll.Health, 1, [], stale));
                Assert.That(stage.Tank(doll), Is.Null);
                doll.ApplyDamage(doll.MaxHealth * 3 / 5, 75, source: owner);
                world.SimEvents.Dispatch();
                Assert.That(stage.Tank(doll), Is.SameAs(owner));
                stage.AttackCommitted(owner, doll, 3577);
                Assert.That(stage.HoldOffense(owner), Is.True);
                doll.ApplyDamage(5, 3577, source: other);
                doll.ApplyDamage(5, 75, source: owner);
                world.SimEvents.Dispatch();
                Assert.That(stage.Tank(doll), Is.SameAs(owner));
                Assert.That(stage.HoldOffense(owner), Is.True);
                doll.ApplyDamage(5, 3577, source: owner);
                world.SimEvents.Dispatch();
                Assert.That(stage.HoldOffense(owner), Is.False);
                stage.AttackCommitted(owner, doll, 3577);
            }
            if (probe.Crossed(36)) Assert.That(stage.HoldOffense(owner!), Is.True);
            if (probe.Crossed(36.8f)) Assert.That(stage.HoldOffense(owner!), Is.False);
        });
        Assert.That(owner, Is.Not.Null);
    }

    [TestCase(0u, false)]
    [TestCase(17499u, true)]
    [TestCase(17500u, false)]
    [TestCase(17501u, false)]
    public void AbsorptionRequiresALiveDollBelowOneQuarter(uint hp, bool ready) =>
        Assert.That(LivingLiquid.CanFeed(hp, 70000), Is.EqualTo(ready));

    [TestCase(3, 60)]
    [TestCase(12, 30)]
    [TestCase(23, 20)]
    [TestCase(87, 10)]
    [TestCase(110, 60)]
    public void DollHandlersReturnPastBothOrbsBeforeTheFirstWaves(int seed, int fps)
    {
        var observedExhaust = false;
        var regrouped = false;
        var result = ScenarioRun.Execute(typeof(TeaP1OpeningScenario), 0, seed, new()
        {
            FrameSeconds = 1f / fps, StopAt = 77, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(41))
                {
                    var handler = probe.World.Party.Get(4)!;
                    Assert.That(handler.HasStatus(706), Is.True);
                    observedExhaust = true;
                }
                if (probe.Crossed(47)) Assert.That(probe.World.Party.Get(4)!.HasStatus(706), Is.False);
                if (!probe.Crossed(66.7f)) return;
                Assert.That(Actors(probe.World, BNpcBaseId.JagdDoll), Is.Empty);
                regrouped = true;
            }
        });
        Assert.That(observedExhaust && regrouped && result.Passed, Is.True,
            $"{result.Elapsed} {result.Failure} {string.Join(", ", result.Deaths)}");
    }

    [TestCase(178, 60)]
    [TestCase(271, 30)]
    [TestCase(35, 20)]
    [TestCase(82, 10)]
    public void TwoDistinctTornadoesLaunchOnStraightSnapshotPaths(int seed, int fps)
    {
        Dictionary<SimEnemy, Vector3>? origins = null;
        var directions = new Dictionary<SimEnemy, Vector3>();
        var observed = false;
        var result = ScenarioRun.Execute(typeof(TeaP1OpeningScenario), 0, seed, new()
        {
            FrameSeconds = 1f / fps, StopAt = 45, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(41.8f))
                {
                    var orbs = Actors(probe.World, BNpcBaseId.Embolus);
                    var sources = Actors(probe.World, BNpcBaseId.LiquidRage);
                    Assert.That(orbs, Has.Length.EqualTo(2));
                    origins = orbs.ToDictionary(orb => orb, orb => orb.Position);
                    var launch = orbs.Select(orb => sources.MinBy(source => Vector3.DistanceSquared(orb.Position, source.Position))!).ToArray();
                    Assert.That(launch.Distinct().Count(), Is.EqualTo(2));
                    for (var i = 0; i < 2; ++i) Assert.That(Vector3.Distance(orbs[i].Position, launch[i].Position), Is.LessThan(.8f));
                }
                if (probe.Crossed(42.8f))
                    foreach (var (orb, from) in origins!) directions[orb] = Vector3.Normalize(orb.Position - from);
                if (!probe.Crossed(44)) return;
                foreach (var (orb, from) in origins!)
                {
                    Assert.That(orb.IsActive, Is.True);
                    Assert.That(Vector3.Dot(Vector3.Normalize(orb.Position - from), directions[orb]), Is.GreaterThan(.999f));
                }
                observed = true;
            }
        });
        Assert.That(observed && result.Passed, Is.True, $"{result.Elapsed} {result.Failure} {string.Join(", ", result.Deaths)}");
    }
}
