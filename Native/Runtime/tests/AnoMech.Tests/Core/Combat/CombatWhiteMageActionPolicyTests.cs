using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(90, false)]
    [TestCase(100, false)]
    [TestCase(100, true)]
    public void WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots(int level, bool owned)
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport), level: level,
            rotationProfile: owned ? CombatWhiteMageActionPolicy.Level100 : null);
        Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 25859), Is.EqualTo(owned ? 16535u : 25859u));
        Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 16534), Is.EqualTo(16534));
        Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 16532), Is.EqualTo(16532));
    }

    [TestCase("WHM", 25859u, 16532u)]
    [TestCase("SCH", 25865u, 16540u)]
    public void HealerDamageSpellReadsItsOwnEffectOnTheChosenTarget(string job, uint filler, uint periodic)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Level100Rotation(job));
        uint Select(uint planned, double? lifetime, bool stationary = true) =>
            CombatJobActionPolicy.HealerDamageSpell(model, planned, target, lifetime, stationary);
        Assert.That(Select(filler, 5), Is.EqualTo(filler));
        Assert.That(Select(filler, null), Is.EqualTo(periodic));
        AcceptPlayerPolicyAction(model, model.Actions(periodic).Single(a => a.ActionId == periodic && a.Ready), 51);
        model.Advance(3, false);
        Assert.That(Select(periodic, 30), Is.EqualTo(filler));
        Assert.That(Select(periodic, 30, false), Is.EqualTo(periodic));
        Assert.That(Select(16534, 30), Is.EqualTo(16534));
        model.Advance(26, false);
        Assert.That(Select(filler, 30), Is.EqualTo(periodic));
    }

    [Test]
    public void WhiteMageBloomsOnlyTheLastLilyForScheduledMisery()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.Level100Rotation("WHM"));
        ushort sequence = 60;
        void Use(uint id)
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), ++sequence);
            model.Advance(3, false);
        }
        Assert.That(CombatWhiteMageActionPolicy.CanBloomForMisery(model), Is.False);
        Use(16535);
        Use(16534);
        Assert.That(CombatWhiteMageActionPolicy.CanBloomForMisery(model), Is.False);
        Use(16534);
        Assert.That(CombatWhiteMageActionPolicy.CanBloomForMisery(model), Is.True);
        Use(16534);
        Assert.That(CombatWhiteMageActionPolicy.CanBloomForMisery(model), Is.False);
        Use(16535);
        Assert.That(model.Resource("BLOOD_LILY"), Is.Zero);
        Assert.That(results.Count(hit => hit.ActionId == 16535 && hit.TargetEntityId == target.EntityId && hit.AppliedDelta > 0), Is.EqualTo(2));
    }

    [Test]
    public void WhiteMageUsesEarnedGlareChargesInAnyAttackWindow()
    {
        var model = PlayerPolicyModel("WHM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatWhiteMageActionPolicy.Level100);
        AcceptPlayerPolicyAction(model, model.Actions(16535).Single(a => a.ActionId == 16535 && a.Ready), 39);
        model.Advance(3, false);
        Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 37009), Is.EqualTo(25859));
        var presence = model.Actions(136).Single(a => a.ActionId == 136 && a.Ready);
        AcceptPlayerPolicyAction(model, presence, 40);
        model.Advance(1, false);
        for (ushort i = 0; i < 3; i++)
        {
            Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 16534), Is.EqualTo(16534));
            Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 25859), Is.EqualTo(37009));
            AcceptPlayerPolicyAction(model, model.Actions(37009).Single(a => a.ActionId == 37009 && a.Ready), (ushort)(41 + i));
            model.Advance(3, false);
        }
        Assert.That(CombatWhiteMageActionPolicy.AttackButton(model, 37009), Is.EqualTo(25859));
        Assert.That(results.Count(hit => hit.ActionId == 37009 && hit.TargetEntityId == target.EntityId && hit.AppliedDelta > 0), Is.EqualTo(3));
    }
}
