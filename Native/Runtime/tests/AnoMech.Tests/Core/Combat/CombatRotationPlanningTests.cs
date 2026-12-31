using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void WarriorRotationPlanRejectsOtherLevelContracts(int level)
    {
        var model = PlayerPolicyModel("WAR", new ObserveTransport(transport), level);
        Assert.Throws<InvalidOperationException>(() => CombatWarrior90Rotation.Select(
            CombatWarrior90Rotation.Profile90, model, model.NativeMetadata));
    }

    [Test]
    public void WarriorRotationPlanHonorsCallerHoldsWithoutSpendingOriginalResources()
    {
        var model = PlayerPolicyModel("WAR", new ObserveTransport(transport));
        var before = model.Snapshot.GetRawText();
        Assert.That(CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90, model, model.NativeMetadata, _ => true), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [TestCase(32f, "STORMS_EYE")]
    [TestCase(0f, "STORMS_PATH")]
    public void WarriorRefreshesTempestForThordanReturn(float away, string expected)
    {
        var model = PlayerPolicyModel("WAR", new ObserveTransport(transport));
        ushort sequence = 1;
        foreach (var key in new[] { "HEAVY_SWING", "MAIM", "STORMS_EYE", "HEAVY_SWING", "MAIM" })
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == key), sequence++);
            model.Advance(2.5, false);
        }
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P2", DowntimeIn: 8, UntargetableDuration: away));
        var next = CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90, model, model.NativeMetadata);
        Assert.That(next?.Key, Is.EqualTo(expected));
    }

    [Test]
    public void WarriorRotationKeepsOneOnslaughtChargeAndHoldsTheOriginalMovementLock()
    {
        var model = PlayerPolicyModel("WAR", new ObserveTransport(transport));
        ushort sequence = 10;
        foreach (var key in new[] { "HEAVY_SWING", "MAIM", "STORMS_EYE", "HEAVY_SWING" })
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == key), sequence++);
            model.Advance(key == "HEAVY_SWING" && sequence == 14 ? .8 : 2.5, false);
        }
        CombatJobModelAction? Choose(bool moving) => CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90,
            model, model.NativeMetadata, a => a.Key != "ONSLAUGHT", moving);
        Assert.That(Choose(true), Is.Null);
        var action = Choose(false);
        Assert.That(action?.Key, Is.EqualTo("ONSLAUGHT"));
        AcceptPlayerPolicyAction(model, action!, sequence++);
        Assert.That(P1OriginalInputLock(model), Is.EqualTo(.8).Within(.00001));
        model.Advance(.8, false);
        action = Choose(false);
        Assert.That(action?.Key, Is.EqualTo("ONSLAUGHT"));
        AcceptPlayerPolicyAction(model, action!, sequence++);
        model.Advance(.8, false);
        Assert.That(Choose(false), Is.Null, "The remaining original charge is reserved for travel.");
    }

    [TestCase("P3", 7f, false, true)]
    [TestCase("P6", 7f, false, true)]
    [TestCase("P3", 7f, true, false)]
    [TestCase("P3", .5f, false, false)]
    [TestCase("P2", 7f, false, false)]
    public void NidhoggLastChargeNeedsAStationaryFinishingWeave(string phase, float left, bool moving, bool spend)
    {
        var model = PlayerPolicyModel("WAR", new ObserveTransport(transport));
        ushort sequence = 1;
        void Press(string key, double wait)
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == key), sequence++);
            model.Advance(wait, false);
        }
        Press("HEAVY_SWING", 2.5);
        Press("MAIM", 2.5);
        Press("STORMS_EYE", .8);
        Press("ONSLAUGHT", .8);
        Press("ONSLAUGHT", 1.1);
        Press("HEAVY_SWING", .8);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase, DowntimeIn: left));
        var selected = CombatWarrior90Rotation.Select(CombatWarrior90Rotation.Profile90, model, model.NativeMetadata,
            a => a.Key != "ONSLAUGHT", moving);
        Assert.That(selected?.Key, Is.EqualTo(spend ? "ONSLAUGHT" : null));
    }

    [TestCase("P3", 2f, true)]
    [TestCase("P6", 2f, true)]
    [TestCase("P3", 6f, false)]
    [TestCase("P2", 2f, false)]
    public void NidhoggFinalPitchCanSpendOneStackBeforeTheSongEnds(string phase, float left, bool spend)
    {
        var model = BardWithPitchStacks(1, 25);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase, DowntimeIn: left));
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "BURST_SHOT"), 3300);
        model.Advance(.8, false);
        var selected = CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target,
            model.NativeMetadata, a => a.Key != "PITCH_PERFECT");
        Assert.That(selected?.Key, Is.EqualTo(spend ? "PITCH_PERFECT" : null));
    }

    [TestCase("P3")]
    [TestCase("P6")]
    public void MissingBardPoisonsUseSeparateGcdsOnTheSameTarget(string phase)
    {
        var model = PlayerPolicyModel("BRD", new ObserveTransport(transport));
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase, DowntimeIn: 60f));
        CombatJobModelAction? Select(Func<CombatJobModelAction, bool>? held = null) =>
            CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target, model.NativeMetadata, held);
        Assert.That(Select(a => a.ActionId == 7407)?.ActionId, Is.Not.EqualTo(7407));
        var storm = Select();
        Assert.That(storm?.ActionId, Is.EqualTo(7407));
        AcceptPlayerPolicyAction(model, storm!, 1);
        model.Advance(2.5, false);
        Assert.That(Select()?.ActionId, Is.EqualTo(7406));
    }

    [Test]
    public void SelectedBardRefreshesOnlyTheChosenTargetsTwoOriginalDotsWithOneGcd()
    {
        var model = PlayerPolicyModel("BRD", new ObserveTransport(transport));
        AcceptPlayerPolicyAction(model, model.Actions(7406).Single(a => a.Key == "CAUSTIC_BITE"), 1);
        model.Advance(2.5, false);
        AcceptPlayerPolicyAction(model, model.Actions(7407).Single(a => a.Key == "STORMBITE"), 2);
        for (var second = 0; second < 41; second++) model.Advance(1, false);
        var caustic = model.HostileEffectRemaining("CAUSTIC_BITE", target);
        var storm = model.HostileEffectRemaining("STORMBITE", target);
        Assert.That(caustic, Is.InRange(.01, 3.2));
        Assert.That(storm, Is.GreaterThan(0));
        var before = model.Snapshot.GetRawText();
        var action = P1Action(model, 2);
        Assert.That(action?.Key, Is.EqualTo("IRON_JAWS"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(P1Action(model, 2, held: a => a.Key == "IRON_JAWS")?.Key, Is.Not.EqualTo("IRON_JAWS"));
        AcceptPlayerPolicyAction(model, action!, 3);
        Assert.That(P1OriginalGcdRemaining(model), Is.GreaterThan(2));
        model.Advance(.8, false);
        Assert.That(model.HostileEffectRemaining("CAUSTIC_BITE", target), Is.GreaterThan(44));
        Assert.That(model.HostileEffectRemaining("STORMBITE", target), Is.GreaterThan(44));
        var other = game.World.Children.OfType<AnoMech.Core.SimObjects.SimEnemy>().First(e => e != enemy);
        Assert.That(transport.TryBind(other, out var dotless), Is.True);
        for (var second = 0; second < 42; second++) model.Advance(1, false);
        Assert.That(model.HostileEffectRemaining("CAUSTIC_BITE", dotless!), Is.Zero);
        Assert.That(CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, dotless!, model.NativeMetadata)?.Key,
            Is.Not.EqualTo("IRON_JAWS"));
    }
}
