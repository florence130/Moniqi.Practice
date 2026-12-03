using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHallowedPlumeRoleAiTests
{
    private static Rules.DsrEncounter Prepare(int action, bool second, bool tail)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        encounter.Timeline.Single(e => e.Kind == "CastStart" && Math.Abs(e.At - (second ? 127.8f : 59.6f)) < .01f).ChosenAction = action;
        if (second) encounter.Timeline.Single(e => e.Kind == "CastStart" && Math.Abs(e.At - 129.8f) < .01f).ChosenAction = tail ? 27949 : 27947;
        while (encounter.Time < (second ? 126.9f : 58.9f))
        {
            var goals = DsrMechanicAi.Plan(encounter);
            foreach (var member in encounter.Party)
            {
                var offset = goals[member.Slot] - member.Position;
                encounter.MovePlayer(member.Slot, offset.Normalized * Math.Min(offset.Length, .6f));
            }
            encounter.Advance(.1f);
        }
        Assert.That(encounter.Failures.Where(f => f.Reason.Contains("元素失衡到期")), Is.Empty);
        foreach (var member in encounter.Party) member.Position = new(0, 0);
        encounter.Party[0].ObservedDamageReduction = encounter.Party[1].ObservedDamageReduction = true;
        return encounter;
    }

    [TestCase(27939, -11)] [TestCase(27939, 11)] [TestCase(27940, -11)] [TestCase(27940, 11)]
    [TestCase(27942, -11)] [TestCase(27942, 11)] [TestCase(27943, -11)] [TestCase(27943, 11)]
    public void FirstWaveNormalMovementMakesTanksTheActualBaitsInEverySafeQuarter(int action, int diveX)
        => WalkAndAssert(Prepare(action, false, false), 68.1f, diveX);

    [TestCase(27939, false)] [TestCase(27939, true)] [TestCase(27940, false)] [TestCase(27940, true)]
    [TestCase(27942, false)] [TestCase(27942, true)] [TestCase(27943, false)] [TestCase(27943, true)]
    public void SecondWaveNormalMovementUsesTheActualWingOrTailSafeRegion(int action, bool tail)
        => WalkAndAssert(Prepare(action, true, tail), 136.3f, 0);

    private static void WalkAndAssert(Rules.DsrEncounter encounter, float at, int diveX)
    {
        while (encounter.Time < at + .15f)
        {
            if (diveX != 0 && encounter.Hazards.FirstOrDefault(h => h.ActionId == 27966 && Math.Abs(h.Resolve - at) < .01f) is { } dive)
                dive.Origin = new(diveX, -34);
            var goals = DsrMechanicAi.Plan(encounter);
            foreach (var member in encounter.Party)
            {
                var offset = goals[member.Slot] - member.Position;
                encounter.MovePlayer(member.Slot, offset.Normalized * Math.Min(offset.Length, .6f));
            }
            encounter.Advance(.1f);
        }
        var plumes = encounter.Cues.Where(cue => cue.ActionId == 27945 && cue.Kind == "Resolve" && Math.Abs(cue.At - at) < .15f).ToArray();
        Assert.That(plumes, Has.Length.EqualTo(2));
        Assert.That(plumes.Select(cue => cue.TargetSlot), Is.EquivalentTo(new[] { 0, 1 }));
        foreach (var plume in plumes) Assert.That(plume.ResolvedHitSlots, Is.EqualTo(new[] { plume.TargetSlot }));
        var failures = encounter.Failures.Where(failure => Math.Abs(failure.At - at) < .2f &&
            (failure.Reason.Contains("圣羽") || failure.Reason.Contains("圣翼") || failure.Reason.Contains("邪龙俯冲") || failure.Reason.Contains("燃烧之"))).ToArray();
        Assert.That(failures, Is.Empty, string.Join("; ", failures.Select(failure => failure.Reason)));
    }

    [TestCase(false)] [TestCase(true)]
    public void RoleGoalsDoNotMoveAControlledOrPyreticPlayerOrRewriteTheSkillTargets(bool second)
    {
        var encounter = Prepare(27940, second, false);
        while (encounter.Time < (second ? 134 : 66)) encounter.Advance(.1f);
        encounter.Party[0].Position = new(5, 5);
        encounter.Party[1].Position = new(8, 6);
        encounter.ObserveStatus(1, 960, 1, 20);
        var plumes = encounter.Hazards.Where(h => h.ActionId == 27945 && !h.Resolved).ToArray();
        var targets = plumes.Select(h => h.TargetSlot).ToArray();
        var goals = DsrMechanicAi.Plan(encounter, 0);
        Assert.That(goals[0].X, Is.EqualTo(5)); Assert.That(goals[0].Y, Is.EqualTo(5));
        Assert.That(goals[1].X, Is.EqualTo(8)); Assert.That(goals[1].Y, Is.EqualTo(6));
        Assert.That(plumes.Select(h => h.TargetSlot), Is.EqualTo(targets));
    }
}
