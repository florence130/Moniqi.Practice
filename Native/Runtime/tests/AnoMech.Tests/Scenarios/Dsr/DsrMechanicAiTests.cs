using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrMechanicAiTests
{
    private static Rules.DsrEncounter Encounter()
    {
        var encounter = new Rules.DsrEncounter(5);
        encounter.Hazards.Clear();
        return encounter;
    }

    [Test]
    public void TowerAssignmentRespectsTankOnlyAndOccupancy()
    {
        var encounter = Encounter();
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(10, 0), Radius = 4,
            RequiredCount = 2, MaxCount = 2, AllowedMask = 255, TankOnly = true, Resolve = 2 });
        var goals = DsrMechanicAi.Plan(encounter);
        var inside = Enumerable.Range(0, 8).Where(i => Rules.Vec2.Distance(goals[i], new(10, 0)) <= 4).ToArray();
        Assert.That(inside, Is.EquivalentTo(new[] { 0, 1 }));
    }

    [Test]
    public void EyeOrbsOnlyUseEligibleColour()
    {
        var encounter = Encounter();
        encounter.Party[3].EyeColor = "Red";
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(10, 0), Radius = 4,
            RequiredCount = 1, MaxCount = 1, AllowedMask = 255, RequiredEyeColor = "Red", Resolve = 2 });
        var goals = DsrMechanicAi.Plan(encounter);
        var inside = Enumerable.Range(0, 8).Where(i => Rules.Vec2.Distance(goals[i], new(10, 0)) <= 4).ToArray();
        Assert.That(inside, Is.EquivalentTo(new[] { 3 }));
    }

    [Test]
    public void PersistentResolvedPuddleIsStillAvoided()
    {
        var encounter = Encounter();
        encounter.Party[4].Position = new(0, 0);
        var puddle = new Rules.Hazard { Shape = Rules.Shape.Circle, Origin = new(0, 0), Radius = 5,
            Resolved = true, Resolve = 0, PersistentUntil = 10 };
        encounter.Hazards.Add(puddle);
        Assert.That(puddle.Contains(DsrMechanicAi.Plan(encounter)[4]), Is.False);
    }

    [Test]
    public void DistantFutureTowerDoesNotOverrideTheImmediateTower()
    {
        var encounter = Encounter();
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(-12, 0), Radius = 3,
            RequiredCount = 1, MaxCount = 1, AllowedMask = 16, Resolve = 1 });
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(12, 0), Radius = 3,
            RequiredCount = 1, MaxCount = 1, AllowedMask = 16, Resolve = 5 });
        Assert.That(Rules.Vec2.Distance(DsrMechanicAi.Plan(encounter)[4], new(-12, 0)), Is.LessThan(3));
    }

    [Test]
    public void PyreticCharacterDoesNotReceiveANewMoveGoal()
    {
        var encounter = Encounter();
        encounter.Party[4].Position = new(0, 0);
        encounter.Party[4].PyreticUntil = 5;
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Circle, Origin = new(0, 0), Radius = 5, Resolve = 2 });
        var point = DsrMechanicAi.Plan(encounter)[4];
        Assert.That(point.X, Is.Zero);
        Assert.That(point.Y, Is.Zero);
    }

    [Test]
    public void KnockbackLandingStaysInsideTheSquare()
    {
        var encounter = Encounter();
        encounter.Party[4].Position = new(20, 20);
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Knockback, Origin = new(0, 0), Radius = 50,
            KnockbackDistance = 16, Resolve = 2 });
        var point = DsrMechanicAi.Plan(encounter)[4];
        var landing = point + point.Normalized * 16;
        Assert.That(Math.Max(Math.Abs(landing.X), Math.Abs(landing.Y)), Is.LessThanOrEqualTo(encounter.ArenaRadius - 1));
    }
}
