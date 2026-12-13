using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruIceStormSteeringTests
{
    [TestCase(PartyRole.MainTank, 15, 0)]
    [TestCase(PartyRole.OffTank, 0, -15)]
    [TestCase(PartyRole.MeleeDpsA, 0, 15)]
    [TestCase(PartyRole.MeleeDpsB, -15, 0)]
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
        var destination = FruIceSequence.SteeredLightSpot(PartyRole.MeleeDpsB, true);
        Assert.That(Vector3.Distance(center, destination) - .4f, Is.GreaterThan(7f));
    }
}
