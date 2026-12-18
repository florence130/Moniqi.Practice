using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("HIGH_JUMP")]
    [TestCase("DRAGONFIRE_DIVE")]
    [TestCase("STARDIVER")]
    public void DragonsongRequiredTravelHoldsDragoonJumpsWithoutSpendingThemOrBlockingLegalDamage(string jump)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        if (jump == "STARDIVER")
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "GEIRSKOGUL"), 1);
            model.Advance(1, false);
        }
        bool Held(CombatJobModelAction a) => a.Key != jump && a.Key != "TRUE_THRUST";
        var before = model.Snapshot.GetRawText();
        Assert.That(PlayerPolicyAction(model, Held)?.Key, Is.EqualTo("TRUE_THRUST"));
        Assert.That(PlayerPolicyAction(model, a => a.Key != jump)?.Key, Is.EqualTo(jump));
        var moving = CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target,
            model.NativeMetadata, Held, movementRequired: true);
        Assert.That(moving?.Key, Is.EqualTo("TRUE_THRUST"));
        Assert.That(CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target,
            model.NativeMetadata, a => a.Key != jump, movementRequired: true), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(PlayerPolicyAction(model, a => a.Key != jump)?.Key, Is.EqualTo(jump));
    }
}
