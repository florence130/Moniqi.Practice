using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.Encounter.FruDragoonPlayer;

namespace AnoMech.Tests;

public sealed class FruDragoonAiPlanningTests
{
    [Test]
    public void LifeWindowCanCoverTheRegroupWithoutOpeningTheDiveDuringRays()
    {
        Assert.That(FruPartyCombat.HoldIceGeirskogul(EdenPhase.Ice, 38, 3555), Is.True);
        Assert.That(FruPartyCombat.HoldIceGeirskogul(EdenPhase.Ice, 38, 85), Is.False);
        Assert.That(FruPartyCombat.HoldIceGeirskogul(EdenPhase.Usurper, 38, 3555), Is.False);
        Assert.That(FruPartyCombat.HoldIceGeirskogul(EdenPhase.Ice, FruIceSequence.RayAimAt, 3555), Is.False);
        Assert.That(FruPartyCombat.HoldIceDive(EdenPhase.Ice, FruIceSequence.RayAimAt, "STARDIVER"), Is.True);
        Assert.That(FruPartyCombat.HoldIceDive(EdenPhase.Ice, FruIceSequence.BaitsEndAt, "STARDIVER"), Is.False);
    }

    [Test]
    public void OneMinuteBurstWaitsOnlyWhenTheNextHideAbsorbsTheDelay()
    {
        // After Diamond Dust the next charge returns during Light Rampant.
        Assert.That(WaitForPartyBurst((0, 11), (59, 29)), Is.True);
        Assert.That(WaitForPartyBurst((9, 11), (59, 29)), Is.False);
        Assert.That(WaitForPartyBurst((0, 11), (59, 12)), Is.False);
        Assert.That(WaitForPartyBurst((0, 11), (65, 29)), Is.False);
        Assert.That(WaitForPartyBurst((0, 11), (28, 62)), Is.False);
        Assert.That(WaitForPartyBurst((0, 11), null), Is.False);
        Assert.That(WaitForPartyBurst((0, float.MaxValue), (59, 29)), Is.False);
    }

    [Test]
    public void PandoraRetriesAtRecoveryAndLeavesRoomForNativeLocks()
    {
        Assert.That(RecoveryCheck(true, 0), Is.GreaterThan(0).And.LessThan(.02));
        Assert.That(RecoveryCheck(true, .09), Is.LessThan(.02));
        Assert.That(RecoveryCheck(true, .004), Is.EqualTo(.004));
        Assert.That(RecoveryCheck(true, .3), Is.EqualTo(.3));
        Assert.That(RecoveryCheck(true, null), Is.Null);
        Assert.That(RecoveryCheck(false, 0), Is.Zero);
        var window = Window(EdenPhase.Pandora, false, null, null);
        Assert.That(window.CanWeave(16480, 1.6), Is.False);
        Assert.That(window.CanWeave(16480, 1.7), Is.True);
        Assert.That(window.CanDose(1.2), Is.False);
        Assert.That(window.CanDose(1.3), Is.True);
    }

    [Test]
    public void PandoraRechecksARefusedGcdWithoutBypassingPendingInput()
    {
        var input = new CombatAutomaticInput();
        input.Tick(10, true, () => null);
        input.ObserveRecovery(10, RecoveryCheck(true, 0));
        input.Tick(10.02f, false, () => throw new System.InvalidOperationException());
        input.Tick(10.03f, true, () => (true, (ushort)1, (ushort)2));
        Assert.That(input.Failure, Is.Null);
        Assert.That(input.Accepted, Is.EqualTo(1));
    }

    [Test]
    public void PandoraOpeningAdvancesRaidenOnlyOnTheShortMeleeApproach()
    {
        Assert.That(WaitForPandoraMelee(.118, 7, 1), Is.True);
        Assert.That(WaitForPandoraMelee(.8, 3, 1), Is.False);
        Assert.That(WaitForPandoraMelee(.9, 4, 1), Is.False);
        Assert.That(WaitForPandoraMelee(.1, 7, 5), Is.False);
        Assert.That(WaitForPandoraMelee(null, 7, 1), Is.False);
        Assert.That(ReachableWeaponskill(7, 75), Is.EqualTo(90));
    }

    [Test]
    public void PandoraLastWyrmwindMustLandBeforeHelperRelease()
    {
        // Pull 2411. The final press had 0.86 s left, versus 1.26-1.31 s for the previous ten hits.
        var late = Window(EdenPhase.Pandora, false, null, .86);
        Assert.That(late.CanWeave(25773, 1.8), Is.False);
        Assert.That(late.LastWyrmwindSlot(1.8), Is.False);
        var earlier = Window(EdenPhase.Pandora, false, null, 2.5);
        Assert.That(earlier.LastWyrmwindSlot(1.8), Is.True);
        Assert.That(earlier.LastWyrmwindSlot(.6), Is.False);
        Assert.That(Window(EdenPhase.Pandora, false, null, 6).LastWyrmwindSlot(1.8), Is.False);
        Assert.That(Window(EdenPhase.Pandora, false, null, null).LastWyrmwindSlot(1.8), Is.False);
        Assert.That(Window(EdenPhase.Fatebreaker, false, null, 2.5).LastWyrmwindSlot(1.8), Is.False);
    }

