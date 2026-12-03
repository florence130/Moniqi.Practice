using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrEyeDamageObservationTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(37)] [TestCase(73)]
    public void ScheduledMechanicsChangeOnlyRedEyeResourcesAndRestartRestoresThePreset(int seed)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frames(int count = 1) { for (var i = 0; i < count; i++) fake.Frame(1f / 60f, game.Tick); }
        var duty = new DsrControlDuty(game, () => true, () => true);
        duty.Enter(_ => { }); Frames(); duty.Start("P4Eyes", seed, _ => { }); Frames(4500);
        var scenario = (DsrScenario)game.ActiveScenario!;
        var applied = scenario.EyeFeedback.Where(e => e.State == "applied").ToArray();
        Assert.That(applied, Is.Not.Empty);
        Assert.That(applied.Any(e => e.ActionId is 26815 or 26817), Is.True,
            string.Join("; ", scenario.Encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId is 26815 or 26816 or 26817 or 26818)
                .Select(cue => $"orb{cue.ActionId}@{cue.At:F2} hits=[{string.Join(',', cue.ResolvedHitSlots ?? [])}]")
                .Concat(scenario.Encounter.Failures.Where(failure => failure.Reason.Contains("球")).Select(failure => failure.Reason))));
        Assert.That(applied.Any(e => e.ActionId == 26820), Is.True);
        var left = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 0x3141);
        var right = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 0x3142);
        Assert.That(3979000u - left.Health, Is.EqualTo(applied.Sum(e => (long)e.Applied)));
        Assert.That(right.Health, Is.EqualTo(2430304));
        var context = game.World.DamageContext;
        duty.Restart(8, _ => { }); Frames(12);
        var restarted = (DsrScenario)game.ActiveScenario!;
        Assert.That(restarted.EyeFeedback, Is.Empty);
        Assert.That(game.World.DamageContext, Is.Not.EqualTo(context));
        Assert.That(game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 0x3141).Health, Is.EqualTo(3979000));
        Assert.That(game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 0x3142).Health, Is.EqualTo(2430304));
        game.Leave(); Frames();
    }

    [Test]
    public void SameFrameHealAndTetherSwapKeepTheActualDamageSnapshot()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frames(int count = 1) { for (var i = 0; i < count; i++) fake.Frame(1f / 60f, game.Tick); }
        var duty = new DsrControlDuty(game, () => true, () => true);
        duty.Enter(_ => { }); Frames(); duty.Start("P4Eyes", 1, _ => { }); Frames(12);
        var scenario = (DsrScenario)game.ActiveScenario!;
        var observed = new List<DsrEyeDamageObservation>(); scenario.EyeDamageObserved += observed.Add;
        var target = game.World.Party.Get(0)!;
        var source = game.World.Children.OfType<SimEnemy>().First();
        var initialEyeHp = source.Health;
        var before = target.Health; var execution = Guid.NewGuid();
        target.AddStatus(2775, 30);
        target.ApplyDamage(1000, 26820, source: source, executionId: execution);
        target.ApplyHealing(1000); target.RemoveStatus(2775); target.AddStatus(2776, 30);
        game.World.SimEvents.Dispatch();
        var damage = observed.Single();
        Assert.That(target.Health, Is.EqualTo(before));
        Assert.That(damage.ObservedDamage, Is.EqualTo(1000));
        Assert.That(damage.TargetEntityId, Is.EqualTo(target.EntityId));
        Assert.That(damage.EyeActorKey, Is.EqualTo("LeftEyeP4"));
        Assert.That(damage.HealsEye, Is.False);
        Assert.That(damage.ActionId, Is.EqualTo(26820));
        Assert.That(damage.DamageSource?.Actor, Is.SameAs(source));
        Assert.That(damage.ExecutionId, Is.EqualTo(execution));
        Assert.That(damage.Context, Is.EqualTo(game.World.DamageContext));
        Assert.That(source.Health, Is.EqualTo(initialEyeHp));
        target.ApplyDamage(25, 26811, source: source); game.World.SimEvents.Dispatch();
        Assert.That(observed.Last().EyeActorKey, Is.EqualTo("RightEyeP4"));
        Assert.That(observed.Last().HealsEye, Is.True);
        Assert.That(source.Health, Is.EqualTo(initialEyeHp));
        game.Leave(); Frames();
    }

    [Test]
    public void OldPhaseAndEndedRunCannotReceiveQueuedDamageObservations()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frames(int count = 1) { for (var i = 0; i < count; i++) fake.Frame(1f / 60f, game.Tick); }
        var duty = new DsrControlDuty(game, () => true, () => true);
        duty.Enter(_ => { }); Frames(); duty.Start("P4Eyes", 1, _ => { }); Frames(12);
        var scenario = (DsrScenario)game.ActiveScenario!;
        var observed = new List<DsrEyeDamageObservation>(); scenario.EyeDamageObserved += observed.Add;
        var target = game.World.Party.Get(0)!; target.AddStatus(2775, 30);
        var context = game.World.DamageContext;
        target.ApplyDamage(10, 26820);
        game.World.SetDamageContext("P4Eyes"); game.World.SimEvents.Dispatch();
        Assert.That(observed, Is.Empty);
        Assert.That(game.World.DamageContext, Is.Not.EqualTo(context));
        target.ApplyDamage(10, 26820);
        scenario.OnRunEnd(game.World); game.World.SimEvents.Dispatch();
        Assert.That(observed, Is.Empty);
        Assert.That(game.World.DamageContext.Phase, Is.Empty);
        game.Leave(); Frames();
    }
}
