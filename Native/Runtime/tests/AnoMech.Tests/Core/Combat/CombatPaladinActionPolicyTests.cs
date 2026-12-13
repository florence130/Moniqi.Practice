using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void PaladinCompletesItsEarnedBladesAcrossUnrelatedRecordedSlots()
    {
        var model = PlayerPolicyModel("PLD", new ObserveTransport(transport), level: 100, rotationProfile: CombatPaladinActionPolicy.Level100);
        ushort sequence = 50;
        void Use(uint button)
        {
            var action = model.Actions(button).First(row => row.ActionId == button && row.Ready);
            AcceptPlayerPolicyAction(model, action, ++sequence);
            model.Advance(3, false);
        }
        Use(9);
        Use(36921);
        foreach (var (planned, expected) in new (uint, uint)[] { (15, 16459), (9, 25748), (3539, 25749), (16460, 25750) })
        {
            var denied = CombatPaladinActionPolicy.SelectWeaponskill(model, planned, null, _ => false);
            Assert.That(denied, Is.Null);
            var selected = CombatPaladinActionPolicy.SelectWeaponskill(model, planned, null, _ => true);
            Assert.That(selected?.ActionId, Is.EqualTo(expected));
            Use(expected);
        }
        Assert.That(model.Resource("BLADE_OF_HONOR_READY"), Is.EqualTo(1));
        Assert.That(results.Any(hit => hit.ActionId == 25750 && hit.TargetEntityId == target.EntityId && hit.AppliedDelta > 0), Is.True);
    }
}