    [Test]
    public void OnlyConfirmedJointKillReservesLitanyAndReleasesItInPandora()
    {
        var reserve = Window(EdenPhase.Both, false, null, null, reserveForPandora: true);
        Assert.That(reserve.CanWeave(3557, 1.8), Is.False);
        foreach (uint id in new uint[] { 83, 85, 3555, 96, 25773 })
            Assert.That(reserve.CanWeave(id, 1.8), Is.True);
        Assert.That(Window(EdenPhase.Both, false, null, null).CanWeave(3557, 1.8), Is.True);
        Assert.That(Window(EdenPhase.Pandora, false, null, null, reserveForPandora: true).CanWeave(3557, 1.8), Is.True);
        Assert.That(Window(EdenPhase.Usurper, true, null, null, reserveForPandora: true).Plan, Is.EqualTo(BurstPlan.SaveForIce));
    }

    [Test]
    public void TowerBlastburnReservesLifeSurgeWithoutStoppingPiercingTalon()
    {
        // Pull 4025. Life Surge at 03.966, Blastburn at 05.014, next GCD at 05.831.
        var approach = Window(EdenPhase.Fatebreaker, false, null, null, knockbackIn: 1.048);
        Assert.That(approach.CanWeave(83, 1.865), Is.False);
        Assert.That(approach.CanWeave(83, .9), Is.True);
        Assert.That(approach.CanWeave(16478, 1.865), Is.True);
        Assert.That(Window(EdenPhase.Fatebreaker, false, null, null, knockbackIn: 0).CanWeave(83, .8), Is.False);
        Assert.That(ReachableWeaponskill(10, Weaponskill(3556, false, 0)), Is.EqualTo(90));
        Assert.That(Window(EdenPhase.Fatebreaker, false, null, null).CanWeave(83, 1.8), Is.True);
    }

    [Test]
    public void DarkestDanceReservesLifeSurgeAcrossThePushWithoutBlockingOtherWeaves()
    {
        // The knockback is applied after the 46.8s cast, not when Oracle jumps to the tank.
        var before = DanceKnockbackIn(134.44);
        Assert.That(before, Is.EqualTo(1.04).Within(.001));
        var approach = Window(EdenPhase.Oracle, false, null, null, knockbackIn: before);
        Assert.That(approach.CanWeave(83, 1.86), Is.False);
        Assert.That(approach.CanWeave(83, .9), Is.True);
        Assert.That(approach.CanWeave(16478, 1.86), Is.True);
        Assert.That(DanceKnockbackIn(135.52), Is.Zero);
        Assert.That(DanceKnockbackIn(136), Is.Null);
        Assert.That(Window(EdenPhase.Oracle, false, null, null, DanceKnockbackIn(136)).CanWeave(83, 1.86), Is.True);
    }

    [Test]
    public void FatebreakerFinishReleasesGeirskogulBeforeEnrageAndProtectsNastrond()
    {
        var kill = FatebreakerKillIn(946089, 22289071, 5.89);
        var first = Window(EdenPhase.Fatebreaker, false, null, null, killIn: kill);
        Assert.That(first.Plan, Is.EqualTo(BurstPlan.Finish));
        Assert.That(first.CanWeave(3555, 1.8), Is.True);
        var ready = Window(EdenPhase.Fatebreaker, false, null, null, killIn: kill, nastrondReady: true);
        Assert.That(ready.CanWeave(7400, 1.1), Is.True);
        Assert.That(ready.CanWeave(7400, .6), Is.False);
        Assert.That(ready.CanWeave(83, 1.1), Is.False);
        Assert.That(ready.CanDose(1.8), Is.False);
        Assert.That(ready.CanWeave(16480, 1.8), Is.True);
        Assert.That(ready.CanWeave(36956, .8), Is.True);
        var late = Window(EdenPhase.Fatebreaker, false, null, 2.9, killIn: FatebreakerKillIn(55726, 22289071, .44));
        Assert.That(late.CanWeave(7400, 1.8), Is.False);
        Assert.That(Window(EdenPhase.Fatebreaker, false, null, .7, killIn: kill).CanWeave(7400, 1.8), Is.False);
    }

