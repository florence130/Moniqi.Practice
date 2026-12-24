using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;

namespace AnoMech.Tests;

public sealed class TopOpeningTests
{
    [Test]
    public void ReadyCancelRetryAndExitUseOneLocalStay()
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true, EventTimeScale = .5f };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        void Frames(int count) { for (var i = 0; i < count; ++i) fake.Frame(.05f, game.Tick); }
        var duty = new TopControlDuty(game);
        ControlOutcome? receipt = null;
        void Confirm(ControlOutcome result) => receipt = result;
        duty.Enter("TopRun.P6", Confirm);
        Assert.That(receipt?.Succeeded, Is.False);
        Assert.That(game.Zone, Is.Null);
        duty.Start(TopControlDuty.Opening, 635, Confirm);
        Assert.That(receipt?.Succeeded, Is.False);
        duty.Enter(Confirm);
        Frames(3);
        Assert.That(receipt?.Succeeded, Is.True, receipt?.Message);
        Assert.That(game.World.Waymarks.Current.Count, Is.EqualTo(8));
        duty.Start(TopControlDuty.Opening, 635, Confirm);
        Frames(4);
        Assert.That(receipt?.Succeeded, Is.True, receipt?.Message);
        Assert.That(game.World.Party.AllMembers().Count(), Is.EqualTo(8));
        Assert.That(game.CanPull, Is.True);
        var first = game.Opening!.Parameters;
        Assert.That(((ICombatEncounter90)first.Scenario).Sync, Is.EqualTo(CombatJobSync.Standalone));
        Assert.That(game.BeginCountdown(_ => Assert.Fail("Cancelled countdown launched")), Is.True);
        Frames(80);
        Assert.That(PullCountdown.Remaining(game), Is.EqualTo(11).Within(.1));
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Frames(350);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(TopControlDuty.Opening));
        var prepared = game.Opening;
        duty.Jump("invalid", 92, Confirm);
        Assert.That(receipt?.Succeeded, Is.False);
        Assert.That(game.Opening, Is.SameAs(prepared));
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Frames(298);
        Assert.That(game.ActiveScenario, Is.Null);
        Frames(5);
        var run = (TopRun)game.ActiveScenario!;
        Assert.That(run, Is.Not.SameAs(first.Scenario));
        Assert.That(game.World.Party.ActionLevelCap, Is.EqualTo(90));
        Assert.That(game.Events.Elapsed, Is.LessThan(.3f));
        Frames(1130);
        var objects = game.World.Children.Where(c => c is SimEventObject or SimTether or SimEnemy).ToArray();
        Assert.That(objects.OfType<SimTower>().Count(), Is.EqualTo(4));
        Assert.That(objects.OfType<SimTether>().Count(), Is.EqualTo(2));
        var originalWaves = run.State!.Waves;
        game.World.Party.WipeAllPlayers(1, "Opening test");
        Frames(260);
        Assert.That(game.CanPull, Is.True);
        Assert.That(run.Boss, Is.Null);
        Assert.That(objects.All(c => !c.IsActive), Is.True);
        Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(635));
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Frames(304);
        var retry = (TopRun)game.ActiveScenario!;
        Assert.That(retry, Is.Not.SameAs(run));
        Assert.That(retry.State!.Waves, Is.EqualTo(originalWaves));
        duty.Restart(772, Confirm);
        Frames(4);
        Assert.That(receipt?.Succeeded, Is.True, receipt?.Message);
        Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(772));
        Assert.That(retry.Boss, Is.Null);
        game.Leave();
        Frames(4);
        Assert.That(game.Zone, Is.Null);
        Assert.That(duty.OwnsCurrentSession || game.ReturnToLocalOpening(), Is.False);
        Assert.That(game.World.Party.ActionLevelCap, Is.Null);
    }
}
