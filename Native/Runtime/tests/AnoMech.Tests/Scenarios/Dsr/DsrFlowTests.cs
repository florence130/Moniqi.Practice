using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrFlowTests
{
    [Test]
    public void NineStartsHaveAuthoredEventsAndNoImplicitCompletion()
    {
        var encounter = new Rules.DsrEncounter(7);
        var count = 0;
        foreach (var start in DsrDuty.Starts)
        {
            encounter.SelectPhase((Rules.Phase)start.Start);
            Assert.That(encounter.Timeline.Count, Is.GreaterThan(0));
            Assert.That(encounter.ContinuePhasePreservingParty(), Is.False);
            Assert.That(encounter.Cleared, Is.False);
            count += encounter.Timeline.Count;
        }
        Assert.That(count, Is.GreaterThanOrEqualTo(300));
    }

    [Test]
    public void NaturalTransitionPreservesPartyHealthAndIdentity()
    {
        var encounter = new Rules.DsrEncounter(7);
        var member = encounter.Party[0];
        member.HP = 42;
        member.StatusStacks[123] = 2;
        encounter.SetPaused(false);
        encounter.DamageBoss("SerAdelphel", 100);
        encounter.DamageBoss("SerGrinnaux", 100);
        Assert.That(encounter.PhaseComplete, Is.True);
        Assert.That(encounter.ContinuePhasePreservingParty(), Is.True);
        Assert.That(encounter.Phase, Is.EqualTo(Rules.Phase.P1PureHeart));
        Assert.That(encounter.Party[0], Is.SameAs(member));
        Assert.That(member.HP, Is.EqualTo(42));
        Assert.That(member.StatusStacks[123], Is.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ProtectionRecordsMechanicFailureWithoutKillingOrPausing(bool protection)
    {
        var encounter = new Rules.DsrEncounter(7) { TrainingAssist = false, ProtectedPractice = protection, EnableNominalAutoAttacks = false };
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Circle, Radius = 100, Resolve = .01f, Label = "test hit" });
        encounter.SetPaused(false);
        encounter.Advance(.05f);
        Assert.That(encounter.Failures, Is.Not.Empty);
        Assert.That(encounter.Failed, Is.EqualTo(!protection));
        Assert.That(encounter.Party[0].Alive, Is.EqualTo(protection));
    }

    [Test]
    public void EnablingProtectionResumesFailedTimelineWithoutErasingReport()
    {
        var encounter = new Rules.DsrEncounter(7) { TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Circle, Radius = 100, Resolve = .01f, Label = "test hit" });
        encounter.SetPaused(false); encounter.Advance(.05f);
        Assert.That(encounter.Failed, Is.True);
        var time = encounter.Time;
        encounter.ProtectedPractice = true;
        encounter.Advance(.05f);
        Assert.That(encounter.Time, Is.GreaterThan(time));
        Assert.That(encounter.Failures, Is.Not.Empty);
    }
}

