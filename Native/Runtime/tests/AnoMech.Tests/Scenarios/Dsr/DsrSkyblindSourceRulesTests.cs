using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;

public sealed class DsrSkyblindSourceRulesTests
{
    private static DsrEncounter Create(bool source=true)
    {
        var e=new DsrEncounter(7,sourcePureHeart:source){ProtectedPractice=true,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);
        foreach(var p in e.Party)p.Position=new Vec2(30,30);
        e.Party[0].Position=new(-9,4);e.Party[1].Position=new(-9,-4);return e;
    }
    private static void Until(DsrEncounter e,float at,float dt=.05f,bool token=true)
    {
        while(e.Time<at&&!e.Paused)
        {
            foreach(var m in e.SourceSkyblindMarks)e.ObserveSourceSkyblind(m,token,e.Time+dt>=m.ExpiresAt);
            e.Advance(dt);
        }
    }
    [Test]
    public void DevelopmentBrightwingDoesNotFreezeAPuddleAtTheOriginalHitBeforeItsFiveSecondStatus()
    {
        var e=new DsrEncounter(7,sourcePureHeart:true){ProtectedPractice=true,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P1PureHeart);e.SetPaused(false);
        foreach(var p in e.Party)p.Position=new Vec2(30,30);
        e.Party[0].Position=new(-9,4);e.Party[1].Position=new(-9,-4);
        while(e.Time<19.55f)e.Advance(.05f);
        Assert.That(e.Cues.Count(c=>c.ActionId==25369&&c.Kind=="Resolve"),Is.EqualTo(2));
        Assert.That(e.Hazards.Where(h=>h.ActionId==25370),Is.Empty);
    }
    [TestCase(.05f)] [TestCase(.7f)] [TestCase(2.5f)]
    public void ExpirationUsesTheMovingPlayersDropPositionAndTheOriginalFullGroundWindow(float dt)
    {
        var e=Create();Until(e,20,dt);var marks=e.SourceSkyblindMarks.Where(m=>m.AppliedAt<20).ToArray();
        Assert.That(marks,Has.Length.EqualTo(2));e.Party[0].Position=new(-13,8);e.Party[1].Position=new(-13,-8);
        Until(e,25.5f,dt);
        foreach(var m in marks)
        {
            Assert.That(m.Puddle,Is.Not.Null);Assert.That(m.Puddle!.Origin,Is.EqualTo(e.Party[m.Slot].Position));
            Assert.That(m.Puddle.Resolve,Is.EqualTo(m.AppliedAt+7.98f).Within(.001));
            Assert.That(m.Puddle.Start,Is.EqualTo(m.AppliedAt+5.48f).Within(.001));
        }
        Until(e,28,dt);Assert.That(marks.All(m=>m.Puddle!.Resolved),Is.True);
    }
    [Test]
    public void AnUnconfirmedOrRemovedTokenCannotCreateAGroundHazardAndDuplicateLossCannotRecreateIt()
    {
        var e=Create();Until(e,20);var marks=e.SourceSkyblindMarks.ToArray();
        foreach(var m in marks)e.ObserveSourceSkyblind(m,false,false);
        Until(e,28);Assert.That(marks.All(m=>m.Puddle==null&&m.Cancelled),Is.True);
        foreach(var m in marks)e.ObserveSourceSkyblind(m,true,true);
        Until(e,29);Assert.That(marks.All(m=>m.Puddle==null),Is.True);
    }
    [Test]
    public void LegacyKeepsItsImmediatePositionAndTwoPointFiveSecondPuddle()
    {
        var e=Create(false);Until(e,19.55f);
        Assert.That(e.SourceSkyblindMarks,Is.Empty);
        Assert.That(e.Hazards.Where(h=>h.ActionId==25370).All(h=>Math.Abs(h.Resolve-22)<.001),Is.True);
        Until(e,42);Assert.That(e.PhaseComplete,Is.True);Assert.That(e.Time,Is.EqualTo(41.6f).Within(.05));
    }
    [Test]
    public void DevelopmentKeepsDisappearButWaitsForTheSourceMapAnchorSoTheLastTwoPuddlesResolveInP1()
    {
        var e=Create();Until(e,41.7f);Assert.That(e.PhaseComplete,Is.False);
        Assert.That(e.Cues.Any(c=>c.Kind=="Untargetable"&&Math.Abs(c.At-41.6f)<.05),Is.True);
        var tail=e.SourceSkyblindMarks.Where(m=>m.AppliedAt>34).ToArray();Assert.That(tail,Has.Length.EqualTo(2));
        Until(e,42.6f);Assert.That(tail.All(m=>m.Puddle is{Resolved:true}),Is.True);Assert.That(e.Phase,Is.EqualTo(Phase.P1PureHeart));
        Until(e,43);Assert.That(e.PhaseComplete,Is.True);Assert.That(e.Time,Is.EqualTo(42.77f).Within(.05));
        e.ContinuePhasePreservingParty();Assert.That(e.Phase,Is.EqualTo(Phase.P2Thordan));Assert.That(e.SourceSkyblindMarks,Is.Empty);
    }
}
