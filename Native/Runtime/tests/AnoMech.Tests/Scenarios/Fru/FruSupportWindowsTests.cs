using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruSupportWindowsTests
{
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
    public void DarkestDanceUsesExistingSwiftcastBetweenPartyShieldAndOffTankAdlo()
    {
        var spells = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle).Where(r => r.Seat == PartyRole.ShieldHealer).ToArray();
        var swift = spells.Single(r => r.Action == 7561 && r.TimeMs > 120000);
        var previous = spells.Last(r => r.Action == 7561 && r.TimeMs < swift.TimeMs);
        Assert.That(swift.TimeMs - previous.TimeMs, Is.GreaterThanOrEqualTo(40000));
        Assert.That(spells.Last(r => r.TimeMs < swift.TimeMs).Action, Is.EqualTo(37013));
        var adlo = spells.First(r => r.TimeMs > swift.TimeMs);
        Assert.That((adlo.Action, adlo.Target, adlo.TimeMs), Is.EqualTo((185u, -2, 129769)));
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
