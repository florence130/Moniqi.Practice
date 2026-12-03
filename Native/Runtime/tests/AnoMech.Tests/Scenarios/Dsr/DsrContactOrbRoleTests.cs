using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrContactOrbRoleTests
{
    [TestCase(1, .05f)] [TestCase(7, .05f)] [TestCase(19, .05f)] [TestCase(37, .05f)] [TestCase(73, .05f)]
    [TestCase(1, .15f)] [TestCase(7, .15f)] [TestCase(19, .15f)] [TestCase(37, .15f)] [TestCase(73, .15f)]
    public void ContinuousEightRolesWalkIntoActualContactAndCatchEveryOrb(int seed, float step)
    {
        var encounter = new DsrEncounter(seed) { EnableContactEyeOrbs = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Phase.P4Eyes); encounter.SetPaused(false);
        while (encounter.Time < 50 && !encounter.Failed)
        {
            var goals = DsrMechanicAi.Plan(encounter);
            for (var slot = 0; slot < 8; slot++) encounter.Party[slot].Goal = goals[slot];
            encounter.MoveTowardsGoals(step);
            encounter.Advance(step);
        }
        Assert.That(encounter.Failures, Is.Empty, string.Join("; ", encounter.Failures.Select(f => $"{f.At:F2}:{f.Reason}")));
        var contacts = encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId is 26815 or 26817).ToArray();
        Assert.That(contacts.Count(cue => cue.ActionId == 26817), Is.EqualTo(2));
        Assert.That(contacts.Count(cue => cue.ActionId == 26815), Is.EqualTo(4));
        foreach (var contact in contacts)
        {
            Assert.That(contact.At, Is.GreaterThanOrEqualTo(EyeOrbRules.SpawnAt + EyeOrbRules.ReadyAge(contact.ActionId == 26817)));
            Assert.That(contact.At, Is.LessThan(EyeOrbRules.SpawnAt + EyeOrbRules.BurstAge(contact.ActionId == 26817)));
            Assert.That(contact.ResolvedHitSlots, Has.Length.EqualTo(contact.ActionId == 26817 ? 2 : 1));
        }
        Assert.That(encounter.MoveSpeed, Is.EqualTo(6));
        Assert.That(encounter.Cues.Any(cue => cue.ActionId is 26816 or 26818), Is.False);
    }

    [Test]
    public void GoldSoakersWaitForMaturityAndForTheirSlowerPartner()
    {
        var encounter = Prepare(out var orb);
        encounter.Party[0].Position = new(13.4f, 0);
        encounter.Party[1].Position = new(0, 0);
        var early = DsrContactOrbRoles.Plan(encounter, -1);
        Assert.That(early.Assignments.Keys, Is.EquivalentTo(new[] { 0, 1 }));
        Assert.That(Vec2.Distance(early.Goals[0], orb.Origin), Is.GreaterThan(EyeOrbRules.ContactRadius(true, EyeOrbRules.BurstAge(true))));
        while (encounter.Time < orb.ReadyAt + .1f) encounter.Advance(.025f);
        var waiting = DsrContactOrbRoles.Plan(encounter, -1);
        Assert.That(Vec2.Distance(waiting.Goals[0], orb.Origin), Is.GreaterThan(3));
        encounter.Party[1].Position = new(13.4f, 0);
        var together = DsrContactOrbRoles.Plan(encounter, -1);
        Assert.That(Vec2.Distance(together.Goals[0], orb.Origin), Is.Zero);
        Assert.That(Vec2.Distance(together.Goals[1], orb.Origin), Is.Zero);
    }

    [Test]
    public void ControlledSoakerKeepsItsOwnPositionAndCannotBeReplacedByADeadOrBlueActor()
    {
        var encounter = Prepare(out var orb);
        encounter.Party[0].Position = new(0, 0);
        encounter.Party[1].Position = new(13.4f, 0);
        encounter.Party[2].Alive = false; encounter.Party[2].EyeColor = "Red"; encounter.Party[2].Position = orb.Origin;
        while (encounter.Time < orb.ReadyAt + .1f) encounter.Advance(.025f);
        var roles = DsrContactOrbRoles.Plan(encounter, 0);
        Assert.That(roles.Goals.ContainsKey(0), Is.False);
        Assert.That(roles.Assignments.Keys, Is.EquivalentTo(new[] { 0, 1 }));
        var goals = DsrMechanicAi.Plan(encounter, 0);
        Assert.That(Vec2.Distance(goals[0], encounter.Party[0].Position), Is.Zero);
        Assert.That(Vec2.Distance(goals[1], orb.Origin), Is.GreaterThan(3));
        while (encounter.Time < orb.Resolve + .1f) encounter.Advance(.025f);
        Assert.That(encounter.Cues.Any(cue => cue.ActionId == 26818), Is.True);
    }

    [Test]
    public void MissingSecondGoldSoakerDoesNotRelaxTheOriginalFailure()
    {
        var encounter = Prepare(out var orb);
        encounter.Party[1].EyeColor = "Blue";
        encounter.Party[0].Position = new(13.4f, 0);
        while (encounter.Time < orb.ReadyAt + .1f) encounter.Advance(.025f);
        var roles = DsrContactOrbRoles.Plan(encounter, -1);
        Assert.That(roles.Assignments, Has.Count.EqualTo(1));
        Assert.That(Vec2.Distance(roles.Goals[0], orb.Origin), Is.GreaterThan(3));
        encounter.Party[0].Position = orb.Origin;
        encounter.Advance(.025f);
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("人数错误（1/2）")), Is.True);
    }

    [Test]
    public void EarlyManualContactRetainsTheOriginalFailureAndDoesNotChangeGrowth()
    {
        var encounter = Prepare(out var orb);
        encounter.Party[0].Position = encounter.Party[1].Position = orb.Origin;
        encounter.Advance(.025f);
        Assert.That(encounter.Failures.Any(failure => failure.Reason.Contains("未成熟")), Is.True);
        Assert.That(EyeOrbRules.ContactRadius(true, 0), Is.EqualTo(1.5f));
        Assert.That(EyeOrbRules.ContactRadius(true, 5.8f), Is.EqualTo(2.525f));
        Assert.That(EyeOrbRules.ContactRadius(true, 7.2f), Is.EqualTo(3));
        Assert.That(DsrContactOrbRoles.Plan(encounter, -1).Assignments, Is.Empty);
    }

    private static DsrEncounter Prepare(out Hazard orb)
    {
        var encounter = new DsrEncounter(7) { EnableContactEyeOrbs = true, ProtectedPractice = true, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Phase.P4Eyes); encounter.SetPaused(false);
        while (encounter.Time < 34) encounter.Advance(.025f);
        orb = encounter.Hazards.First(h => h.ContactOrb && h.GildedOrb && h.Origin.X > 0);
        var selected = orb;
        encounter.Hazards.RemoveAll(h => !ReferenceEquals(h, selected));
        foreach (var member in encounter.Party) { member.EyeColor = "Blue"; member.Position = new(-15, -15); }
        encounter.Party[0].Position = encounter.Party[1].Position = new(0, 0);
        encounter.Party[0].EyeColor = encounter.Party[1].EyeColor = "Red";
        return encounter;
    }
}
