using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPersistentGroundTests
{
    [Test]
    public void CleanseWaitsForEnableAndOnePoolOnlyCuresOneLivingDoom()
    {
        var encounter = new DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Phase.P5Thordan); encounter.SetPaused(false);
        encounter.ObserveStatus(0,2976,1,30); encounter.ObserveStatus(1,2976,1,30);
        encounter.Party[0].Position = encounter.Party[1].Position = new(10,0);
        var pool = new Hazard { ActionId = 27542, Label = "净化池", Shape = Shape.Circle,
            Origin = new(10,0), Radius = 4, Resolve = 1, ReadyAt = 2, PersistentUntil = 5 };
        encounter.Hazards.Add(pool);
        encounter.Advance(1.5f);
        Assert.That(encounter.Party[0].Doom && encounter.Party[1].Doom, Is.True);
        encounter.Advance(.6f);
        Assert.That(encounter.Party[0].Doom, Is.False);
        Assert.That(encounter.Party[0].StatusStacks.ContainsKey(2976), Is.False);
        Assert.That(encounter.Party[1].Doom, Is.True);
        Assert.That(pool.Consumed, Is.True);
        encounter.Advance(.2f);
        Assert.That(encounter.Party[1].Doom, Is.True);
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("净化池")), Is.False);
    }

    [Test]
    public void ProductionPoolsSnapshotTheFourNonDoomedPlayersAndKeepTheirTenSecondCast()
    {
        var encounter = new DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Phase.P5Thordan); encounter.SetPaused(false);
        while(encounter.Time < 120) encounter.Advance(.1f);
        var expected = encounter.Party.Where(member => !member.Doom).Select(member =>
        {
            member.Position = new Vec2(member.Slot*2-7, member.Slot-4); return member.Position;
        }).ToArray();
        while(encounter.Time < 122) encounter.Advance(.05f);
        var pools = encounter.Hazards.Where(hazard => hazard.Label == "净化池").ToArray();
        Assert.That(pools, Has.Length.EqualTo(4));
        Assert.That(pools.All(pool => expected.Any(point => Vec2.Distance(point,pool.Origin) < .001)), Is.True);
        Assert.That(pools.All(pool => Math.Abs(pool.Resolve-131.8f) < .001 && pool.ReadyAt > pool.Resolve && !pool.Consumed), Is.True);
        var retained = pools[0].Origin;
        foreach(var member in encounter.Party) member.Position = new(0,0);
        encounter.Advance(.1f);
        Assert.That(Vec2.Distance(pools[0].Origin,retained), Is.Zero);
    }

    [Test]
    public void LiquidHeavenPersistsAndOnlyPunishesContactWhileEnabled()
    {
        var encounter = new DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Phase.P5Thordan); encounter.SetPaused(false);
        for(var frame = 0; frame < 1100 && !encounter.Hazards.Any(hazard => hazard.ActionId == 27537); frame++) encounter.Advance(.1f);
        var puddle = encounter.Hazards.First(hazard => hazard.ActionId == 27537);
        Assert.That(puddle.PersistentFrom, Is.EqualTo(puddle.Resolve + 1.5f).Within(.001));
        Assert.That(puddle.PersistentUntil, Is.EqualTo(puddle.Resolve + 10.8f).Within(.001));
        encounter.Hazards.RemoveAll(hazard => !ReferenceEquals(hazard, puddle));
        foreach(var member in encounter.Party) member.Position = new(40,40);
        while(encounter.Time < puddle.Resolve + .2f) encounter.Advance(.05f);
        encounter.Failures.Clear(); encounter.Party[0].Position = puddle.Origin;
        encounter.Advance(.1f);
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("液态天狱：进入残留危险区")), Is.False);
        while(encounter.Time < puddle.PersistentFrom + .1f) encounter.Advance(.05f);
        Assert.That(encounter.Failures.Any(failure => failure.Slot == 0 && failure.Reason.Contains("液态天狱：进入残留危险区")), Is.True);
        encounter.Failures.Clear(); encounter.Party[0].Position = new(40,40);
        encounter.Advance(.1f);
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("液态天狱：进入残留危险区")), Is.False);
        while(encounter.Time < puddle.PersistentUntil + .1f) encounter.Advance(.1f);
        Assert.That(encounter.Hazards.Contains(puddle), Is.False);
    }
}
