using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrControlDutyTests
{
    [Test]
    public void ExplicitRouteProfileSurvivesRestartAndFailedSelectionWhileOldJumpSelectsLegacy()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        var duty = new DsrControlDuty(game, () => true, () => true);
        const string selected = "P2Thordan:PinnedAsuRoutes";
        ControlOutcome? outcome = null;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        Assert.That(duty.Describe().phases.Any(p => p.id == selected && p.available), Is.True);
        duty.Enter(value => outcome = value); Frame();
        duty.Start(selected, 7, value => outcome = value); Frame();
        Assert.That(outcome?.Succeeded, Is.True);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(selected));
        Assert.That(((DsrScenario)game.ActiveScenario!).Encounter.SanctityProfile,
            Is.EqualTo(AnoMech.Scenarios.Dsr.Rules.SanctityRouteProfile.PinnedAsuRoutes));
        var original = game.ActiveScenario;
        duty.Start("P2Thordan:Unknown", 8, value => outcome = value); Frame();
        Assert.That(outcome?.Succeeded, Is.False);
        Assert.That(game.ActiveScenario, Is.SameAs(original));
        duty.Restart(9, value => outcome = value); Frame();
        Assert.That(outcome?.Succeeded, Is.True);
        Assert.That(game.ActiveScenario, Is.Not.SameAs(original));
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(selected));
        Assert.That(((DsrScenario)game.ActiveScenario!).Encounter.SanctityProfile,
            Is.EqualTo(AnoMech.Scenarios.Dsr.Rules.SanctityRouteProfile.PinnedAsuRoutes));
        duty.Jump("P2Thordan", 10, value => outcome = value); Frame();
        Assert.That(outcome?.Succeeded, Is.True);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo("P2Thordan"));
        Assert.That(((DsrScenario)game.ActiveScenario!).Encounter.SanctityProfile,
            Is.EqualTo(AnoMech.Scenarios.Dsr.Rules.SanctityRouteProfile.LegacyPractice));
        duty.Restart(11, value => outcome = value); Frame();
        Assert.That(outcome?.Succeeded, Is.True);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo("P2Thordan"));
        game.Leave(); Frame();
        Assert.That(duty.OwnsCurrentSession, Is.False);
    }

    [Test]
    public void ExplicitlyDisabledPresetsStillPermitEntryOnly()
    {
        FakeGame.Install(); using var game = new Game();
        var duty = new DsrControlDuty(game, () => true, () => false);
        Assert.That(duty.Describe().available, Is.True);
        Assert.That(duty.Describe().phases.All(phase => !phase.available), Is.True);
        ControlOutcome? result = null;
        duty.Start("P1Knights", 7, value => result = value);
        Assert.That(result?.Succeeded, Is.False);
        Assert.That(game.ActiveScenario, Is.Null);
    }

    [Test]
    public void ExperimentalAvailabilityDoesNotClaimFullValidation()
    {
        FakeGame.Install(); using var game = new Game();
        var duty = new DsrControlDuty(game, () => true);
        Assert.That(duty.Describe().phases.All(phase => phase.available && phase.validation.Contains("实验")), Is.True);
        Assert.That(DsrDuty.NativeValidated, Is.False);
        Assert.That(DsrDuty.FullDutyReady, Is.False);
    }

    [Test]
    public void UncalibratedDefaultRejectsWithoutEntering()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        var duty = new DsrControlDuty(game);
        ControlOutcome? outcome = null;
        duty.Enter(result => outcome = result);
        Assert.That(outcome?.Succeeded, Is.False);
        Assert.That(duty.Describe().available, Is.False);
        Assert.That(fake.Zone.IsActive, Is.False);
    }

    [Test]
    public void AllowedHeadlessStayRunsRestartsAndJumpsWithoutReentering()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        var duty = new DsrControlDuty(game, () => true, () => true);
        ControlOutcome? result = null;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(value => result = value); Frame();
        Assert.That(result?.Succeeded, Is.True);
        duty.Start("P2Thordan", 7, value => result = value); Frame();
        Assert.That(result?.Succeeded, Is.True);
        var first = game.ActiveScenario;
        duty.Restart(8, value => result = value); Frame();
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(game.ActiveScenario, Is.Not.SameAs(first));
        duty.Jump("P7DragonKing", 9, value => result = value); Frame();
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo("P7DragonKing"));
        Assert.That(fake.UserActions.SessionStarts, Is.EqualTo(1));
        Assert.That(fake.UserActions.ScenarioStarts, Is.EqualTo(3));
        game.Leave(); Frame();
        Assert.That(duty.OwnsCurrentSession, Is.False);
    }

    [Test]
    public void OnlyResolvedTankLbActionReachesCurrentRun()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 19;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(_ => { }); Frame();
        duty.Start("P4Rescue", 10, _ => { }); Frame();
        var scenario = (DsrScenario)game.ActiveScenario!;
        fake.UserActions.Act(new(PlayerActionStep.CastStarted, ActionType.Action, 199, 0)); Frame();
        Assert.That(scenario.Encounter.LimitBreakUsed, Is.False);
        fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Item, 199, 0)); Frame();
        Assert.That(scenario.Encounter.LimitBreakUsed, Is.False);
        fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 199, 0)); Frame();
        Assert.That(scenario.Encounter.LimitBreakUsed, Is.True);
        duty.Restart(11, _ => { }); Frame();
        var restarted = (DsrScenario)game.ActiveScenario!;
        Assert.That(restarted.Encounter.LimitBreakUsed, Is.False);
        game.Leave(); Frame();
        fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 199, 0)); Frame();
        Assert.That(restarted.Encounter.LimitBreakUsed, Is.False);
    }
}

