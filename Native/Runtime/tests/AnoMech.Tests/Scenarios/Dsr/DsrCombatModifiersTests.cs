using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed class DsrCombatModifiersTests
{
    [TestCase((ushort)297)] [TestCase((ushort)1918)] [TestCase((ushort)2607)] [TestCase((ushort)2608)] [TestCase((ushort)2609)]
    public void HealerBarriersDoNotBlockExistingOutgoingActionsOrFriendlyHealing(ushort status)
    {
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([status]),Is.True);
        Assert.That(DsrCombatModifiers.FriendlyHealingTargetContextKnown([status]),Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([status,49]),Is.False);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([],[status]),Is.False);
    }
    [TestCase("Red", "LeftEyeP4", false)]
    [TestCase("Blue", "RightEyeP4", true)]
    public void EyeDamageReportsActualHpLossWithoutChangingTheEye(string colour, string eye, bool healing)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        var duty = new DsrControlDuty(game, () => true);
        duty.Enter(_ => { }); Frame(); duty.Start("P4Eyes", 7, _ => { }); Frame();
        var scenario = (DsrScenario)game.ActiveScenario!;
        scenario.Encounter.Party[0].EyeColor = colour; Frame();
        var observed = new List<DsrEyeDamageObservation>(); scenario.EyeDamageObserved += observed.Add;
        var before = game.World.Children.OfType<SimEnemy>().Sum(actor => (long)actor.Health);
        var source = game.World.Party.Get(0)!;
        Assert.That(source.ApplyDamage(100, 26820), Is.EqualTo(100)); Frame();
        Assert.That(observed, Has.Count.EqualTo(1));
        Assert.That(observed[0], Is.EqualTo(new DsrEyeDamageObservation(source.EntityId, 100, eye, healing,
            26820, null, null, game.World.DamageContext)));
        Assert.That(game.World.Children.OfType<SimEnemy>().Sum(actor => (long)actor.Health), Is.EqualTo(before));
        game.Leave(); Frame();
    }

    [Test]
    public void OnlyReviewedNeutralStatusesAreAllowedWithoutDiscardingUnknownModifiers()
    {
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([2775, 2776, 2777]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([2775, 49]), Is.False);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([2896]), Is.False);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([1204, 158, 1871, 1895]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([1871, 1895]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([1204, 158]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([1871, 49]), Is.False);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([2775]), Is.False);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([1191,1457]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([1193]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([1191,1457]), Is.False);
        Assert.That(DsrCombatModifiers.FriendlyHealingTargetContextKnown([1191,1457,158]), Is.True);
        Assert.That(DsrCombatModifiers.FriendlyHealingTargetContextKnown([1193]), Is.False);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([1871,1895],[158,1204]), Is.True);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([1193],[]), Is.False);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([],[1191,1457]), Is.False);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([49],[]), Is.False);
    }

    [Test]
    public void FreecureChangesOnlyMpCostAndDoesNotHideOtherUnknownModifiers()
    {
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([155]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryTargetContextKnown([155]), Is.True);
        Assert.That(DsrCombatModifiers.FriendlyHealingTargetContextKnown([155]), Is.True);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([155], [155]), Is.True);
        Assert.That(DsrCombatModifiers.OrdinaryOutgoingContextKnown([155, 49]), Is.False);
        Assert.That(DsrCombatModifiers.FriendlyHealingTargetContextKnown([155, 49]), Is.False);
        Assert.That(DsrCombatModifiers.ProbeIncomingContextKnown([155], [155, 49]), Is.False);
    }
}
