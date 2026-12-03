using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrCounterGeirskogulRulesTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void ExactlyThreeNonQuietTowerSourcesSelectClosestLivingAtCastAndLockOriginalRectangle(float dt)
    {
        var e=DsrSoulTetherRulesTests.Create();Advance(e,85,dt);var quiet=e.SoulPlan!.QuietTower;
        Assert.That(e.CounterGeirskoguls.Select(l=>l.Tower),Is.EquivalentTo(Enumerable.Range(0,4).Where(i=>i!=quiet)));
        var lines=e.CounterGeirskoguls.ToArray();foreach(var p in e.Party)p.Position=new(0,0);
        for(var i=0;i<3;i++)e.Party[i+2].Position=lines[i].Origin+new Vec2(1,0);
        e.Party[7].Alive=false;e.Party[7].Position=lines[0].Origin;
        Advance(e,86.8f,dt);
        foreach(var (l,i) in lines.Select((l,i)=>(l,i)))
        {
            var h=l.Hazard!;Assert.That(l.BaitedSlot,Is.EqualTo(i+2));Assert.That(h.TargetSlot,Is.EqualTo(i+2));
            Assert.That(h.Length,Is.EqualTo(62));Assert.That(h.HalfWidth,Is.EqualTo(4));Assert.That(h.Resolve,Is.EqualTo(91.24f).Within(.001));
            Assert.That(h.Facing,Is.EqualTo(Vec2.Angle(new(1,0))).Within(.001));Assert.That(h.FollowFacing,Is.False);
            Assert.That(l.CastAt,Is.EqualTo(86.78f).Within(.001));e.Party[i+2].Position=l.Origin+new Vec2(-10,0);
        }
        Advance(e,90,dt);Assert.That(lines.All(l=>Math.Abs(l.Hazard!.Facing-Vec2.Angle(new(1,0)))<.001),Is.True);
    }
    [TestCase(.05f)] [TestCase(.7f)]
    public void ActualIntersectionHitsetsUseTheThreeIndependentRectanglesAtOriginalCueTime(float dt)
    {
        var e=DsrSoulTetherRulesTests.Create();Advance(e,86,dt);
        foreach(var p in e.Party)p.Position=new(0,0);
        Advance(e,87,dt);var hazards=e.CounterGeirskoguls.Select(l=>l.Hazard!).ToArray();
        e.Party[0].Position=hazards[0].Origin+(new Vec2(0,0)-hazards[0].Origin).Normalized*2;
        e.Party[1].Position=new(21,21);e.Party[2].Position=new(0,0);
        var expected=hazards.Select(h=>e.Party.Where(p=>p.Alive&&h.Contains(p.Position)).Select(p=>p.Slot).ToArray()).ToArray();
        Advance(e,91.19f,dt);e.Advance(.06f);
        var soul=e.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==26396).ToArray();
        var cues=e.Cues.Where(c=>c.Kind=="Resolve"&&c.AssociatedHazard!=null&&e.IsCounterGeirskogul(c.AssociatedHazard)).ToArray();
        Assert.That(soul,Has.Length.EqualTo(2));Assert.That(cues,Has.Length.EqualTo(3));
        for(var i=0;i<3;i++)Assert.That(cues.Single(c=>ReferenceEquals(c.AssociatedHazard,hazards[i])).ResolvedHitSlots,Is.EqualTo(expected[i]));
        Assert.That(cues.All(c=>c.SourceActorOID==0x313E),Is.True);
        Assert.That(expected.Count(h=>h.Contains(2)),Is.EqualTo(3),"The real overlapping rectangles can all hit the same member.");
    }
    [TestCase(false)] [TestCase(true)]
    public void OriginalSourceDeathCancelsOnlyItsLineWithoutRetargetOrReplacement(bool afterCast)
    {
        var e=DsrSoulTetherRulesTests.Create();Advance(e,afterCast?87:85);var line=e.CounterGeirskoguls[0];
        e.ObserveCounterGeirskogulSource(line.Tower,line.Origin,false);Advance(e,92);
        Assert.That(line.Cancelled,Is.True);Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.AssociatedHazard!=null&&e.IsCounterGeirskogul(c.AssociatedHazard)),Is.EqualTo(2));
    }
    [Test]
    public void ObservedSourcePoseDrivesActualCastOriginAndLegacyRemainsUnchanged()
    {
        var e=DsrSoulTetherRulesTests.Create();Advance(e,85);var line=e.CounterGeirskoguls[0];var pose=new Vec2(5,7);
        e.ObserveCounterGeirskogulSource(line.Tower,pose,true);Advance(e,87);Assert.That(line.Hazard!.Origin,Is.EqualTo(pose));
        e.SelectPhase(Phase.P4Eyes);Assert.That(e.CounterGeirskoguls,Is.Empty);
        var old=DsrSoulTetherRulesTests.Create(profile:SoulTetherProfile.LegacyPractice);Advance(old,92);Assert.That(old.CounterGeirskoguls,Is.Empty);
    }
    [Test]
    public void SeparateSoulAndLineDeadlinesUseIndependentPositionSnapshotsEvenWhenFirstLineFailsStrictly()
    {
        var e=DsrSoulTetherRulesTests.Create();Advance(e,86);foreach(var p in e.Party)p.Position=new(0,0);Advance(e,91.21f);
        var soul=e.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==26396).ToArray();Assert.That(soul.All(c=>c.ResolvedHitSlots!.Length==8),Is.True);
        foreach(var p in e.Party)p.Position=new(21,21);var line=e.CounterGeirskoguls[0];e.Party[0].Position=line.Origin;
        var expected=e.CounterGeirskoguls.Select(l=>e.Party.Where(p=>l.Hazard!.Contains(p.Position)).Select(p=>p.Slot).ToArray()).ToArray();
        e.ProtectedPractice=false;e.Advance(.05f);Assert.That(e.Failed,Is.True);
        var cues=e.Cues.Where(c=>c.Kind=="Resolve"&&c.AssociatedHazard!=null&&e.IsCounterGeirskogul(c.AssociatedHazard)).ToArray();
        Assert.That(cues,Has.Length.EqualTo(3));for(var i=0;i<3;i++)Assert.That(cues[i].ResolvedHitSlots,Is.EqualTo(expected[i]));
        Assert.That(soul.All(c=>c.ResolvedHitSlots!.Length==8),Is.True,"The earlier Soul snapshot cannot be overwritten by later positions or failures.");
    }
    private static void Advance(DsrEncounter e,float t,float dt=.05f)=>DsrSoulTetherRulesTests.Advance(e,t,dt);
}
