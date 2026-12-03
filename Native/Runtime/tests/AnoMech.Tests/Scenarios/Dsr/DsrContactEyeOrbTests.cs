using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrContactEyeOrbTests
{
    private static DsrEncounter Prepare(bool gilded)
    {
        var encounter = new DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false, EnableContactEyeOrbs = true };
        encounter.SelectPhase(Phase.P4Eyes); encounter.SetPaused(false);
        foreach(var member in encounter.Party) member.Position = new(0,0);
        for(var step = 0; step < 34; step++) encounter.Advance(1);
        var selected = encounter.Hazards.First(hazard => hazard.ContactOrb && hazard.GildedOrb == gilded);
        encounter.Hazards.RemoveAll(hazard => !ReferenceEquals(hazard, selected));
        return encounter;
    }

    [TestCase(true,5.8f,1.525f)] [TestCase(true,7.2f,2f)]
    [TestCase(false,5.8f,1.025f)] [TestCase(false,11.8f,1.525f)] [TestCase(false,13.2f,2f)]
    public void GrowthUsesTheVersionedReferenceSteps(bool gilded, float age, float radius)
        => Assert.That(EyeOrbRules.Radius(gilded, age), Is.EqualTo(radius));

    [TestCase(true, 2)] [TestCase(false, 1)]
    public void MatureOrbWaitsForActualContactAndResolvesExactlyOnce(bool gilded, int soakers)
    {
        var encounter = Prepare(gilded);
        var orb = encounter.Hazards.Single();
        while(encounter.Time < orb.ReadyAt + .1f) encounter.Advance(.1f);
        Assert.That(orb.Resolved, Is.False);
        foreach(var member in encounter.Party) member.EyeColor = "Blue";
        for(var slot=0;slot<soakers;slot++){encounter.Party[slot].EyeColor="Red";encounter.Party[slot].Position=orb.Origin;}
        encounter.Advance(.05f);
        var resolved = encounter.Cues.Where(cue=>cue.Kind=="Resolve"&&cue.ActionId==(gilded?26817:26815)).ToArray();
        Assert.That(resolved, Has.Length.EqualTo(1));
        Assert.That(resolved[0].ResolvedHitSlots, Has.Length.EqualTo(soakers));
        Assert.That(orb.Resolved, Is.True);
        encounter.Advance(.2f);
        Assert.That(encounter.Cues.Count(cue=>cue.Kind=="Resolve"&&cue.ActionId==(gilded?26817:26815)), Is.EqualTo(1));
    }

    [Test]
    public void EarlyContactRecordsFailureButStillEmitsTheActualOrbAction()
    {
        var encounter = Prepare(true); var orb = encounter.Hazards.Single();
        encounter.Party[0].EyeColor=encounter.Party[1].EyeColor="Red";
        encounter.Party[0].Position=encounter.Party[1].Position=orb.Origin;
        encounter.Advance(.05f);
        Assert.That(encounter.Failures.Any(failure=>failure.Reason.Contains("未成熟")), Is.True);
        Assert.That(encounter.Cues.Count(cue=>cue.Kind=="Resolve"&&cue.ActionId==26817), Is.EqualTo(1));
    }

    [TestCase(true,26818)] [TestCase(false,26816)]
    public void UncaughtOrbUsesTheOriginalFailureActionAtItsOwnDeadline(bool gilded, int action)
    {
        var encounter = Prepare(gilded); var orb = encounter.Hazards.Single();
        while(encounter.Time < orb.Resolve + .1f) encounter.Advance(.2f);
        Assert.That(encounter.Cues.Count(cue=>cue.Kind=="Resolve"&&cue.ActionId==action), Is.EqualTo(1));
        Assert.That(encounter.Failures.Any(failure=>failure.Reason.Contains("超时未承接")), Is.True);
    }

    [Test]
    public void OldNominalPopTimeDoesNotAutomaticallyConsumeContactOrbs()
    {
        var encounter = Prepare(true); var orb = encounter.Hazards.Single();
        while(encounter.Time < 40) encounter.Advance(.1f);
        Assert.That(orb.Resolved, Is.False);
        Assert.That(encounter.Cues.Any(cue=>cue.Kind=="Resolve"&&cue.ActionId==26817), Is.False);
    }
}
