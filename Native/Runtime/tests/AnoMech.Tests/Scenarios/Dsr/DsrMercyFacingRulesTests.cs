using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrMercyFacingRulesTests
{
    [TestCase(13f,.025f)] [TestCase(13f,.7f)] [TestCase(13f,2.5f)]
    [TestCase(48.4f,.025f)] [TestCase(48.4f,.7f)] [TestCase(48.4f,2.5f)]
    public void DevelopmentFollowsBeforeTheHelperCastAndFreezesItsFacingForTheImpact(float impact,float step)
    {
        var e=Create(true);Advance(e,impact-2,.025f);
        var hazards=e.Hazards.Where(h=>h.ActionId==25545&&Math.Abs(h.Resolve-impact)<.001f).ToArray();
        Assert.That(hazards,Has.Length.EqualTo(8));
        foreach(var h in hazards)e.Party[h.TargetSlot].Position=h.Origin+Vec2.Direction(.4f+h.TargetSlot*.6f)*10;
        e.Advance(.025f);
        Assert.That(hazards.All(h=>h.FollowFacing),Is.True);
        Assert.That(hazards.Select(h=>h.Facing),Is.EqualTo(hazards.Select(h=>.4f+h.TargetSlot*.6f).Select(Normalize)).Within(.001));
        foreach(var h in hazards)e.Party[h.TargetSlot].Position=h.Origin+Vec2.Direction(.8f+h.TargetSlot*.6f)*10;
        Advance(e,impact-1.4f,step);
        var frozen=hazards.Select(h=>h.Facing).ToArray();
        Assert.That(hazards.All(h=>!h.FollowFacing),Is.True);
        Assert.That(frozen,Is.EqualTo(hazards.Select(h=>.8f+h.TargetSlot*.6f).Select(Normalize)).Within(.001));
        foreach(var h in hazards)e.Party[h.TargetSlot].Position=h.Origin+Vec2.Direction(h.Facing+MathF.PI/2)*10;
        Advance(e,impact+.2f,step);
        Assert.That(hazards.Select(h=>h.Facing),Is.EqualTo(frozen));
        Assert.That(hazards.All(h=>h.Resolved&&h.Radius==50&&Math.Abs(h.HalfAngle-MathF.PI/12)<.001f),Is.True);
        Assert.That(e.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==25545&&Math.Abs(c.At-impact)<.05f),Is.EqualTo(8));
    }

    [TestCase(13f)] [TestCase(48.4f)]
    public void LegacyContinuesToFollowTheBaitUntilItsExistingImpact(float impact)
    {
        var e=Create(false);Advance(e,impact-1,.025f);
        var h=e.Hazards.First(h=>h.ActionId==25545&&Math.Abs(h.Resolve-impact)<.001f);
        e.Party[h.TargetSlot].Position=h.Origin+Vec2.Direction(1.2f)*10;e.Advance(.025f);
        Assert.That(h.FollowFacing,Is.True);Assert.That(h.Facing,Is.EqualTo(1.2f).Within(.001));
        e.Party[h.TargetSlot].Position=h.Origin+Vec2.Direction(-.8f)*10;Advance(e,impact+.1f,.025f);
        Assert.That(h.Facing,Is.EqualTo(-.8f).Within(.001));Assert.That(h.Resolved,Is.True);
    }

    [Test]
    public void SelectingAnotherPhaseDropsFrozenConesWithoutOldReleasesAndRestartGetsNewBaits()
    {
        var e=Create(true);Advance(e,11.6f,.025f);
        var old=e.Hazards.Where(h=>h.ActionId==25545).ToArray();Assert.That(old.All(h=>!h.FollowFacing),Is.True);
        e.SelectPhase(Phase.P3Nidhogg);e.SetPaused(false);Advance(e,14,.7f);
        Assert.That(e.Hazards.Intersect(old),Is.Empty);Assert.That(e.Cues.Any(c=>c.ActionId==25545),Is.False);
        e.SelectPhase(Phase.P2Thordan);e.SetPaused(false);Advance(e,11,.025f);
        var fresh=e.Hazards.Where(h=>h.ActionId==25545).ToArray();Assert.That(fresh,Has.Length.EqualTo(8));
        Assert.That(fresh.Intersect(old),Is.Empty);Assert.That(fresh.All(h=>h.FollowFacing),Is.True);
    }

    private static float Normalize(float angle)=>MathF.Atan2(MathF.Sin(angle),MathF.Cos(angle));
    private static void Advance(DsrEncounter e,float until,float step){while(e.Time<until)e.Advance(Math.Min(step,until-e.Time));}
    private static DsrEncounter Create(bool source)
    {
        var e=new DsrEncounter(19,sourcePureHeart:source){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        e.SelectPhase(Phase.P2Thordan);e.SetPaused(false);return e;
    }
}
