using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruSupportImpactTests
{
    [Test]
    public void FallOfFaithWeavesVeilBeforeHolySpiritAndTheFirstFireStack()
    {
        var tank = FruPartyProfile.Instance.Inputs(EdenPhase.Fatebreaker).Where(r => r.Seat == PartyRole.OffTank).ToArray();
        var veils = tank.Where(r => r.Action == 3540).ToArray();
        Assert.That(veils, Has.Length.EqualTo(2));
        var veil = veils[1];
        Assert.That(veil.Target, Is.Zero);
        Assert.That(veil.TimeMs - veils[0].TimeMs, Is.GreaterThanOrEqualTo(90000));
        var honor = tank.Single(r => r.Action == 36922 && r.TimeMs == 107422);
        var spirit = tank.Single(r => r.Action == 7384 && r.TimeMs == 109030);
        Assert.That(veil.TimeMs, Is.GreaterThanOrEqualTo(honor.TimeMs + 750));
        Assert.That(veil.TimeMs + 750, Is.LessThanOrEqualTo(spirit.TimeMs));
        Assert.That(veil.TimeMs + 1100, Is.LessThan(109691));
    }

    [Test]
    public void TowerBenisonUsesTheReturningChargeBeforeGlareAndKeepsBothDpsShields()
    {
        var mage = FruPartyProfile.Instance.Inputs(EdenPhase.Fatebreaker).Where(r => r.Seat == PartyRole.RegenHealer).ToArray();
        var shields = mage.Where(r => r.Action == 7432 && r.TimeMs >= 100000).ToArray();
        Assert.That(shields.Select(r => r.Target), Is.EqualTo(new[] { -8, -7, -3 }));
        var self = shields[2];
        Assert.That(self.TimeMs, Is.GreaterThanOrEqualTo(shields[0].TimeMs + 30000));
        Assert.That(self.TimeMs, Is.LessThan(mage.Single(r => r.Action == 25859 && r.TimeMs == 143111).TimeMs));
        // Even a full retry window must close before the two-person tower snapshots.
        Assert.That(self.TimeMs + FruPartyCombat.SupportRetryMs(EdenPhase.Fatebreaker, self), Is.LessThan(146216));
        Assert.That(self.TimeMs + 15000, Is.GreaterThan(146216));
    }

    [Test]
    public void CrystallizeRaptureWaitsForRegroupAndLeavesRoomForRegenBeforeQuietus()
    {
        var mage = FruPartyProfile.Instance.Inputs(EdenPhase.Both).Where(r => r.Seat == PartyRole.RegenHealer).ToArray();
        var heal = mage.Single(r => r.Action == 16534 && r.TimeMs is > 110000 and < 130000);
        Assert.That((heal.Target, heal.CastMs), Is.EqualTo((0, 0)));
        const int crystallize = 84550;
        Assert.That(heal.TimeMs, Is.InRange(crystallize + 38100, crystallize + 38900));
        var regen = mage.Single(r => r.Action == 137 && r.Target == -4 && r.TimeMs == 125105);
        var medica = mage.Single(r => r.Action == 37010 && r.TimeMs == 127647);
        var regenStart = Math.Max(heal.TimeMs + 2500, regen.TimeMs);
        Assert.That(regenStart, Is.LessThan(crystallize + 42900));
        Assert.That(regenStart + 2500, Is.LessThan(medica.TimeMs + FruPartyCombat.SupportRetryMs(EdenPhase.Both, medica)));
    }

    [Test]
    public void TemperanceReturnsAfterItsRealRecastAndCoversSecondPulseThroughAfah()
    {
        var mage = FruPartyProfile.Instance.Inputs(EdenPhase.Both).Where(r => r.Seat == PartyRole.RegenHealer).ToArray();
        var wings = mage.Where(r => r.Action == CombatDsrTemperanceRules.Action).ToArray();
        Assert.That(wings, Has.Length.EqualTo(2));
        Assert.That(wings[1].TimeMs - wings[0].TimeMs, Is.GreaterThanOrEqualTo(120000));
        var weaves = mage.Where(r => r.TimeMs is >= 151935 and < 156253 && r.Action is 16536 or 3571 or 7430);
        Assert.That(weaves.Select(r => (r.TimeMs, r.Action, r.Target)), Is.EqualTo(new[]
        {
            (153179, 16536u, -3), (153935, 3571u, 0), (155316, 7430u, -3)
        }));
        var applied = wings[1].TimeMs + 620;
        Assert.That(applied, Is.LessThan(154603));
        Assert.That(applied + CombatDsrTemperanceRules.ProviderDuration * 1000, Is.GreaterThan(163358));
        Assert.That(mage.Single(r => r.Action == 37011 && r.TimeMs > 150000).TimeMs, Is.InRange(applied, 163358));
    }
}
