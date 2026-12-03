using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHyperdimensionalRulesTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(73)]
    public void SourceWavesMarkFourPlayersBeforeResolutionAndTheSecondWaveUsesTheirComplement(int seed)
    {
        var encounter = Create(seed); Advance(encounter, 37.8f);
        Assert.That(encounter.SourceHyperdimensionalMarkedSlots, Is.Empty);
        Advance(encounter, 38);
        var first = encounter.SourceHyperdimensionalMarkedSlots.ToArray();
        Assert.That(first, Has.Length.EqualTo(4));
        Assert.That(first.Distinct().Count(), Is.EqualTo(4));
        Assert.That(Enumerable.Range(0, 8).Where(slot => DsrPresentation.Plan(encounter, slot).Icon == 234), Is.EquivalentTo(first));
        Assert.That(encounter.Cues.Any(cue => cue.Kind == "CastStart" && cue.ActionId == 25302), Is.True);
        Assert.That(encounter.Hazards.Any(hazard => hazard.ActionId is 25303 or 25582), Is.False);
        Advance(encounter, 44.5f); Assert.That(encounter.SourceHyperdimensionalMarkedSlots, Is.Empty);
        Advance(encounter, 45);
        var second = encounter.SourceHyperdimensionalMarkedSlots.ToArray();
        Assert.That(second, Has.Length.EqualTo(4));
        Assert.That(second, Is.EquivalentTo(Enumerable.Range(0, 8).Except(first)));
        Advance(encounter, 52);
        var lines = encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId == 25303).ToArray();
        Assert.That(lines.Take(4).Select(cue => cue.TargetSlot), Is.EquivalentTo(first));
        Assert.That(lines.Skip(4).Select(cue => cue.TargetSlot), Is.EquivalentTo(second));
        Assert.That(encounter.SourceHyperdimensionalMarkedSlots, Is.Empty);
        encounter.Retry(); encounter.SetPaused(false); Advance(encounter, 38);
        Assert.That(encounter.SourceHyperdimensionalMarkedSlots, Is.EquivalentTo(first));
        encounter.SelectPhase(Phase.P2Thordan);
        Assert.That(encounter.SourceHyperdimensionalMarkedSlots, Is.Empty);
    }

    [TestCase(3, true)] [TestCase(4, false)]
    public void TheFourUnmarkedPlayersCanShareTheConeWithoutBeingDiagnosedAsAvoidableHits(int stackCount, bool expectFailure)
    {
        var encounter = Create(19); Advance(encounter, 42);
        var lines = encounter.Hazards.Where(hazard => hazard.ActionId == 25303).ToArray();
        var cone = encounter.Hazards.Single(hazard => hazard.ActionId == 25582);
        var unmarked = Enumerable.Range(0, 8).Except(lines.Select(hazard => hazard.TargetSlot))
            .OrderBy(slot => slot == cone.TargetSlot ? 0 : 1).ToArray();
        Assert.That(cone.RequiredCount, Is.EqualTo(4));
        Assert.That(cone.AllowedMask, Is.EqualTo(unmarked.Aggregate(0, (mask, slot) => mask | (1 << slot))));
        var origin = cone.Origin;
        for (var i = 0; i < lines.Length; ++i)
            encounter.SetPlayerPosition(lines[i].TargetSlot, origin + Vec2.Direction(-1f + i * .6f) * 12);
        for (var i = 0; i < unmarked.Length; ++i)
            encounter.SetPlayerPosition(unmarked[i], origin + Vec2.Direction(i < stackCount ? MathF.PI : 1.4f) * 10);
        Advance(encounter, 44.1f);
        var resolved = encounter.Cues.Single(cue => cue.Kind == "Resolve" && cue.ActionId == 25582);
        Assert.That(resolved.ResolvedHitSlots, Has.Length.EqualTo(stackCount));
        Assert.That(encounter.Failures.Any(failure => failure.Reason.StartsWith("超维斩扇形分摊")), Is.EqualTo(expectFailure));
        Assert.That(encounter.Failures.Any(failure => failure.Reason == "超维斩扇形诱导：命中"), Is.False);
    }

    [Test]
    public void LegacyProfileRetainsItsOriginalNoIconPath()
    {
        var encounter = new DsrEncounter(19) { ProtectedPractice = true, EnableNominalAutoAttacks = false };
        encounter.SetPaused(false); Advance(encounter, 42);
        Assert.That(encounter.SourceHyperdimensionalMarkedSlots, Is.Empty);
        Assert.That(Enumerable.Range(0, 8).Any(slot => DsrPresentation.Plan(encounter, slot).Icon == 234), Is.False);
        Assert.That(encounter.Hazards.Single(hazard => hazard.ActionId == 25582).RequiredCount, Is.EqualTo(1));
        var marked = encounter.Hazards.Where(hazard => hazard.ActionId == 25303).Select(hazard => hazard.TargetSlot);
        Assert.That(encounter.Hazards.Single(hazard => hazard.ActionId == 25582).TargetSlot,
            Is.EqualTo(Enumerable.Range(0, 8).Except(marked).Min()));
    }

    [Test]
    public void SourceConeBaitsAreReproducibleEligiblePlayersRatherThanTheFirstUnmarkedSlot()
    {
        var nonLowest = 0;
        foreach (var seed in Enumerable.Range(1, 32))
        {
            var encounter = Create(seed); Advance(encounter, 52);
            var firstTargets = Check(encounter);
            encounter.Retry(); encounter.SetPaused(false); Advance(encounter, 52);
            Assert.That(Check(encounter), Is.EqualTo(firstTargets));
        }
        Assert.That(nonLowest, Is.GreaterThan(0));

        int[] Check(DsrEncounter encounter)
        {
            var cones = encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId == 25582).ToArray();
            Assert.That(cones, Has.Length.EqualTo(2));
            foreach (var cone in cones)
            {
                var marked = encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId == 25303 &&
                    MathF.Abs(cue.AssociatedHazard.Resolve - cone.AssociatedHazard.Resolve) < .001f).Select(cue => cue.TargetSlot).ToArray();
                var eligible = Enumerable.Range(0, 8).Except(marked).ToArray();
                Assert.That(eligible, Has.Length.EqualTo(4));
                Assert.That(eligible, Does.Contain(cone.TargetSlot));
                if (cone.TargetSlot != eligible[0]) nonLowest++;
            }
            return cones.Select(cue => cue.TargetSlot).ToArray();
        }
    }

    private static DsrEncounter Create(int seed)
    {
        var encounter = new DsrEncounter(seed, sourcePureHeart: true) { ProtectedPractice = true, EnableNominalAutoAttacks = false };
        encounter.SetPaused(false); return encounter;
    }
    private static void Advance(DsrEncounter encounter, float at)
    {
        var budget = 5000;
        while (encounter.Time < at) { Assert.That(budget--, Is.Positive); encounter.Advance(.025f); }
    }
}
