using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class SupportPolicyTests
{
    [TestCase(24u, "AFFLATUS_RAPTURE MEDICA_II MEDICA", "TETRAGRAMMATON AFFLATUS_SOLACE CURE_II CURE REGEN")]
    [TestCase(28u, "INDOMITABILITY WHISPERING_DAWN SUCCOR", "EXCOGITATION LUSTRATE PHYSICK")]
    [TestCase(33u, "CELESTIAL_OPPOSITION ASPECTED_HELIOS HELIOS",
        "EXALTATION ESSENTIAL_DIGNITY CELESTIAL_INTERSECTION ASPECTED_BENEFIC BENEFIC_II BENEFIC")]
    [TestCase(40u, "IXOCHOLE HOLOS PHYSIS_II PROGNOSIS", "DRUOCHOLE TAUROCHOLE DIAGNOSIS")]
    public void OnlyAnUnreservedGroupWindowCanFallBackToADirectHeal(uint job, string group, string direct)
    {
        Assert.That(HealingPriorities.For(job, true, false), Is.EqualTo(group.Split(' ')));
        Assert.That(HealingPriorities.For(job, true, true), Is.EqualTo((group + " " + direct).Split(' ')));
        Assert.That(HealingPriorities.For(job, false, true), Is.EqualTo(direct.Split(' ')));
        Assert.That(HealingPriorities.For(job, false, false), Is.EqualTo(direct.Split(' ')));
    }

    [Test]
    public void OtherJobsDoNotInheritAHealerFallback()
    {
        Assert.That(HealingPriorities.For(25, true, true), Is.Empty);
        Assert.That(HealingPriorities.For(25, false, true), Is.Empty);
    }

    [Test]
    public void ReservationStopsFallbackWithoutReportingACast()
    {
        Assert.That(SupportDecision.FromPlan(null).Complete, Is.False);
        Assert.That(SupportDecision.Wait.Complete, Is.True);
        Assert.That(SupportDecision.Wait.Plan, Is.Null);
    }
}
