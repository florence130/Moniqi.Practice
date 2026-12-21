using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruIceStormSteeringTests
{
    [TestCase("DRAGONFIRE_DIVE", 35.2, true)]
    [TestCase("STARDIVER", 38.4, true)]
    [TestCase("HIGH_JUMP", 35.2, false)]
    [TestCase("STARDIVER", 47.3, false)]
    public void SettledBaitsCannotDiveBackToTheCrystal(string key, double time, bool hold)
    {
        Assert.That(FruPartyCombat.HoldIceDive(EdenPhase.Ice, time, key), Is.EqualTo(hold));
        Assert.That(FruPartyCombat.HoldIceDive(EdenPhase.Usurper, time, key), Is.False);
    }

    [TestCase(PartyRole.MainTank, 0, -15)]
    [TestCase(PartyRole.OffTank, 15, 0)]
    [TestCase(PartyRole.MeleeDpsA, -15, 0)]
    [TestCase(PartyRole.MeleeDpsB, 0, 15)]
    public void BothBaitsStayInMeleeAndClearStormWithClientDrift(PartyRole role, int x, int z)
    {
        var crystal = new Vector3(x, 0, z);
        var first = FruIceSequence.SteeredLightSpot(role, false);
        var second = FruIceSequence.SteeredLightSpot(role, true);
        var drift = Vector3.Normalize(second - first) * .4f;
        Assert.That(Vector3.Distance(first + drift, second - drift), Is.GreaterThan(7f));
        foreach (var point in new[] { first, second })
            Assert.That(Vector3.Distance(point, crystal) + .4f, Is.LessThan(3f + 1.5f));
    }

    [TestCase(3.5f)]
    [TestCase(3.4f)]
    public void WestBaitClearsRecordedReaperStormCenters(float z)
    {
        var center = new Vector3(-16f, 0, z);
        var destination = FruIceSequence.SteeredLightSpot(PartyRole.MeleeDpsA, false);
        Assert.That(Vector3.Distance(center, destination) - .4f, Is.GreaterThan(7f));
    }
}
