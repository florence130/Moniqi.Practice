using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrCauterizeCleanseTests
{
    private static Rules.DsrEncounter Prepare()
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        Until(encounter, 166);
        foreach (var member in encounter.Party)
        {
            encounter.ObserveStatus(member.Slot, 2898, 0, 0);
            encounter.ObserveStatus(member.Slot, 2899, 0, 0);
            encounter.ObserveStatus(member.Slot, 960, 0, 0);
            member.Position = new(0, 10);
        }
        var dark = encounter.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27966);
        var light = encounter.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27967);
        encounter.Party[0].Position = new(dark.Origin.X, -18);
        encounter.Party[1].Position = new(light.Origin.X, -18);
        encounter.Failures.Clear();
        return encounter;
    }

    private static void Until(Rules.DsrEncounter encounter, float at)
    { while (encounter.Time < at) encounter.Advance(.05f); }

    [TestCase(27967, 2898)] [TestCase(27966, 2899)]
    public void OppositeDragonActuallyCleansesItsHitAndAllowsSubsequentMovement(int action, int status)
    {
        var encounter = Prepare();
        var lane = encounter.Hazards.Single(h => h.IsWildCharge && h.ActionId == action);
        var member = encounter.Party[4]; member.Position = new(lane.Origin.X, 0);
        encounter.ObserveStatus(4, status, 1, 20);
        if (status == 2898) encounter.ObserveStatus(4, 960, 1, 20);
        Until(encounter, 168.6f);
        Assert.That(member.Element, Is.Empty);
        Assert.That(member.StatusStacks.ContainsKey(status), Is.False);
        Assert.That(member.StatusExpires.ContainsKey(status), Is.False);
        Assert.That(member.StatusStacks.ContainsKey(960), Is.False);
        Assert.That(member.PyreticUntil, Is.Zero);
        Assert.That(DsrPresentation.Plan(encounter, 4).Statuses.Intersect(new ushort[] { 2898, 2899, 960 }), Is.Empty);
        encounter.MovePlayer(4, new(.5f, 0));
        Assert.That(encounter.Failures.Where(failure => failure.Slot == 4), Is.Empty);
    }

    [TestCase(27966, 2898)] [TestCase(27967, 2899)]
    public void SameDragonRetainsTheOriginalFailureAndDoesNotCleanse(int action, int status)
    {
        var encounter = Prepare();
        var lane = encounter.Hazards.Single(h => h.IsWildCharge && h.ActionId == action);
        var member = encounter.Party[4]; member.Position = new(lane.Origin.X, 0);
        encounter.ObserveStatus(4, status, 1, 20);
        Until(encounter, 168.6f);
        Assert.That(encounter.Failures.Any(failure => failure.Slot == 4 && failure.Reason.Contains("元素抗性错误侧")), Is.True);
        Assert.That(member.StatusStacks.ContainsKey(status), Is.False);
        Assert.That(member.StatusStacks.ContainsKey(status == 2898 ? 960 : 3480), Is.True);
        Assert.That(member.Element, Is.EqualTo(status == 2898 ? "Pyretic" : "DeepFreeze"));
        if (status == 2898) Assert.That(member.PyreticUntil, Is.GreaterThan(encounter.Time));
    }

    [Test]
    public void MissingBothDivesDoesNotGloballyClearElementsOrPyretic()
    {
        var encounter = Prepare();
        encounter.Party[4].Position = encounter.Party[5].Position = new(30, 0);
        Assert.That(encounter.Hazards.Where(h => h.IsWildCharge).All(h => !h.Contains(encounter.Party[4].Position)), Is.True);
        encounter.ObserveStatus(4, 2898, 1, 20);
        encounter.ObserveStatus(5, 2899, 1, 20);
        Until(encounter, 168.6f);
        Assert.That(encounter.Party[4].StatusStacks.ContainsKey(2898), Is.False);
        Assert.That(encounter.Party[4].StatusStacks.ContainsKey(960), Is.True);
        Assert.That(encounter.Party[4].PyreticUntil, Is.GreaterThan(encounter.Time));
        Assert.That(encounter.Party[5].StatusStacks.ContainsKey(2899), Is.False);
        Assert.That(encounter.Party[5].StatusStacks.ContainsKey(3480), Is.True);
    }
}