    [Test]
    public void FatebreakerForecastRequiresLowHealthAndContinuousDamageAfterReturn()
    {
        foreach (double? estimate in new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity, 8.1 })
            Assert.That(FatebreakerKillIn(500, 10000, estimate), Is.Null);
        Assert.That(FatebreakerKillIn(501, 10000, 4), Is.Null);
        Assert.That(FatebreakerKillIn(0, 10000, 4), Is.Null);
        Assert.That(Window(EdenPhase.Fatebreaker, false, 10, null, killIn: 3).Plan, Is.EqualTo(BurstPlan.Scheduled));
        Assert.That(Window(EdenPhase.Fatebreaker, false, null, null).Plan, Is.EqualTo(BurstPlan.Scheduled));
    }

    [Test]
    public void FatebreakerForecastCannotOverrideUsurperHoldOrIceRelease()
    {
        foreach (var phase in new[] { EdenPhase.Usurper, EdenPhase.Ice })
        foreach (var hold in new[] { true, false })
            Assert.That(Window(phase, hold, null, null, knockbackIn: .1, killIn: .4, nastrondReady: true),
                Is.EqualTo(Window(phase, hold, null, null)));
    }

    [Test]
    public void PiercingTalonFillsDisengagementWithoutBreakingTheCombo()
    {
        var next = Weaponskill(36955, false, 0);
        Assert.That(ReachableWeaponskill(3, next), Is.EqualTo(25772));
        Assert.That(ReachableWeaponskill(3.01f, next), Is.EqualTo(90));
        Assert.That(new DragoonKit().Find(ReachableWeaponskill(20, next), 100)?.KeepsCombo, Is.True);
        Assert.That(ReachableWeaponskill(20.01f, next), Is.Zero);
        Assert.That(AttackRangeBand(20), Is.GreaterThan(AttackRangeBand(20.01f)));
    }

    [Test]
    public void StardiverNeedsTheFirstWeaveAndStarcrossFitsTheNextShortSlot()
    {
        var window = Window(EdenPhase.Fatebreaker, false, 15, null);
        Assert.That(window.CanWeave(16480, 1.6), Is.True);
        Assert.That(window.CanWeave(16480, 1.5), Is.False);
        Assert.That(window.CanWeave(36956, .75), Is.True);
        Assert.That(window.CanWeave(36956, .6), Is.False);
        Assert.That(window.CanWeave(96, .8), Is.False);
        Assert.That(window.CanWeave(25772, 2), Is.False);
    }

    [Test]
    public void EnrageAndDisappearanceRejectLateHitsAndBuffs()
    {
        var opening = Window(EdenPhase.Fatebreaker, false, 1.2, null);
        Assert.That(opening.Plan, Is.EqualTo(BurstPlan.Scheduled));
        Assert.That(opening.CanWeave(16480, 1.7), Is.False);
        Assert.That(opening.CanWeave(7400, 1.7), Is.True);
        var enrage = Window(EdenPhase.Fatebreaker, false, null, 1.1);
        Assert.That(enrage.Plan, Is.EqualTo(BurstPlan.Finish));
        Assert.That(enrage.CanWeave(36953, 1.4), Is.False);
        Assert.That(enrage.CanWeave(85, 1.4), Is.False);
        Assert.That(enrage.CanDose(1.4), Is.False);
    }

    [Test]
    public void FinalUsurperUptimeSpendsUntilThePartyCallsForIce()
    {
        Assert.That(Window(EdenPhase.Usurper, false, 12, null).Plan, Is.EqualTo(BurstPlan.Scheduled));
        Assert.That(Window(EdenPhase.Usurper, false, null, null).Plan, Is.EqualTo(BurstPlan.Finish));
        var push = Window(EdenPhase.Usurper, false, null, 8);
        var hold = Window(EdenPhase.Usurper, true, null, 8);
        var ice = Window(EdenPhase.Ice, false, null, null);
        Assert.That(push.Plan, Is.EqualTo(BurstPlan.Finish));
        Assert.That(hold.Plan, Is.EqualTo(BurstPlan.SaveForIce));
        Assert.That(ice.Plan, Is.EqualTo(BurstPlan.Scheduled));
        foreach (uint id in new uint[] { 83, 85, 3557, 3555, 96, 16478, 25773 })
        {
            Assert.That(push.CanWeave(id, 1.8), Is.True, $"Push {id}");
            Assert.That(hold.CanWeave(id, 1.8), Is.False, $"Reserve {id}");
            Assert.That(ice.CanWeave(id, 1.8), Is.True, $"Release {id}");
        }
        Assert.That(push.CanDose(1.8), Is.True);
        Assert.That(hold.CanDose(1.8), Is.False);
        Assert.That(hold.CanWeave(36956, .8), Is.True);
        Assert.That(Window(EdenPhase.Usurper, true, 10, null).Plan, Is.EqualTo(BurstPlan.SaveForIce));
        Assert.That(Window(EdenPhase.Usurper, false, 5, .7).CanWeave(7400, 1.8), Is.False);
    }
}
