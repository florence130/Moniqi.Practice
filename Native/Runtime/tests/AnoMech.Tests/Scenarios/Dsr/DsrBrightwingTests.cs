using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrBrightwingTests
{
    private static Rules.DsrEncounter Encounter(Rules.Phase phase)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false,
            EnableNominalAutoAttacks = false, EnableNominalRescueDamage = false };
        encounter.SelectPhase(phase); encounter.SetPaused(false);
        foreach (var member in encounter.Party) member.Position = new(10, 10);
        return encounter;
    }
    private static void Until(Rules.DsrEncounter encounter, float at)
    { while (encounter.Time < at) encounter.Advance(.05f); }

    [TestCase(Rules.Phase.P1PureHeart, 19.5f)] [TestCase(Rules.Phase.P4Rescue, 35.3f)]
    public void ClosestLivingBaitsAreSelectedAtTheActualHitAndOnlyActualHitsDropPuddles(Rules.Phase phase, float at)
    {
        var encounter = Encounter(phase);
        encounter.Party[0].Position = new(-9, 4); encounter.Party[1].Position = new(-9, -4);
        Until(encounter, at - 2.5f);
        Assert.That(encounter.Hazards.Where(h => h.ActionId == 25369).Select(h => h.TargetSlot), Is.EquivalentTo(new[] { 0, 1 }));
        encounter.Party[0].Position = encounter.Party[1].Position = new(10, 10);
        encounter.Party[2].Position = new(-9, 4); encounter.Party[3].Position = new(-9, -4);
        encounter.Party[4].Position = new(-8, 6);
        Until(encounter, at + .05f);
        var hits = encounter.Cues.Where(cue => cue.ActionId == 25369 && cue.Kind == "Resolve").ToArray();
        Assert.That(hits.Select(cue => cue.TargetSlot), Is.EquivalentTo(new[] { 2, 3 }));
        Assert.That(hits.SelectMany(cue => cue.ResolvedHitSlots).Distinct(), Is.EquivalentTo(new[] { 2, 3, 4 }));
        Assert.That(encounter.Party.Take(2).All(member => member.Status != "光翼已承接"), Is.True);
        Assert.That(new[] { 2, 3, 4 }.All(slot => encounter.Party[slot].Status == "光翼已承接"), Is.True);
        var puddles = encounter.Hazards.Where(hazard => hazard.ActionId == 25370).ToArray();
        Assert.That(puddles.Select(hazard => hazard.BaitedSlot), Is.EquivalentTo(new[] { 2, 3, 4 }));
        Assert.That(puddles.All(hazard => Math.Abs(hazard.Resolve - at - 2.5f) < .001f), Is.True);
        foreach (var puddle in puddles)
            Assert.That(Rules.Vec2.Distance(puddle.Origin, encounter.Party[puddle.BaitedSlot].Position), Is.LessThan(.001f));
        Assert.That(encounter.Failures.Any(failure => failure.Slot == 4 && failure.Reason == "光翼诱导：命中"), Is.True);
        Until(encounter, at + 5.05f);
        Assert.That(new[] { 2, 3, 4 }.All(slot => encounter.Failures.Any(failure => failure.Slot == slot && failure.Reason == "重复承接光翼")), Is.True);
    }

    [Test]
    public void APlayerCaughtInBothConesFailsTwiceHitButProducesOnePuddleForThatWave()
    {
        var encounter = Encounter(Rules.Phase.P1PureHeart);
        encounter.Party[0].Position = new(-9, 4);
        encounter.Party[1].Position = new(-8, 6);
        Until(encounter, 19.55f);
        Assert.That(encounter.Cues.Where(cue => cue.ActionId == 25369).SelectMany(cue => cue.ResolvedHitSlots).Count(slot => slot == 0), Is.EqualTo(2));
        Assert.That(encounter.Failures.Any(failure => failure.Slot == 0 && failure.Reason == "重复承接光翼"), Is.True);
        Assert.That(encounter.Hazards.Count(hazard => hazard.ActionId == 25370 && hazard.BaitedSlot == 0), Is.EqualTo(1));
    }

    [Test]
    public void DeadPlayersAreNotBaitTargetsAndOutOfRangePlayersGainNoFalseHitState()
    {
        var encounter = Encounter(Rules.Phase.P1PureHeart);
        encounter.Party[0].Position = new(-10, 0); encounter.Party[0].Alive = false;
        Until(encounter, 19.55f);
        var wings = encounter.Cues.Where(cue => cue.ActionId == 25369).ToArray();
        Assert.That(wings, Has.Length.EqualTo(2));
        Assert.That(wings.All(cue => cue.TargetSlot != 0 && cue.ResolvedHitSlots.Length == 0), Is.True);
        Assert.That(encounter.Hazards.Any(hazard => hazard.ActionId == 25370), Is.False);
        Assert.That(encounter.Party.All(member => member.Status != "光翼已承接"), Is.True);
    }
}
