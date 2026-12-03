using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class Level100HealingReferenceTests
{
    internal static CombatNumericProfile PublishedScholar => new("7.50",
        "Himenyan Biwaco Lodestone5678232, solo unsynced SCH i790; reference only",
        100, 440, 420, 2780, 6513, 158, 115, 237, 2713, 420, false, 1.3m);

    [Test] public void PublishedThousandNoncriticalPhysicksBracketTheReferenceWithoutClaimingNativeValidation()
    {
        var result = CombatSourceHealingCalculator.Calculate(450, PublishedScholar);
        Assert.That(result.Supported, Is.True, result.Reason);
        Assert.That(result.HealingMultiplier, Is.EqualTo(25.74m));
        Assert.That(result.Baseline, Is.EqualTo(34889));
        Assert.That(result.Minimum, Is.EqualTo(33842));
        Assert.That(result.Maximum, Is.EqualTo(35935));
        Assert.That(result.Minimum, Is.LessThanOrEqualTo(34883.15m));
        Assert.That(result.Maximum, Is.GreaterThanOrEqualTo(34883.15m));
        Assert.That(result.Minimum, Is.EqualTo(33842), "Published observed minimum");
        Assert.That(result.Maximum, Is.GreaterThanOrEqualTo(35933), "Observed maximum is not the theoretical upper bound");
        Assert.That(result.NativeValidated, Is.False);
    }

    [Test] public void DamageAttackCoefficientCannotReplaceHealingMainStatScaling()
    {
        var expected = Level100HealingReference.Calculate(450, PublishedScholar);
        Assert.That(Level100HealingReference.Calculate(450, PublishedScholar with { AttackPowerCoefficient = 190 }), Is.EqualTo(expected));
        Assert.That(Level90HealingCandidate.Calculate(450, PublishedScholar).Supported, Is.False);
    }

    [TestCase(90, 440, 420, 2780)] [TestCase(100, 390, 420, 2780)]
    [TestCase(100, 440, 400, 2780)] [TestCase(100, 440, 420, 1900)]
    public void MixedVersionConstantsAreRejected(int level, int main, int sub, int div)
    {
        var result = Level100HealingReference.Calculate(450, PublishedScholar with { Level = level, BaseMain = main, BaseSub = sub, LevelDiv = div });
        Assert.That(result.Supported, Is.False);
    }

    [Test] public void IncompleteHistoricalOrBelowBaseProfilesCannotBePromoted()
    {
        Assert.That(Level100HealingReference.Calculate(450, null).Supported, Is.False);
        Assert.That(Level100HealingReference.Calculate(450, PublishedScholar with { Source = "" }).Supported, Is.False);
        Assert.That(Level100HealingReference.Calculate(450, PublishedScholar with { HealingPowerMultiplier = 25.74m }).Supported, Is.False);
        Assert.That(Level100HealingReference.Calculate(450, PublishedScholar with { MainStat = 439 }).Supported, Is.False);
        Assert.That(Level100HealingReference.Calculate(0, PublishedScholar).Supported, Is.False);
        Assert.That(Level100HealingReference.Calculate(450, PublishedScholar with { Determination = 439 }).Supported, Is.False);
    }

    [TestCase(24u)] [TestCase(27u)] [TestCase(28u)] [TestCase(35u)]
    public void ExistingLevel90ProfilesRetainTheirOriginalResult(uint job)
    {
        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
        Assert.That(CombatSourceHealingCalculator.Calculate(500, preset!.Profile), Is.EqualTo(Level90HealingCandidate.Calculate(500, preset.Profile)));
    }

    [Test] public void ExistingLevel90TankKeepsThePriorReferenceOrder()
    {
        NpcCombatPresets.TryGet(21, out var preset);
        var basic = Level90HealingCandidate.Calculate(1200, preset!.Profile with { TenacityApplies = false });
        var result = CombatSourceHealingCalculator.Calculate(1200, preset.Profile);
        Assert.That(result.Supported, Is.True);
        Assert.That(result.Baseline, Is.EqualTo(19599));
        Assert.That(basic.Baseline, Is.EqualTo(18846));
    }
}
