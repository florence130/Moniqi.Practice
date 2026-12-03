using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPureHeartSpearRulesTests
{
    [TestCase(.025f)] [TestCase(.7f)] [TestCase(2.5f)]
    public void SevenOriginalRelativeClocksDoNotChangeExistingPureHeartOrBrightwingAnchors(float dt)
    {
        var e=Create(true);var plan=e.PureHeartSpear!;
        Assert.That(plan.BornAt,Is.EqualTo(13.56f).Within(.001));Assert.That(plan.FirstPulse,Is.EqualTo(15.37f).Within(.001));
        Assert.That(plan.Interval,Is.EqualTo(1.07f));Assert.That(plan.Count,Is.EqualTo(7));Assert.That(plan.RetireAt,Is.EqualTo(41.6f));
        while(e.Time<23)e.Advance(dt);var cues=e.Cues.Where(e.IsPureHeartSpearCue).ToArray();Assert.That(cues,Has.Length.EqualTo(7));
        Assert.That(cues.Select(c=>c.ReleaseAt),Is.EqualTo(Enumerable.Range(0,7).Select(i=>plan.FirstPulse+i*1.07f)));
        Assert.That(cues.All(c=>c.ActionId==25315&&c.Kind=="Raidwide"&&c.SourceActorOID==0x2E22&&c.At>=c.ReleaseAt&&c.At-c.ReleaseAt<.026),Is.True);
        Assert.That(e.Timeline.Where(t=>t.Component=="PureOfHeartBrightwing").Select(t=>t.At),Is.EqualTo(new[]{19.5f,24.5f,29.5f,34.5f}));
        Assert.That(e.Timeline.Single(t=>t.ActionId==25316&&t.Kind=="CastStart").At,Is.EqualTo(4.1f));
        Assert.That(e.Timeline.Single(t=>t.Kind=="CastEnd"&&t.Name=="Raidwide").At,Is.EqualTo(39.5f));
    }
    [Test]
    public void EveryPulseIndependentlyFreezesLivingFlatCircleOccupantsIncludingTheExactBoundary()
    {
        var e=Create(true);e.SetPlayerPosition(0,new Vec2(43,0));e.SetPlayerPosition(1,new Vec2(43.01f,0));e.SetPlayerPosition(2,new Vec2(3,40));
        e.Party[3].Alive=false;while(e.Time<15.5f)e.Advance(.05f);
        var first=e.Cues.Single(e.IsPureHeartSpearCue);Assert.That(first.ResolvedHitSlots,Does.Contain(0));Assert.That(first.ResolvedHitSlots,Does.Contain(2));
        Assert.That(first.ResolvedHitSlots,Does.Not.Contain(1));Assert.That(first.ResolvedHitSlots,Does.Not.Contain(3));
        var saved=first.ResolvedHitSlots.ToArray();e.Party[0].Alive=false;e.SetPlayerPosition(1,new Vec2(3,0));
        while(e.Time<16.6f)e.Advance(.05f);var second=e.Cues.Where(e.IsPureHeartSpearCue).Last();
        Assert.That(second.ResolvedHitSlots,Does.Not.Contain(0));Assert.That(second.ResolvedHitSlots,Does.Contain(1));Assert.That(first.ResolvedHitSlots,Is.EqualTo(saved));
    }
    [Test]
    public void UnknownGeometryDoesNotTurnIntoRaidwideEveryoneHits()
    {
        var e=Create(true);e.ObservePureHeartSpear(new Vec2(3,0),null);while(e.Time<23)e.Advance(.7f);
        Assert.That(e.Cues.Where(e.IsPureHeartSpearCue).Count(),Is.EqualTo(7));
        Assert.That(e.Cues.Where(e.IsPureHeartSpearCue).All(c=>c.ResolvedHitSlots.Length==0),Is.True);
    }
    [Test]
    public void LegacyBaselineAndUnchangedHazardDimensionsAndClocksRemainDistinctFromDevelopmentSourcePositions()
    {
        var legacy=Create(false);var source=Create(true);var old=new List<object>();var current=new List<object>();
        var oldKnown=new HashSet<Hazard>();var newKnown=new HashSet<Hazard>();
        object Signature(Hazard h)=>(h.ActionId,h.Shape,h.Start,h.Resolve,h.ActionId==25369?-1:h.TargetSlot,h.ActionId==25369?default(Vec2):h.Origin,h.Radius,h.HalfAngle);
        while(legacy.Time<41.4f)
        {
            legacy.Advance(.05f);source.Advance(.05f);
            old.AddRange(legacy.Hazards.Where(h=>h.ActionId!=25370).Where(oldKnown.Add).Select(Signature));current.AddRange(source.Hazards.Where(h=>h.ActionId!=25370).Where(newKnown.Add).Select(Signature));
        }
        Assert.That(legacy.FindActor("SerCharibert")!.Position,Is.EqualTo(new Vec2(-11,0)));
        Assert.That(source.FindActor("SerCharibert")!.Position,Is.EqualTo(new Vec2(-11,5)));
        Assert.That(legacy.PureHeartSpear,Is.Null);Assert.That(legacy.Cues.Any(c=>c.ActionId==25315),Is.False);Assert.That(current,Is.EqualTo(old));
        object CueSignature(Cue c)=>(c.ActionId,c.Kind,c.At,c.ActorKey=="SerCharibert"?default(Vec2):c.Position,c.TargetSlot,c.Duration,c.ReleaseAt);
        bool Unchanged(Cue c)=>c.ActionId is not(25315 or 25370 or 25369)&&!source.IsPrisonCue(c)&&c.Kind!="Failure";
        Assert.That(source.Cues.Where(Unchanged).Select(CueSignature),Is.EqualTo(legacy.Cues.Where(Unchanged).Select(CueSignature)));
        Assert.That(source.Party.Select(p=>p.HP),Is.EqualTo(legacy.Party.Select(p=>p.HP)),"No nominal5%HP is imported.");
    }
    [TestCase(Phase.P4Rescue)] [TestCase(Phase.P1Knights)] [TestCase(Phase.P7DragonKing)]
    public void DirectPhaseChangeClearsTheExactOldCueOwnershipAndDoesNotTurnP4PulsesIntoThisChain(Phase phase)
    {
        var e=Create(true);while(e.Time<16)e.Advance(.05f);var old=e.Cues.Single(e.IsPureHeartSpearCue);
        e.SelectPhase(phase);Assert.That(e.PureHeartSpear,Is.Null);Assert.That(e.IsPureHeartSpearCue(old),Is.False);
        e.SetPaused(false);e.Advance(1);Assert.That(e.Cues.Any(e.IsPureHeartSpearCue),Is.False);
    }
    private static DsrEncounter Create(bool enabled)
    {
        var e=new DsrEncounter(19,sourcePureHeart:enabled){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P1PureHeart);e.ObservePureHeartSpear(new Vec2(3,0),40);e.SetPaused(false);return e;
    }
}
