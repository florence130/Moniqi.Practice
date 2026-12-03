using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void SelectedBlackMageKeepsTriplecastForMovementAndUsesAnActualLegalWeave()
    {
        var model = PlayerPolicyModel("BLM", new ObserveTransport(transport));
        PrepareBlackMage(model, "FIRE_III");
        AcceptPlayerPolicyAction(model, model.Actions(153).Single(a => a.Key == "THUNDER_III"), 6100);
        model.Advance(.8, false);
        CombatJobModelAction? Choose(bool moving) => CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
            model, target, model.NativeMetadata, a => a.Key != "TRIPLECAST", movementRequired: moving);
        var before = model.Snapshot.GetRawText();
        Assert.That(Choose(false), Is.Null);
        var triple = Choose(true);
        Assert.That(triple?.Key, Is.EqualTo("TRIPLECAST"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        AcceptPlayerPolicyAction(model, triple!, 6101);
        Assert.That(model.Resource("TRIPLECAST"), Is.EqualTo(3));
        model.Advance(.7, false);
        Assert.That(Choose(true), Is.Null, "Do not overwrite the remaining original Triplecast stacks.");
    }
}
