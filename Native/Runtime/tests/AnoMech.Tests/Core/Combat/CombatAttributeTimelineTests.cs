using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public class CombatAttributeTimelineTests
{
    [Test]
    public void BoundaryUsesNewFrameButEarlierHitsRemainImmutable()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var request=CombatAttributeProfileTests.Request() with{Food=new(food.ItemId,true)};
        var changes=new List<CombatAttributeChange>{new(.1,null)};
        var timeline=new CombatAttributeTimeline(request,changes,new(39727,true));changes.Clear();
        Assert.That(timeline.At(.099999).Revision,Is.Zero);Assert.That(timeline.At(.1).Revision,Is.EqualTo(1));
        Assert.That(timeline.At(100).Attributes.Food,Is.Null);Assert.That(timeline.At(0).Attributes.Food,Is.Not.Null);
        Assert.That(timeline.At(100).Medicine!.Baseline,Is.EqualTo(timeline.At(100).Attributes));
        Assert.That(timeline.At(0).Attributes.HitAttributes.CriticalHit,Is.GreaterThan(timeline.At(.1).Attributes.HitAttributes.CriticalHit));
    }
    [Test]
    public void RejectsMixedBaselinesAndInvalidTimelineIdentities()
    {
        var request=CombatAttributeProfileTests.Request();
        foreach(var changes in new CombatAttributeChange[][]{[new(0,null)],[new(double.NaN,null)],[new(2,null),new(1,null)],[new(1,null),new(1,null)]})
            Assert.Throws<InvalidOperationException>(()=>new CombatAttributeTimeline(request,changes));
        Assert.Throws<InvalidOperationException>(()=>new CombatAttributeTimeline(request with{Medicine=new(39727,true)},[]));
        var timeline=new CombatAttributeTimeline(request,[]);var p=timeline.At(0).Attributes;
        Assert.Throws<InvalidOperationException>(()=>timeline.At(double.NaN));
        Assert.Throws<InvalidOperationException>(()=>timeline.Validate(p.Numeric with{MainStat=p.Numeric.MainStat+1},p.HitAttributes));
        Assert.Throws<InvalidOperationException>(()=>timeline.Validate(p.Numeric,p.HitAttributes with{CriticalHit=9999}));
    }
}
