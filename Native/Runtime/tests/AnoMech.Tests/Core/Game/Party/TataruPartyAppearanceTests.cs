using System.Text;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class TataruPartyAppearanceTests
{
    [TestCase(19, 70, 17743)]
    [TestCase(19, 80, 25237)]
    [TestCase(19, 90, 33948)]
    [TestCase(19, 100, 42592)]
    [TestCase(32, 50, 9631)]
    [TestCase(37, 70, 25312)]
    [TestCase(40, 80, 34033)]
    [TestCase(41, 90, 42687)]
    [TestCase(42, 90, 42692)]
    public void UsesExactOrNextArtifactTier(int job, int level, int body)
    {
        var member = AllJobPartyPresets.All.Single(p => p.Member.ClassJob == job).Member with { EncounterMaximumHealth = 54321 };
        var dressed = TataruPartyAppearance.Dress(member, (byte)level);
        Assert.That(dressed.Body, Is.EqualTo(body));
        Assert.That(dressed.EncounterMaximumHealth, Is.EqualTo(member.EncounterMaximumHealth));
        Assert.That(dressed.MainHand, Is.EqualTo(member.MainHand));
        Assert.That(dressed.OffHand, Is.EqualTo(member.OffHand));
        Assert.That(dressed.UseTataruAppearance, Is.True);
    }

    [Test]
    public void AllStandardJobsHaveDistinctPacketSafeNamesAndFiveArmorPieces()
    {
        var members = AllJobPartyPresets.All.Select(p => p.Member).ToArray();
        Assert.That(members.Select(p => p.Name).Distinct().Count(), Is.EqualTo(21));
        foreach (var member in members)
        {
            Assert.That(member.Name, Does.Not.EndWith("塔塔露"));
            Assert.That(Encoding.UTF8.GetByteCount(member.Name), Is.LessThan(32));
            foreach (byte level in new byte[] { 50, 60, 70, 80, 90, 100 })
            {
                var dressed = TataruPartyAppearance.Dress(member, level);
                Assert.That(new[] { dressed.Head, dressed.Body, dressed.Hands, dressed.Legs, dressed.Feet }, Is.All.GreaterThan(0));
            }
        }
        var remote = new NetworkSeat("旅人", 19).Dress(members[0]);
        Assert.That(remote.Name, Is.EqualTo("旅人"));
        Assert.That(remote.UseTataruAppearance, Is.False);
    }

    [Test]
    public void TataruUsesTheResidentAppearance()
        => Assert.That(Convert.ToHexString(BattleCharas.TataruCustomize), Is.EqualTo("0301011906030401B174730000000074020201802932013204B9"));
}
