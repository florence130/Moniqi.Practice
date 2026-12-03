using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;
public sealed class DsrBroadSwingRulesTests
{
    [TestCase(.05f)] [TestCase(.7f)] [TestCase(2.5f)]
    public void DevelopmentWaitsPastTheOriginalThreeSecondBarAndUsesOneSecondSeparatedSlashes(float dt)
    {
        var e=Create(true);while(e.Time<174)e.Advance(.05f);e.FindActor("BossP2")!.Facing=.4f;
        while(e.Time<175)e.Advance(.05f);
        var h=e.Hazards.Where(h=>h.ActionId==25538).OrderBy(h=>h.Resolve).ToArray();Assert.That(h,Has.Length.EqualTo(3));
        Assert.That(h.Select(h=>h.Resolve),Is.EqualTo(new[]{178f,179f,180f}).Within(.001));
        var cast=e.Cues.Single(c=>c.Kind=="CastStart"&&c.ActionId is 25536 or 25537);
        var sign=cast.ActionId==25537?1:-1;
        Assert.That(h.Select(h=>h.Facing),Is.EqualTo(new[]{.4f+sign*MathF.PI/3,.4f-sign*MathF.PI/3,.4f+MathF.PI}).Within(.001));
        Assert.That(cast.HasFacing,Is.True);Assert.That(cast.Facing,Is.EqualTo(.4f));
        e.FindActor("BossP2")!.Facing=-1;while(e.Time<181)e.Advance(dt);
        Assert.That(h.Select(h=>h.Facing),Is.EqualTo(new[]{.4f+sign*MathF.PI/3,.4f-sign*MathF.PI/3,.4f+MathF.PI}).Within(.001));
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==25538),Is.EqualTo(3));
    }
    [Test]
    public void LegacyRetainsItsOriginalAbsoluteAnglesAndClocks()
    {
        var e=Create(false);while(e.Time<175)e.Advance(.05f);var h=e.Hazards.Where(h=>h.ActionId==25538).OrderBy(h=>h.Resolve).ToArray();
        Assert.That(h.Select(h=>h.Resolve),Is.EqualTo(new[]{177.2f,178.6f,180f}).Within(.001));
        var cast=e.Cues.Single(c=>c.Kind=="CastStart"&&c.ActionId is 25536 or 25537);var sign=cast.ActionId==25536?1:-1;
        Assert.That(h.Select(h=>h.Facing),Is.EqualTo(new[]{sign*2.0944f,-sign*2.0944f,0}).Within(.001));
    }
    [Test]
    public void LeftRightBranchRngAndInterleavedPreviousMechanicsStayIdenticalForManySeeds()
    {
        for(int seed=1;seed<=32;seed++)
        {
            var old=Create(false,seed,true);var next=Create(true,seed,true);
            while(old.Time<190){old.Advance(.7f);next.Advance(.7f);}
            var a=old.Cues.Where(c=>c.Kind=="CastStart").Select(c=>(c.ActionId,c.At));
            var b=next.Cues.Where(c=>c.Kind=="CastStart").Select(c=>(c.ActionId,c.At));Assert.That(b,Is.EqualTo(a),"seed"+seed);
        }
    }
    [Test]
    public void BothLeftAndRightOrdersPartitionTheOriginalFortyMetreCircleRelativeToTheCastFacing()
    {
        var actions=new HashSet<int>();
        for(int seed=1;seed<=16;seed++)
        {
            var e=Create(true,seed);while(e.Time<174)e.Advance(.05f);e.FindActor("BossP2")!.Facing=.7f;while(e.Time<175)e.Advance(.05f);
            var cast=e.Cues.Single(c=>c.Kind=="CastStart"&&c.ActionId is 25536 or 25537);actions.Add(cast.ActionId);
            var h=e.Hazards.Where(h=>h.ActionId==25538).OrderBy(h=>h.Resolve).ToArray();var sign=cast.ActionId==25537?1:-1;
            Assert.That(h.Select(h=>h.Facing),Is.EqualTo(new[]{.7f+sign*MathF.PI/3,.7f-sign*MathF.PI/3,.7f+MathF.PI}).Within(.001));
            foreach(var cone in h)
            {
                Assert.That(cone.Radius,Is.EqualTo(40));Assert.That(cone.HalfAngle,Is.EqualTo(MathF.PI/3));
                Assert.That(cone.Contains(cone.Origin+Vec2.Direction(cone.Facing)*39.99f),Is.True);
                Assert.That(cone.Contains(cone.Origin+Vec2.Direction(cone.Facing)*40.01f),Is.False);
                Assert.That(cone.Contains(cone.Origin+Vec2.Direction(cone.Facing+MathF.PI/3-.001f)*10),Is.True);
                Assert.That(cone.Contains(cone.Origin+Vec2.Direction(cone.Facing+MathF.PI/3+.001f)*10),Is.False);
            }
        }
        Assert.That(actions,Is.EquivalentTo(new[]{25536,25537}));
    }
    private static DsrEncounter Create(bool source,int seed=19,bool pinnedRoutes=false)
    {var e=new DsrEncounter(seed,sanctityProfile:pinnedRoutes?SanctityRouteProfile.PinnedAsuRoutes:SanctityRouteProfile.LegacyPractice,sourcePureHeart:source){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P2Thordan);e.SetPaused(false);return e;}
}
