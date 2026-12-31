using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(80, 1972)]
    [TestCase(90, 1972)]
    [TestCase(100, 3836)]
    public void DeliriumStatusMatchesTheSyncedTraitWithoutChangingOtherModels(int level, int expected)
    {
        var data = CombatJobNativeData.LoadEmbedded();
        var original = data.Status("DRK", "DELIRIUM");
        var selected = data.WithPveFollowUps("DRK", level);
        Assert.That(selected.Status("DRK", "DELIRIUM"), Is.EqualTo(expected));
        Assert.That(data.Status("DRK", "DELIRIUM"), Is.EqualTo(original));
    }

    [Test]
    public void DarkKnightKeepsDeliriumForThreeMeleeGcdsAcrossDowntime()
    {
        var model = PlayerPolicyModel("DRK", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatDarkKnightActionPolicy.Level100);
        Assert.That(CombatDarkKnightActionPolicy.CanStartDelirium(model, false, 10.65), Is.False);
        Assert.That(CombatDarkKnightActionPolicy.CanStartDelirium(model, false, double.PositiveInfinity), Is.False);
        Assert.That(CombatDarkKnightActionPolicy.CanStartDelirium(model, false, 1.5), Is.True);
        Assert.That(CombatDarkKnightActionPolicy.CanStartDelirium(model, false, 9), Is.True);
        Assert.That(CombatDarkKnightActionPolicy.CanStartDelirium(model, true, double.PositiveInfinity), Is.True);
        AcceptPlayerPolicyAction(model, model.Actions(7390).Single(a => a.ActionId == 7390 && a.Ready), 100);
        model.Advance(9, false);
        ushort seq = 100;
        foreach (uint id in new uint[] { 36928, 36929, 36930 })
        {
            Assert.That(CombatDarkKnightActionPolicy.DeliriumWeaponskill(model, 3624), Is.Null, "Keep ranged uptime when melee cannot reach");
            var earned = CombatDarkKnightActionPolicy.DeliriumWeaponskill(model, 3617);
            Assert.That(earned?.ActionId, Is.EqualTo(id), "An ordinary attack slot must preserve the earned combo");
            AcceptPlayerPolicyAction(model, earned!, ++seq);
            model.Advance(2.6, false);
            Assert.That(results.Any(hit => hit.ActionId == id && hit.AppliedDelta > 0 && hit.TargetEntityId == target.EntityId), Is.True);
        }
        Assert.That(model.Resource("DELIRIUM"), Is.Zero);
        Assert.That(CombatDarkKnightActionPolicy.DeliriumWeaponskill(model, 3617), Is.Null);
    }
}
