using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruEncounterRulesTests
{
    private static FruEncounterRules Ice()
    {
        var run = new FruEncounterRules();
        run.PartyHit(new(EdenActor.Fatebreaker), uint.MaxValue);
        run.PartyHit(new(EdenActor.Usurper), 21_000_000);
        run.ConfirmAbsoluteZero(run.SnapshotAbsoluteZero());
        return run;
    }

    private static FruEncounterRules Both()
    {
        var run = Ice();
        for (int i = 0; i < 4; ++i) run.PartyHit(new(EdenActor.Light, i), uint.MaxValue);
        run.PartyHit(new(EdenActor.Veil), 1_639_217);
        run.ConfirmIcecrusher(1_256_902);
        run.PartyHit(new(EdenActor.Oracle), 25_176_494);
        run.ConfirmMemorysEnd(run.SnapshotMemorysEnd());
        return run;
    }

    [Test]
    public void FutureAndRepeatedActionsCannotSkipTheOpening()
    {
        var run = new FruEncounterRules();
        run.PartyHit(new(EdenActor.Pandora), uint.MaxValue);
        run.ConfirmMemorysEnd(run.SnapshotMemorysEnd());
        run.Resolve(40328);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Fatebreaker));
        run.Resolve(40128);
        run.PartyHit(new(EdenActor.Fatebreaker), uint.MaxValue);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Wipe));
        Assert.That(run.FailureAction, Is.EqualTo(40128));
    }

    [TestCase(5_030_246u, EdenPhase.Ice)]
    [TestCase(5_030_247u, EdenPhase.Wipe)]
    public void AbsoluteZeroReadsHpAtResolution(uint remaining, EdenPhase expected)
    {
        var run = new FruEncounterRules();
        run.PartyHit(new(EdenActor.Fatebreaker), uint.MaxValue);
        run.PartyHit(new(EdenActor.Usurper), 25_151_231 - remaining);
        run.Resolve(40224);
        uint chosen = run.SnapshotAbsoluteZero();
        run.ConfirmAbsoluteZero(chosen == 40333 ? 40334u : 40333u);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Usurper));
        run.ConfirmAbsoluteZero(chosen);
        Assert.That(run.Phase, Is.EqualTo(expected));
    }

    [Test]
    public void FourDistinctLightCrystalsReleaseTheVeilAndGaiaStrikesOnce()
    {
        var run = Ice();
        for (int i = 0; i < 3; ++i) run.PartyHit(new(EdenActor.Light, i), uint.MaxValue);
        run.PartyHit(new(EdenActor.Light, 0), uint.MaxValue);
        run.PartyHit(new(EdenActor.Light, 4), uint.MaxValue);
        Assert.That(run.PartyHit(new(EdenActor.Veil), uint.MaxValue), Is.Zero);
        run.PartyHit(new(EdenActor.Light, 3), uint.MaxValue);
        run.ConfirmIcecrusher(1_256_902);
        run.ConfirmIcecrusher(1_256_902);
        Assert.That(run.Health(new(EdenActor.Veil)), Is.EqualTo(1_256_903));
        run.Resolve(40259);
        Assert.That(run.FailureAction, Is.EqualTo(40259));
    }

    [Test]
    public void IcecrusherCastAloneCannotDamageTheVeilOrEraseDarkCrystalHistory()
    {
        var run = Ice();
        for (int i = 0; i < 4; ++i) run.PartyHit(new(EdenActor.Light, i), uint.MaxValue);
        run.PartyHit(new(EdenActor.Dark, 2), uint.MaxValue);
        run.PartyHit(new(EdenActor.Dark, 2), uint.MaxValue);
        run.Resolve(40121);
        Assert.That(run.Health(new(EdenActor.Veil)), Is.EqualTo(2_513_805));
        run.PartyHit(new(EdenActor.Veil), uint.MaxValue);
        Assert.That(run.DarkCrystalsDestroyed, Is.EqualTo(1));
    }

    [TestCase(6_181_888u, EdenPhase.Both)]
    [TestCase(6_181_889u, EdenPhase.Wipe)]
    public void MemorysEndReadsHpAtResolution(uint remaining, EdenPhase expected)
    {
        var run = Ice();
        for (int i = 0; i < 4; ++i) run.PartyHit(new(EdenActor.Light, i), uint.MaxValue);
        run.PartyHit(new(EdenActor.Veil), uint.MaxValue);
        run.PartyHit(new(EdenActor.Oracle), 30_909_445 - remaining);
        run.Resolve(40300);
        uint chosen = run.SnapshotMemorysEnd();
        run.ConfirmMemorysEnd(chosen == 40335 ? 40336u : 40335u);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Oracle));
        run.ConfirmMemorysEnd(chosen);
        Assert.That(run.Phase, Is.EqualTo(expected));
    }

    [TestCase(597_193u, false)]
    [TestCase(597_194u, true)]
    public void MornAfahChecksBothHealthBars(uint damage, bool overLimit)
    {
        var run = Both();
        run.PartyHit(new(EdenActor.JointOracle), damage);
        uint oracle = run.Health(new(EdenActor.JointOracle)), usurper = run.Health(new(EdenActor.JointUsurper));
        Assert.That(FruEncounterRules.MornAfahOverLimit(usurper, oracle), Is.EqualTo(overLimit));
        Assert.That(FruEncounterRules.MornAfahOverLimit(oracle, usurper), Is.EqualTo(overLimit));
        run.Resolve(40250);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Both));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void BothDeathsNeedASurvivingFragment(bool saveFragment)
    {
        var run = Both();
        Assert.That(run.PartyHit(new(EdenActor.Fragment), uint.MaxValue), Is.Zero);
        run.FragmentHit(saveFragment ? 195_430u : uint.MaxValue);
        run.PartyHit(new(EdenActor.JointOracle), uint.MaxValue);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Both));
        run.PartyHit(new(EdenActor.JointUsurper), uint.MaxValue);
        Assert.That(run.BothDefeated, Is.True);
        run.Resolve(40232);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Both));
        run.Resolve(40231);
        run.Resolve(40232);
        if (!saveFragment)
        {
            Assert.That(run.Phase, Is.EqualTo(EdenPhase.Both));
            run.Resolve(40263);
        }
        Assert.That(run.Phase, Is.EqualTo(saveFragment ? EdenPhase.Pandora : EdenPhase.Wipe));
        if (!saveFragment) Assert.That(run.FailureAction, Is.EqualTo(40263));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ParadiseLostShowCastAllowsDamageUntilLethalHelperResolves(bool killsInTime)
    {
        var run = Both();
        run.PartyHit(new(EdenActor.JointUsurper), uint.MaxValue);
        run.PartyHit(new(EdenActor.JointOracle), uint.MaxValue);
        run.Resolve(40231);
        run.Resolve(40232);
        run.Resolve(40327);
        if (killsInTime) run.PartyHit(new(EdenActor.Pandora), 48_541_857);
        run.Resolve(40328);
        run.PartyHit(new(EdenActor.Pandora), uint.MaxValue);
        Assert.That(run.Phase, Is.EqualTo(killsInTime ? EdenPhase.Clear : EdenPhase.Wipe));
    }
}
