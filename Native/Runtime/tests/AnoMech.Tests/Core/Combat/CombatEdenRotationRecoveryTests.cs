using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void EdenReaperProjectsThePvePerfectioStatusOnlyInItsOwnProfile()
    {
        var data = CombatJobNativeData.LoadEmbedded();
        var original = data.Status("RPR", "PERFECTIO_PARATA");
        var eden = data.WithEdenRecordedParty100().WithJobFollowUps("RPR");
        Assert.That(eden.Status("RPR", "PERFECTIO_PARATA"), Is.EqualTo((ushort)3860));
        Assert.That(eden.Status("RPR", "PERFECTIO_OCCULTA"), Is.EqualTo((ushort)3859));
        Assert.That(data.WithJobFollowUps("RPR").Status("RPR", "PERFECTIO_PARATA"), Is.EqualTo(original));
    }

    [TestCase("NIN", 2247u, 2240u, 2242u)]
    [TestCase("RPR", 24386u, 24373u, 24374u)]
    public void EdenDelayedRangedFillerRechecksTheLiveMeleeCombo(string job, uint ranged, uint opener, uint next)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Level100Rotation(job));
        AcceptPlayerPolicyAction(model, model.Actions(opener).Single(a => a.Ready), 51);
        model.Advance(3, false);
        var filler = model.Actions(ranged).Single(a => a.Ready);
        CombatJobModelAction? Replacement(bool close) => CombatJobActionPolicy.RecoverAttackGcd(
            model, ranged, filler, id => id == ranged || close && id == next, _ => true);
        Assert.That(Replacement(false), Is.Null);
        Assert.That(Replacement(true)?.ActionId, Is.EqualTo(next));
        Assert.That(Replacement(false), Is.Null);
    }

    [Test]
    public void EdenDancerRecoversAnUnaffordableDawnAndResolvesTransformedSaber()
    {
        var model = PlayerPolicyModel("DNC", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.DancerCombo100);
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 36985), Is.EqualTo(15989u));
        ushort sequence = 100;
        void Press(uint id)
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.Ready), ++sequence);
            model.Advance(id is >= 15999 and <= 16002 ? 1.25 : 3, false);
        }
        for (int i = 0; i < 10; i++) Press(15989);
        foreach (uint id in new uint[] { 15998, 15999, 16000, 16001, 16002, 16196 }) Press(id);
        Assert.That(model.Resource("ESPRIT_GAUGE"), Is.GreaterThanOrEqualTo(50));
        Assert.That(CombatJobActionPolicy.CurrentComboButton(model, 16005), Is.EqualTo(36985u));
    }

    [Test]
    public void EdenSummonerOnlyHoldsDemiForAnAdmittedPrimalOrRite()
    {
        var demi = new CombatJobModelAction("SUMMON_SOLAR_BAHAMUT", 36992, true, 0, 2.5f, 0, default, "spell");
        var ruin = demi with { Key = "RUIN_III", ActionId = 3579 };
        var rite = demi with { Key = "TOPAZ_RITE", ActionId = 25824 };
        Assert.That(CombatJobActionPolicy.HoldSummonerDemi([demi]), Is.EqualTo(new[] { demi }));
        Assert.That(CombatJobActionPolicy.HoldSummonerDemi([demi, ruin]), Is.EqualTo(new[] { demi, ruin }));
        Assert.That(CombatJobActionPolicy.HoldSummonerDemi([demi, rite]), Is.EqualTo(new[] { rite }));
    }
}
