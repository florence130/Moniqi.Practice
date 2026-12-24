using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.Encounter.FruDragoonPlayer;
using static AnoMech.Scenarios.Fru.Encounter.FruJointSequence;

namespace AnoMech.Tests;

public sealed class FruDragoonLandingTests
{
    [Test]
    public void DyingLightDefersStarcrossWithoutBlockingTheComboOrTheNextTarget()
    {
        var samples = new CombatTargetUptime();
        var context = new DamageEventContext(System.Guid.NewGuid(), 1, "Ice");
        samples.Observe(context, 1, 17.363, 486622, 479931);
        samples.Observe(context, 1, 19.919, 479931, 344831);
        samples.Observe(context, 1, 20.458, 344831, 255769);
        samples.Observe(context, 1, 21.961, 255769, 91247);
        var estimate = samples.Remaining(context, 1, 22.542, 91247, 0);
        Assert.That(estimate, Is.InRange(1.19, 1.20));
        var left = LightTargetableFor(91247, FruEncounterRules.Maximum(EdenActor.Light), estimate);
        var light = Window(EdenPhase.Ice, false, left, null);
        Assert.That(light.CanWeave(36956, 1.8), Is.False);
        Assert.That(light.CanWeave(36953, 1.8), Is.False);
        Assert.That(light.CanWeave(7400, 1.8), Is.True);
        var next = Weaponskill(3556, false, 0);
        Assert.That(ReachableWeaponskill(2, next), Is.EqualTo(36952));
        Assert.That(ReachableWeaponskill(12, next), Is.EqualTo(90));
        var veil = Window(EdenPhase.Ice, false, null, null);
        Assert.That(veil.CanWeave(36956, .88), Is.True);
        Assert.That(veil.CanWeave(36956, .6), Is.False);
    }

    [Test]
    public void LightNeedsLowHealthAndAValidShortForecast()
    {
        var max = FruEncounterRules.Maximum(EdenActor.Light);
        foreach (double? value in new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity, 1.6 })
            Assert.That(LightTargetableFor(91247, max, value), Is.Null);
        Assert.That(LightTargetableFor(0, max, 1), Is.Null);
        Assert.That(LightTargetableFor(max / 16 + 1, max, 1), Is.Null);
        Assert.That(LightTargetableFor(max / 16, max, 1), Is.Not.Null);
    }

    [Test]
    public void LastSpiralBlowCanLandOnOracleInEitherTargetOrder()
    {
        const double elapsed = 97.25;
        var delay = new DragoonKit().Actions[Weaponskill(16479, false, 0)].HitDelay + .1;
        Assert.That(JointTargetableFor(EdenActor.JointUsurper, elapsed), Is.LessThan(delay));
        Assert.That(JointTargetableFor(EdenActor.JointOracle, elapsed), Is.GreaterThan(delay));
        Assert.That(PreferJointTarget(elapsed, EdenActor.JointOracle, 2, 2, 2300000, 2500000), Is.True);
        Assert.That(PreferJointTarget(elapsed, EdenActor.JointUsurper, 2, 2, 2500000, 2300000), Is.False);
        Assert.That(Weaponskill(16479, false, 12), Is.EqualTo(36954));
        var afterBarrage = JointTargetableFor(EdenActor.JointOracle, elapsed + 1.015);
        Assert.That(Window(EdenPhase.Both, false, afterBarrage, null).CanWeave(36956, 1.47), Is.True);
    }

    [Test]
    public void SwitchingForLandingNeverTradesMeleeForRangeAndOtherwiseBalancesHealth()
    {
        Assert.That(PreferJointTarget(97.25, EdenActor.JointOracle, 1, 2, 200, 100), Is.False);
        Assert.That(PreferJointTarget(97.25, EdenActor.JointUsurper, 2, 1, 100, 200), Is.True);
        Assert.That(PreferJointTarget(97, EdenActor.JointOracle, 2, 2, 100, 200), Is.False);
        Assert.That(PreferJointTarget(150, EdenActor.JointUsurper, 2, 2, 200, 100), Is.True);
    }

    [Test]
    public void StarcrossUsesTheLaterOriginalOnlyWhileItsHitStillFits()
    {
        static AttackWindow At(EdenActor actor, double elapsed) =>
            Window(EdenPhase.Both, false, JointTargetableFor(actor, elapsed), null);
        Assert.That(At(EdenActor.JointUsurper, 98).CanWeave(36956, 1.8), Is.False);
        Assert.That(At(EdenActor.JointOracle, 98.55).CanWeave(36956, 1.1), Is.True);
        var late = At(EdenActor.JointOracle, 98.6);
        Assert.That(late.CanWeave(36956, 1.1), Is.False);
        Assert.That(late.CanWeave(7400, 1.1), Is.True);
        Assert.That(At(EdenActor.JointOracle, 99.65).CanWeave(7400, 1.1), Is.False);
        Assert.That(At(EdenActor.JointOracle, 99.68).CanWeave(36956, 1.1), Is.False);
        Assert.That(JointTargetableFor(EdenActor.Fragment, 98), Is.Null);
    }

    [Test]
    public void ReturnClearsTheDeadlineAndPreservesBothBurstReservations()
    {
        foreach (var actor in new[] { EdenActor.JointUsurper, EdenActor.JointOracle })
        {
            var remaining = JointTargetableFor(actor, 150);
            Assert.That(remaining, Is.Null);
            var returned = Window(EdenPhase.Both, false, remaining, null, reserveForPandora: true);
            Assert.That(returned.CanWeave(3557, 1.8), Is.False);
            Assert.That(returned.CanWeave(36956, 1.8), Is.True);
        }
        Assert.That(Window(EdenPhase.Usurper, true, null, null).CanWeave(3555, 1.8), Is.False);
    }
}
