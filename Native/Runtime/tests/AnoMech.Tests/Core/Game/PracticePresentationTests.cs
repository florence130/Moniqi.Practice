using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class PracticePresentationTests
{
    [Test]
    public void AllJobsResolveFiveDistinctArmorRowsWithoutWeapons()
    {
        var rows = new HashSet<uint>();
        foreach (var preset in AllJobPartyPresets.All)
        {
            var gear = PracticePresentation.Gear(preset.Member.ClassJob);
            foreach (var id in new[] { gear.Head, gear.Body, gear.Hands, gear.Legs, gear.Feet })
            {
                Assert.That(id, Is.Not.Zero);
                Assert.That(id, Is.Not.EqualTo(preset.Member.MainHand));
                Assert.That(id, Is.Not.EqualTo(preset.Member.OffHand));
                Assert.That(rows.Add(id), Is.True);
            }
        }
        Assert.That(rows.Count, Is.EqualTo(105));
        Assert.Throws<InvalidOperationException>(() => PracticePresentation.Gear(0));
    }

    [Test]
    public void RestoreLeavesNewEquipmentAndDyesAlone()
    {
        Assert.That(PracticeOutfit.ShouldRestore(0x1234, 0x1234), Is.True);
        Assert.That(PracticeOutfit.ShouldRestore(0x1235, 0x1234), Is.False);
        Assert.That(PracticeOutfit.ShouldRestore(0x100001234UL, 0x1234), Is.False);
    }

    [Test]
    public void AliasFitsBothThePlateAndTheTerminatedRosterField()
    {
        var limit = new string('名', 10) + "1";
        Assert.That(PracticePresentation.NormalizeAlias("  " + limit + " "), Is.EqualTo(limit));
        Assert.That(PracticePresentation.NormalizeAlias(null), Is.EqualTo("冒险者"));
        Assert.Throws<ArgumentException>(() => PracticePresentation.NormalizeAlias(limit + "2"));
        Assert.Throws<ArgumentException>(() => PracticePresentation.NormalizeAlias("A\0B"));
    }
}
