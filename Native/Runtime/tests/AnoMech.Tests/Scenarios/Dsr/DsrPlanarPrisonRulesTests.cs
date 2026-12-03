using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;

public sealed class DsrPlanarPrisonRulesTests
{
    [Test]
    public void DevelopmentSeparatesTheRealPrisonCentreAndTheOriginalCharibertSpot()
    {
        var e=new DsrEncounter(9,sourcePureHeart:true);e.SelectPhase(Phase.P1PureHeart);
        Assert.That(e.FindActor("SerCharibert")!.Position,Is.EqualTo(new Vec2(-11,5)));
    }
    [Test]
    public void TheActualCharibertOriginChangesNearestSelectionWithoutChangingTheOriginalWingDimensionsOrClocks()
    {
        var legacy=Create(false);var source=Create(true);
        while(source.Time<19.6f){legacy.Advance(.05f);source.Advance(.05f);}
        var old=legacy.Hazards.Where(h=>h.ActionId==25369).ToArray();var current=source.Hazards.Where(h=>h.ActionId==25369).ToArray();
        Assert.That(old,Has.Length.EqualTo(2));Assert.That(current,Has.Length.EqualTo(2));
        Assert.That(old[0].Origin,Is.EqualTo(new Vec2(-11,0)));Assert.That(current[0].Origin,Is.EqualTo(new Vec2(-11,5)));
        Assert.That(old[0].TargetSlot,Is.EqualTo(6));Assert.That(current[0].TargetSlot,Is.EqualTo(7));
        Assert.That(current.Select(h=>(h.Start,h.Resolve,h.Radius,h.HalfAngle)),Is.EqualTo(old.Select(h=>(h.Start,h.Resolve,h.Radius,h.HalfAngle))));
    }
    [Test]
    public void CnRectangleRetainsFullLengthBeyondTheHeroWithExactEdgesAndNoDeadOccupant()
    {
        var e=Create(true);while(e.Time<13.4f)e.Advance(.05f);
        var points=new[]{new Vec2(1,0),new Vec2(0,5),new Vec2(22,-5),new Vec2(-.01f,0),new Vec2(22.01f,0),new Vec2(10,5.01f),new Vec2(10,0),new Vec2(2,0)};
        for(int i=0;i<8;i++)e.Party[i].Position=points[i];e.Party[6].Alive=false;
        while(e.Time<13.6f)e.Advance(.05f);
        var cue=e.Cues.Single(c=>e.IsPrisonCue(c)&&c.Kind=="PrisonSpearRelease");
        Assert.That(cue.Position,Is.EqualTo(new Vec2(22,0)));Assert.That(cue.ResolvedHitSlots,Is.EqualTo(new[]{0,1,2,7}));
        e.Party[0].Position=new(-10,0);Assert.That(cue.ResolvedHitSlots,Is.EqualTo(new[]{0,1,2,7}));
    }
    private static DsrEncounter Create(bool enabled)
    {
        var e=new DsrEncounter(19,sourcePureHeart:enabled){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);return e;
    }
    [Test]
    public void AnActualPrisonEscapeIsARecordedMechanicFailureInsteadOfBeingAcceptedInsideTheLargeHall()
    {
        var e=new DsrEncounter(9,sourcePureHeart:true){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);
        foreach(var p in e.Party)p.Position=new Vec2(-11,0);
        e.Party[0].Position=new Vec2(-1.9f,0);
        while(e.Time<6)e.Advance(.05f);
        Assert.That(e.Failures.Any(f=>f.Slot==0&&f.Reason.Contains("牢狱")),Is.True);
    }
    [TestCase(false)] [TestCase(true)]
    public void StrictEscapeFailsAndProtectedEscapeRecordsWithoutKillingOrPausing(bool protection)
    {
        var e=new DsrEncounter(9,sourcePureHeart:true){ProtectedPractice=protection,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);foreach(var p in e.Party)p.Position=new(-11,0);
        e.Party[0].Position=new(-1.99f,0);
        while(e.Time<6&&!e.Paused)e.Advance(.05f);
        Assert.That(e.Failures.Count(f=>f.Slot==0&&f.Reason.Contains("牢狱")),Is.EqualTo(1));
        Assert.That(e.Party[0].Alive,Is.EqualTo(protection));Assert.That(e.Paused,Is.EqualTo(!protection));
    }
    [Test]
    public void RadiusBoundaryAndReleaseAreExplicitAndLegacyHasNoNewPrisonConstraint()
    {
        foreach(bool enabled in new[]{false,true})
        {
            var e=new DsrEncounter(9,sourcePureHeart:enabled){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
            e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);foreach(var p in e.Party)p.Position=new(-11,0);
            e.Party[0].Position=new(-2,0);while(e.Time<6)e.Advance(.05f);
            Assert.That(e.Failures.Any(f=>f.Reason.Contains("牢狱")),Is.False);
            e.Party[0].Position=new(-1.9f,0);while(e.Time<6.2f)e.Advance(.05f);
            Assert.That(e.Failures.Any(f=>f.Reason.Contains("牢狱")),Is.EqualTo(enabled));
            e.Party[0].Position=new(-11,0);while(e.Time<36.6f)e.Advance(.05f);
            var count=e.Failures.Count(f=>f.Reason.Contains("牢狱"));e.Party[0].Position=new(0,10);
            while(e.Time<38)e.Advance(.05f);Assert.That(e.Failures.Count(f=>f.Reason.Contains("牢狱")),Is.EqualTo(count));
        }
    }
    [TestCase(.05f)] [TestCase(.7f)] [TestCase(2.5f)]
    public void OriginalCueSequenceIsChronologicalOnceAndAJumpCannotRetainItsOwnership(float dt)
    {
        var e=new DsrEncounter(9,sourcePureHeart:true){ProtectedPractice=true,TrainingAssist=false};e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);
        while(e.Time<38)e.Advance(dt);
        var cues=e.Cues.Where(e.IsPrisonCue).ToArray();Assert.That(cues,Has.Length.EqualTo(6));
        Assert.That(cues.Select(c=>c.ReleaseAt),Is.Ordered);Assert.That(cues.Select(c=>c.Kind).Distinct().Count(),Is.EqualTo(6));
        e.SelectPhase(Phase.P4Rescue);Assert.That(e.PlanarPrison,Is.Null);Assert.That(cues.Any(e.IsPrisonCue),Is.False);
    }
}
