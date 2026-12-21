using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruSupportWindowsTests
{
    [Test]
    public void CarriedOffensiveCooldownsKeepTheirFollowUpAndNextRecast()
    {
        var ground = CombatRaidBurstPlanner.CarryLevel100Recasts(32,
            [(3639, 23485), (25755, 24381), (7535, 28794), (3639, 116318), (25755, 118732)],
            action => action == 3639 ? (25.967, 90) : null);
        Assert.That(ground, Is.EqualTo(new[] { 25967, 26863, 28794, 116318, 118732 }));
        var red = CombatRaidBurstPlanner.CarryLevel100Recasts(35,
            [(7517, 940), (7519, 1608), (7528, 1519), (7517, 26207), (7517, 74222)],
            action => action switch { 7517 => (3.21, 25), 7519 => (29.32, 35), _ => null });
        Assert.That(red, Is.EqualTo(new[] { 3210, 29320, 1519, 28210, 74222 }));
    }

    [Test]
    public void UsurperKeepsThePaidLightRampantDanceAcrossOneGcdOfDrift()
    {
        var dance = FruPartyProfile.Instance.Inputs(EdenPhase.Usurper)
            .Where(i => i.Seat == PartyRole.PhysRangedDps && i.TimeMs is >= 123740 and <= 128782).ToArray();
        Assert.That(dance.Select(i => i.Action), Is.EqualTo(new uint[] { 15997, 15999, 16002, 16192, 36983 }));
        // In a carried pull the second step became ready just after +128.74 s.
        // Leave the opener on its normal deadline and allow the chain to finish in order.
        Assert.That(FruPartyCombat.SupportRetryMs(EdenPhase.Usurper, dance[0]), Is.EqualTo(2500));
        foreach (var step in dance.Skip(1))
            Assert.That(FruPartyCombat.SupportRetryMs(EdenPhase.Usurper, step), Is.InRange(2600, 5500));
    }

    [Test]
    public void ReturnUsesEachSeatsOwnRoleActionForTheFirstWingOnly()
    {
        var inputs = FruPartyProfile.Instance.Inputs(EdenPhase.Both).Where(r => r.Action is 7548 or 7559 &&
            r.TimeMs is > 130000 and < 145000).ToArray();
        Assert.That(inputs.Select(r => r.Seat), Is.EquivalentTo(Enum.GetValues<PartyRole>()));
        foreach (var input in inputs)
        {
            Assert.That(input.TimeMs, Is.LessThan(84550 + 51800));
            Assert.That(input.TimeMs + CombatRoleResistance.Duration * 1000, Is.InRange(84550 + 53700, 84550 + 58300));
            var job = FruRecordedParty.JobFor(input.Seat);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(input, job), Is.True);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(input with { Target = 0 }, job), Is.False);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(input with { Action = input.Action == 7548 ? 7559u : 7548u }, job), Is.False);
            foreach (var alternate in CombatJobCatalog.Jobs.Where(j => j.Role == CombatJobCatalog.Find(job)!.Role))
                Assert.That(FruPartyCombat.AcceptsAlternateRecording(input, alternate.JobId), Is.True, alternate.Key);
        }
    }

    [Test]
    public void MedicaSurvivesSlideWithoutHoldingTheNextCast()
    {
        var plan = FruPartyProfile.Instance.Inputs(EdenPhase.Usurper);
        var heal = plan.Single(r => r.Action == 37010 && r.TimeMs == 59239);
        var retry = FruPartyCombat.SupportRetryMs(EdenPhase.Usurper, heal);
        Assert.That(retry, Is.EqualTo(4500));
        Assert.That(heal.TimeMs + retry, Is.GreaterThan(62941 + 200));
        var next = plan.First(r => r.Action == 37010 && r.TimeMs > heal.TimeMs);
        Assert.That(heal.TimeMs + retry + 2500, Is.LessThan(next.TimeMs));
        Assert.That(FruPartyCombat.SupportRetryMs(EdenPhase.Usurper, next), Is.EqualTo(2500));
        Assert.That(FruPartyCombat.SupportRetryMs(EdenPhase.Oracle, heal), Is.EqualTo(2500));
        Assert.That(FruPartyCombat.NeedsSettledCast(EdenPhase.Usurper, heal), Is.True);
    }

    [Test]
    public void LastLaserMedicaFitsBeforeDepartureAndLeavesEarlierGlareAvailable()
    {
        var plan = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle);
        var medica = plan.Single(r => r.Action == 37010 && r.TimeMs is > 50000 and < 56000);
        CombatJobModelAction glare = new("GLARE_III", 25859, true, 1.49f, 2.48f, 0, default, "spell");
        Assert.That(FruPartyCombat.FitsBeforeHealerAssignment(glare, medica, 50635, true), Is.True);
        // Field departure at 54.719. Allow the previous GCD and Thin Air to unlock.
        var start = Math.Max(medica.TimeMs, Math.Max(50635 + 2480, 52413 + 700));
        Assert.That(start + 1490, Is.LessThan(54719));
        Assert.That(medica.TimeMs + FruPartyCombat.SupportRetryMs(EdenPhase.Oracle, medica), Is.LessThan(59144));
    }

    [TestCase(76303)]
    [TestCase(126396)]
    public void JointRegroupShieldsWaitForDisplayedPosition(int at)
    {
        var recorded = FruPartyProfile.Instance.Inputs(EdenPhase.Both).Single(r => r.Seat == PartyRole.ShieldHealer && r.TimeMs == at);
        // JointInputs converts the first regroup's attack to Concitation.
        var shield = recorded with { Action = 37013, Target = 0 };
        Assert.That(FruPartyCombat.NeedsSettledCast(EdenPhase.Both, shield), Is.True);
        Assert.That(FruPartyCombat.NeedsSettledCast(EdenPhase.Both, shield with { TimeMs = 146626 }), Is.False);
        Assert.That(FruPartyCombat.NeedsSettledCast(EdenPhase.Oracle, shield), Is.False);
    }

    [TestCase(EdenPhase.Fatebreaker, 84871, 83090)]
    [TestCase(EdenPhase.Fatebreaker, 144272, 137124)]
    [TestCase(EdenPhase.Oracle, 14037, 10895)]
    public void PaidEdgeLeavesEnoughManaOnlyForOutstandingShield(EdenPhase phase, int at, int edge)
    {
        var plan = FruPartyProfile.Instance.Inputs(phase).ToList();
        var shield = plan.Single(r => r.Action == 7393 && r.TimeMs == at);
        var index = plan.IndexOf(shield);
        bool Hold(int time, int mp, int arts) => FruPartyCombat.ReserveShieldMana(phase, shield.Seat, time, mp, arts, [], plan, index);
        Assert.That(Hold(edge, 5999, 0), Is.True);
        Assert.That(Hold(edge, 6000, 0), Is.False);
        Assert.That(Hold(edge, 3000, 1), Is.False);
        Assert.That(Hold(at - 10001, 3000, 0), Is.False);
        Assert.That(FruPartyCombat.ReserveShieldMana(phase, shield.Seat, at, 3000, 0, [], plan, index + 1), Is.False);
        Assert.That(FruPartyCombat.ReserveShieldMana(phase, shield.Seat, at + 2500, 3000, 0, [shield], [], 0), Is.True);
        Assert.That(FruPartyCombat.ReserveShieldMana(phase, shield.Seat, at + 2501, 3000, 0, [shield], [], 0), Is.False);
        Assert.That(FruPartyCombat.ReserveShieldMana(phase, PartyRole.OffTank, edge, 3000, 0, [], plan, index), Is.False);
        Assert.That(FruPartyCombat.ReserveShieldMana(EdenPhase.Usurper, shield.Seat, edge, 3000, 0, [], plan, index), Is.False);
    }

    [Test]
    public void BlackHaloKeepsDarkMindThroughBothAutosAndSavesVigilForDarkestDance()
    {
        var tank = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle).Where(r => r.Seat == PartyRole.MainTank).ToArray();
        var shield = tank.Single(r => r.Action == 7393 && r.TimeMs is > 77000 and < 82500);
        var mind = tank.Single(r => r.Action == 3634);
        Assert.That((shield.Target, mind.Target), Is.EqualTo((-1, -1)));
        Assert.That(mind.TimeMs, Is.InRange(79000, 81500));
        Assert.That(mind.TimeMs + 10000, Is.GreaterThan(88570));
        Assert.That(tank.Single(r => r.Action == 36927).TimeMs, Is.InRange(123000, 130000));
        var recovery = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle)
            .Where(r => r.TimeMs is >= 83000 and < 85000 && r.Action is 3541 or 7434 or 3570);
        Assert.That(recovery.Select(r => (r.Action, r.Target)), Is.EquivalentTo(new[] { (3541u, -1), (7434u, -2), (3570u, -2) }));
    }

    [Test]
    public void ExpedientAfterRuinCoversSpiritTakerAndTheSoloDance()
    {
        var plan = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle).Where(r => r.Seat == PartyRole.ShieldHealer).ToArray();
        var expedient = plan.Single(r => r.Action == 25868);
        var previous = plan.Last(r => r.TimeMs < expedient.TimeMs);
        Assert.That(previous.Action, Is.EqualTo(17870));
        Assert.That(expedient.TimeMs - previous.TimeMs, Is.GreaterThanOrEqualTo(600));
        Assert.That(expedient.TimeMs + 120, Is.LessThan(112700));
        Assert.That(expedient.TimeMs + 19800, Is.GreaterThan(131865));
    }

    [Test]
    public void DarkestDanceUsesExistingSwiftcastBetweenPartyShieldAndMainTankAdlo()
    {
        var spells = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle).Where(r => r.Seat == PartyRole.ShieldHealer).ToArray();
        var swift = spells.Single(r => r.Action == 7561 && r.TimeMs > 120000);
        var previous = spells.Last(r => r.Action == 7561 && r.TimeMs < swift.TimeMs);
        Assert.That(swift.TimeMs - previous.TimeMs, Is.GreaterThanOrEqualTo(40000));
        Assert.That(spells.Last(r => r.TimeMs < swift.TimeMs).Action, Is.EqualTo(37013));
        var adlo = spells.First(r => r.TimeMs > swift.TimeMs);
        Assert.That((adlo.Action, adlo.Target, adlo.TimeMs), Is.EqualTo((185u, -1, 129769)));
        var inputs = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle);
        Assert.That(inputs.Where(r => r.TimeMs is >= 124800 and <= 130300 && r.Action is 7432 or 36927 or 25754 or 7382 or 7393)
            .Select(r => (r.Action, r.Target)), Is.EquivalentTo(new[] { (7432u, -1), (36927u, -1), (25754u, -1), (7382u, -1), (7393u, -1) }));
        Assert.That(swift.TimeMs, Is.GreaterThan(127401 + 1850));
        Assert.That(swift.TimeMs + 750 + 1150, Is.LessThan(131865));
    }

    [TestCase(EdenPhase.Oracle, 142800, 141963, 1.97f)]
    [TestCase(EdenPhase.Both, 78219, 77590, 1.72f)]
    public void AlternateCasterOnlyReservesAnUpcomingAssignedAddle(EdenPhase phase, int at, int start, float cast)
    {
        var plan = FruPartyProfile.Instance.Inputs(phase).ToList();
        var addle = plan.Single(r => r.Action == 7560 && r.TimeMs == at);
        var index = plan.IndexOf(addle);
        var until = FruPartyCombat.UntilAssignedAddle(phase, addle.Seat, start, plan, index);
        CombatJobModelAction attack = new("FIRE_IV", 3577, true, cast, 2.5f, 0, default, "spell");
        Assert.That(FruPartyCombat.CrowdsAddle(until, attack), Is.True);
        Assert.That(FruPartyCombat.CrowdsAddle(750, attack with { CastSeconds = 0 }), Is.False);
        Assert.That(FruPartyCombat.CrowdsAddle(749, attack with { CastSeconds = 0 }), Is.True);
        Assert.That(FruPartyCombat.CrowdsAddle((cast + .1f) * 1000, attack), Is.False);
        Assert.That(FruPartyCombat.UntilAssignedAddle(phase, addle.Seat, at, plan, index), Is.Zero);
        Assert.That(FruPartyCombat.UntilAssignedAddle(phase, addle.Seat, start, plan, index + 1), Is.Zero);
        Assert.That(FruPartyCombat.UntilAssignedAddle(phase, PartyRole.MainTank, start, plan, index), Is.Zero);
        Assert.That(FruPartyCombat.UntilAssignedAddle(EdenPhase.Pandora, addle.Seat, start, plan, index), Is.Zero);
        if (phase == EdenPhase.Oracle)
        {
            Assert.That(addle.TimeMs + 621, Is.LessThan(143777));
            Assert.That(addle.TimeMs + 621 + 15000, Is.GreaterThan(158050));
        }
    }

    [Test]
    public void SecondPolarizingReturnUsesTheSetupLilyWithoutMovingSwiftcastOrTheNextRapture()
    {
        var heals = FruPartyProfile.Instance.Inputs(EdenPhase.Pandora)
            .Where(r => r.Seat == PartyRole.RegenHealer && r.TimeMs is >= 183364 and <= 206974 &&
                r.Action is 124 or 16534 or 7561 or 37010).ToArray();
        Assert.That(heals.Select(r => (r.TimeMs, r.Action)), Is.EqualTo(new[]
        {
            (183364, 124u), (192586, 7561u), (193564, 37010u), (196505, 16534u), (206974, 16534u)
        }));
        Assert.That(heals[0].CastMs, Is.Positive);
        Assert.That(FruPartyCombat.NeedsSettledCast(EdenPhase.Pandora, heals[0]), Is.True);
        Assert.That(heals[3].CastMs, Is.Zero);
        Assert.That(heals[3].Target, Is.Zero);
    }
}
