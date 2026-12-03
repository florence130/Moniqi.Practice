using AnoMech.Control;
using AnoMech.Core.Game.Party;
using Newtonsoft.Json.Linq;

namespace AnoMech.Tests;

public sealed class PracticePresentationTests
{
    [Test]
    public void AllJobsUseLocalLalafellDesignsAndLeaveTheRestoreSnapshotIntact()
    {
        var custom = new JObject();
        foreach (var key in new[]{"Race","Clan","Gender","Face","Hairstyle","BodyType"}) custom[key] = new JObject { ["Value"] = 99 };
        var gear = new JObject();
        foreach (var key in new[]{"Head","Body","Hands","Legs","Feet","MainHand","OffHand"}) gear[key] = new JObject { ["ItemId"] = 9 };
        var original = new JObject { ["Customize"] = custom, ["Equipment"] = gear };
        var baseline = original.DeepClone();
        var bodies = new HashSet<uint>();
        foreach (var p in AllJobPartyPresets.All)
        {
            var look = PracticePresentation.BuildOutfit(original,p.Member.ClassJob);
            Assert.That((int)look["Customize"]!["Race"]!["Value"]!, Is.EqualTo(3));
            Assert.That((uint)look["Equipment"]!["MainHand"]!["ItemId"]!, Is.EqualTo(p.Member.MainHand));
            bodies.Add((uint)look["Equipment"]!["Body"]!["ItemId"]!);
        }
        Assert.That(bodies.Count, Is.EqualTo(21));
        Assert.That(JToken.DeepEquals(original,baseline), Is.True);
        Assert.Throws<InvalidOperationException>(() => PracticePresentation.BuildOutfit(new JObject(),34));
    }
}
