using AnoMech.Core.Game;

namespace AnoMech.Tests;

public sealed class PracticeDamageMeterTests
{
    [Test]
    public void MechanicChangesKeepPhaseTotalsAndLimitBreakIsSeparate()
    {
        var events = new SimEvents();
        events.SetDamageContext("first mechanic", "P6");
        events.Meter.Add(4, 34, true, false, 100, 9);
        events.SetDamageContext("second mechanic", "P6");
        events.Meter.Add(4, 34, true, false, 50, 11);
        events.Meter.Add(4, 34, true, true, 400, 12);
        var before = events.Meter.Capture(13);
        Assert.That(before.seconds, Is.EqualTo(4));
        Assert.That(before.rows.Select(r => (r.role, r.damage)), Is.EqualTo(new[] { (8,400L), (4,150L) }));
        before.rows[1].damage = 7;
        events.Meter.Finish();
        events.Meter.Add(4,34,true,false,500,20);
        var final = events.Meter.Capture(200);
        Assert.That(final.seconds, Is.EqualTo(3));
        Assert.That(final.rows[1].damage, Is.EqualTo(150));
        events.SetDamageContext("opening", "P7");
        Assert.That(events.Meter.Capture(100).rows[1].damage, Is.EqualTo(150));
        Assert.That(events.Meter.Capture(100).finished, Is.True);
    }

    [Test]
    public void ActKeepsThePullClockThroughDowntimeWithoutChangingMechanicTargeting()
    {
        var meter = new PracticeDamageMeter();
        meter.BeginPhase("P4");
        meter.Add(5,22,true,false,500,10);
        meter.Add(5,22,true,true,400,12);
        meter.BeginPhase("P5");
        Assert.That(meter.DamageForSeat(5), Is.Zero);
        meter.Add(5,22,true,false,100,82);
        Assert.That(meter.DamageForSeat(5), Is.EqualTo(100));
        var live = meter.Capture(90);
        Assert.That(live.phase, Is.EqualTo("P5"));
        Assert.That(live.seconds, Is.EqualTo(80));
        Assert.That(live.rows.Select(r => (r.role, r.damage)), Is.EqualTo(new[] { (5,600L), (8,400L) }));
        meter.Reset();
        Assert.That(meter.Capture(0).rows, Is.Empty);
        Assert.That(meter.DamageForSeat(5), Is.Zero);
    }

    [Test]
    public void RestartAndZeroDamageDoNotInheritThePreviousClock()
    {
        var meter = new PracticeDamageMeter();
        meter.Add(2,24,false,false,100,30);
        meter.Reset();
        meter.Add(2,24,false,false,0,1);
        Assert.That(meter.Capture(10).seconds, Is.Zero);
        meter.Add(2,24,false,false,25,11);
        Assert.That(meter.Capture(12).seconds, Is.EqualTo(1));
        Assert.That(meter.Capture(12).rows.Single().damage, Is.EqualTo(25));
    }
}
