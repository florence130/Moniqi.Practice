using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class FruControlDutyTests
{
    [Test]
    public void BothPickersShowTheSixAvailableOpeningsAndSavedIceEntry()
    {
        FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { EdenPracticeCheckpoint = "FruEncounterScenario.Ice" });
        Assert.That(PracticeEntry.Available(new FruControlDuty(game, developmentEntry: false).Describe()), Is.Empty);
        var duty = new FruControlDuty(game, developmentEntry: true).Describe();
        var entries = PracticeEntry.Available(duty);
        Assert.That(entries.Select(e => e.Id), Is.EqualTo(new[] { "FruEncounterScenario", "FruEncounterScenario.P2",
            "FruEncounterScenario.Ice", "FruEncounterScenario.P3", "FruEncounterScenario.P4", "FruEncounterScenario.P5",
            "FruEncounterScenario.ResumePractice" }));
        Assert.That(PracticeEntry.WithCustomSeed(duty, entries.Last().Id), Is.EqualTo(entries[2].Id));
        Assert.That(PracticeEntry.ForStage(duty.id, EdenPhase.Oracle.ToString()), Is.SameAs(entries[3]));
    }

    [Test]
    public void ReloadedLocalDevelopmentOptInExposesTheContinuousEntry()
    {
        FakeGame.Install();
        using var game = new Game();
        Assert.That(new Configuration().EnableEdenDevelopmentPractice, Is.False);
        var saved = System.Text.Json.JsonSerializer.Serialize(new Configuration { EnableEdenDevelopmentPractice = true });
        DalamudServices.Install(nameof(Plugin.Config), System.Text.Json.JsonSerializer.Deserialize<Configuration>(saved)!);
        var catalog = new FruControlDuty(game).Describe();
        Assert.That(catalog.phases.Single(p => p.id == nameof(FruEncounterScenario)).available, Is.True);
    }

    [Test]
    public void ConsoleEntryStartsEveryOriginalMechanicRestartsAndLeaves()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        var duty = new FruControlDuty(game, developmentEntry: false);
        var registry = new DutyRegistry();
        registry.Register(duty);
        ControlOutcome? result = null;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        var phases = registry.Find("fru")!.Describe().phases;
        var development = phases.Single(p => p.id == nameof(FruEncounterScenario));
        Assert.That(development.available, Is.False);
        Assert.That(phases.Count(p => p.available), Is.EqualTo(8));
        duty.Start(phases[0].id, 1, value => result = value);
        Assert.That(result?.Succeeded, Is.False);
        Assert.That(game.Zone, Is.Null);
        duty.Enter(value => result = value); Frame();
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(game.Zone, Is.SameAs(FruZone.Instance));
        Assert.That(registry.Active, Is.SameAs(duty));
        duty.Jump(development.id, 7, value => result = value);
        Assert.That(result?.Succeeded, Is.False);
        foreach (var phase in phases.Where(p => p.available))
        {
            duty.Jump(phase.id, 7, value => result = value); Frame();
            Assert.That(result?.Succeeded, Is.True, result?.Message);
            Assert.That(duty.CurrentPhaseId, Is.EqualTo(phase.id));
            Assert.That(game.ActiveScenario!.GetType().Namespace, Does.StartWith("AnoMech.Scenarios.Fru."));
        }
        var previous = game.ActiveScenario;
        duty.Start("Unknown", 8, value => result = value);
        Assert.That(result?.Succeeded, Is.False);
        Assert.That(game.ActiveScenario, Is.SameAs(previous));
        duty.Restart(9, value => result = value); Frame();
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(game.ActiveScenario, Is.Not.SameAs(previous));
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(phases.Last(p => p.available).id));
        Assert.That(fake.UserActions.SessionStarts, Is.EqualTo(1));
        Assert.That(fake.UserActions.ScenarioStarts, Is.EqualTo(9));
        game.Leave(); Frame();
        Assert.That(duty.OwnsCurrentSession, Is.False);
        Assert.That(registry.Active, Is.Null);
    }

    [Test]
    public void DevelopmentConsoleStartsAndRestartsTheRecommendedPartyAtPreparation()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new FruControlDuty(game, developmentEntry: true);
        string id = nameof(FruEncounterScenario);
        Assert.That(duty.Describe().phases.Single(p => p.id == id).available, Is.True);
        ControlOutcome? result = null;
        duty.Enter(value => result = value);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        duty.Start(id, 1079, value => result = value);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        var first = (FruEncounterScenario)game.ActiveScenario!;
        Assert.That(first.PartyPreparation, Is.True);
        for (int i = 0; i < 381; ++i) fake.Frame(.04f, game.Tick);
        Assert.That(first.DamageTargets.Single().BNpcBaseId, Is.EqualTo((uint)EdenActor.Fatebreaker));
        Assert.That(game.World.Party.AllMembers().Select(p => (int)p.Proxy!.ClassJob),
            Is.EquivalentTo(new[] { 32, 19, 24, 28, 30, 22, 31, 35 }));
        duty.Restart(1077, value => result = value);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(id));
        var restarted = (FruEncounterScenario)game.ActiveScenario!;
        Assert.That(restarted, Is.Not.SameAs(first));
        Assert.That(restarted.PartyPreparation, Is.True);
        Assert.That(restarted.DamageTargets, Is.Empty);
    }
    [Test]
    public void EarnedPhaseRestoresAsPracticeWithItsSavedSeedAcrossConsoleInstances()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var config = new Configuration();
        DalamudServices.Install(nameof(Plugin.Config), config);
        DalamudServices.Install(nameof(Plugin.Game), game);
        string? savedConfig = null;
        var duty = new FruControlDuty(game, true, () => savedConfig = System.Text.Json.JsonSerializer.Serialize(config));
        ControlOutcome? result = null;
        duty.Enter(value => result = value);
        fake.Frame(.04f, game.Tick);
        var full = nameof(FruEncounterScenario);
        duty.Start(full, 1079, value => result = value);
        for (int i = 0; i < 380; i++) fake.Frame(.04f, game.Tick);
        Assert.That(savedConfig, Is.Null);
        var boss = ((FruEncounterScenario)game.ActiveScenario!).DamageTargets.Single();
        Assert.That(boss.ApplyDamage(boss.Health, 4243, source: game.World.Party.Player), Is.Positive);
        for (int i = 0; i < 110; i++) fake.Frame(.04f, game.Tick);
        Assert.That(savedConfig, Is.Not.Null);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<Configuration>(savedConfig!)!;
        Assert.That(loaded.EdenPracticeCheckpoint, Is.EqualTo(full + ".P2"));
        Assert.That(loaded.EdenPracticeCheckpointSeed, Is.EqualTo(1079));
        DalamudServices.Install(nameof(Plugin.Config), loaded);
        var reopened = new FruControlDuty(game, true, () => Assert.Fail("Practice entry must not replace earned progress."));
        var resume = reopened.Describe().phases.Single(entry => entry.id.EndsWith(".ResumePractice"));
        Assert.That(resume.available, Is.True);
        reopened.Start(resume.id, 8, value => result = value);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(game.World.Rng.Seed, Is.EqualTo(1079));
        Assert.That(((FruEncounterScenario)game.ActiveScenario!).StartingPhase, Is.EqualTo(EdenPhase.Usurper));
        Assert.That(((FruEncounterScenario)game.ActiveScenario!).CanComplete, Is.False);
    }

    [TestCase("P2", EdenPhase.Usurper, EdenActor.Usurper)]
    [TestCase("Ice", EdenPhase.Ice, EdenActor.Light)]
    [TestCase("P3", EdenPhase.Oracle, EdenActor.Oracle)]
    [TestCase("P4", EdenPhase.Both, EdenActor.JointUsurper)]
    [TestCase("P5", EdenPhase.Pandora, EdenActor.Pandora)]
    public void StagePracticeStartsWithTheRecommendedRosterAndRestartsAtTheSelectedStage(string suffix, EdenPhase phase, EdenActor actor)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        string id = nameof(FruEncounterScenario) + "." + suffix;
        var duty = new FruControlDuty(game, developmentEntry: true);
        var ordinary = new FruControlDuty(game, developmentEntry: false);
        ControlOutcome? result = null;
        duty.Enter(r => result = r);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        Assert.That(ordinary.Describe().phases.Single(p => p.id == id).available, Is.False);
        ordinary.Jump(id, 1079, r => result = r);
        Assert.That(result?.Succeeded, Is.False);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(duty.Describe().phases.Single(p => p.id == id).available, Is.True);
        duty.Jump(id, 1079, r => result = r);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        var first = (FruEncounterScenario)game.ActiveScenario!;
        Assert.That(first.CombatPhase, Is.EqualTo(phase));
        void CompletePreparation(FruEncounterScenario scenario)
        {
            if (phase != EdenPhase.Oracle)
            {
                Assert.That(scenario.PartyPreparation, Is.True);
                Assert.That(scenario.CountdownRemaining, Is.InRange(PullCountdown.Seconds - .1f, (float)PullCountdown.Seconds));
                for (int i = 0; i < PullCountdown.Seconds * 25 - 3; ++i) fake.Frame(.04f, game.Tick);
                Assert.That(scenario.PartyPreparation, Is.True);
                for (int i = 0; i < 5; ++i) fake.Frame(.04f, game.Tick);
                Assert.That(scenario.PartyPreparation, Is.False);
                Assert.That(scenario.CountdownRemaining, Is.Null);
            }
            if (phase == EdenPhase.Ice)
            {
                // The crystals appear after the shared pull countdown and scripted entrance.
                for (int i = 0; i < 480; ++i) fake.Frame(.04f, game.Tick);
                Assert.That(scenario.DamageTargets.Count(e => e.BNpcBaseId == (uint)EdenActor.Light), Is.EqualTo(4));
                Assert.That(scenario.DamageTargets.Count(e => e.BNpcBaseId == (uint)EdenActor.Dark), Is.EqualTo(4));
            }
            if (phase == EdenPhase.Oracle)
            {
                Assert.That(scenario.PartyPreparation, Is.True);
                Assert.That(scenario.DamageTargets, Is.Empty);
                for (int i = 0; i < FruPartyProfile.OraclePreparationMs / 40 + 2; ++i) fake.Frame(.04f, game.Tick);
                Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "40226"), Is.Positive);
            }
            Assert.That(scenario.PartyPreparation, Is.False);
        }
        CompletePreparation(first);
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(id));
        AnoMech.Core.SimObjects.SimEnemy EntryTarget(FruEncounterScenario run) => phase == EdenPhase.Ice
            ? run.DamageTargets.First(e => e.BNpcBaseId == (uint)actor)
            : run.DamageTargets.Single(e => e.BNpcBaseId == (uint)actor);
        var boss = EntryTarget(first);
        Assert.That(boss.MaxHealth, Is.EqualTo(FruEncounterRules.Maximum(actor)));
        Assert.That(game.World.Party.AllMembers().Select(p => (int)p.Proxy!.ClassJob),
            Is.EquivalentTo(new[] { 32, 19, 24, 28, 30, 22, 31, 35 }));
        if (phase == EdenPhase.Both)
        {
            var beforeHide = first.DamageTargets;
            Assert.That(beforeHide, Does.Contain(boss));
            Assert.That(first.DamageTargets, Is.SameAs(beforeHide));
            boss.SetTargetable(false);
            var hidden = first.DamageTargets;
            Assert.That(hidden, Does.Not.Contain(boss));
            Assert.That(beforeHide, Does.Contain(boss));
            boss.SetTargetable(true);
            Assert.That(first.DamageTargets, Is.EqualTo(beforeHide));
            Assert.That(hidden.Count, Is.EqualTo(beforeHide.Count - 1));
        }
        if (phase == EdenPhase.Pandora)
        {
            // Isolate the terminal receipt. The recorded-party exporter exercises the real DPS check.
            boss.ApplyDamage(boss.Health, 4243, source: game.World.Party.Player);
            fake.Frame(.04f, game.Tick);
            Assert.That(first.CombatPhase, Is.EqualTo(EdenPhase.StagePracticeComplete));
            Assert.That(first.CanComplete, Is.False);
            Assert.That(first.DamageTargets, Is.Empty);
        }
        duty.Restart(1077, r => result = r);
        fake.Frame(.04f, game.Tick);
        Assert.That(result?.Succeeded, Is.True);
        var second = (FruEncounterScenario)game.ActiveScenario!;
        Assert.That(second, Is.Not.SameAs(first));
        Assert.That(second.CombatPhase, Is.EqualTo(phase));
        CompletePreparation(second);
        Assert.That(EntryTarget(second), Is.Not.SameAs(boss));
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(id));
    }
}
