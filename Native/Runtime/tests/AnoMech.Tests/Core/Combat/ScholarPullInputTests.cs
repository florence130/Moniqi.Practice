using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ScholarPullInputTests
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void RecitationAdloquiumAndDeploymentKeepTheStagedBossSelected(bool crossPull, bool immediate)
    {
        var fake = FakeGame.Install();
        var native = fake.BattleCharas.Player;
        native.ClassJob = 28;
        native.Level = 100;
        native.Health = native.MaxHealth = 150000;
        native.Mana = native.MaxMana = 10000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        void Advance(double seconds)
        {
            for (var i = 0; i < (int)Math.Ceiling(seconds * 20); ++i) fake.Frame(.05f, game.Tick);
        }
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        Advance(.1);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079), error => Assert.That(error, Is.Null));
        Advance(.5);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        var boss = scenario.CountdownTarget!;
        var model = driver.Model(player)!;
        Assert.That(scenario.DamageTargets, Is.Empty);
        Assert.That(model.SelectManualAction(166, allowQueue: false), Is.Null);
        ushort sequence = 0;
        void Submit(uint button)
        {
            var skill = model.SelectManualAction(button, allowQueue: false);
            Assert.That(skill, Is.Not.Null, $"Unavailable {button} {model.Failure}");
            var cast = skill!.CastSeconds;
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, button, boss.GameObjectId.Id, cast, ++sequence);
            driver.AcceptPlayer(input);
            if (cast > 0) Advance(cast + .1);
            Assert.That(driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 }),
                Is.EqualTo(PlayerActionResponseDisposition.Owned), $"Release {button} {model.Failure}");
            if (immediate && button == 185)
            {
                for (var i = 0; i < 20 && model.SelectManualAction(3585, allowQueue: false) == null; i++) Advance(.05);
            }
            else Advance(1.2);
        }
        if (crossPull) Advance(scenario.CountdownRemaining!.Value - 2);
        Submit(16542);
        Assert.That(model.Resource("RECITATION"), Is.EqualTo(1));
        Assert.That(scenario.PartyPreparation, Is.True);
        Submit(185);
        Assert.That(model.Resource("RECITATION"), Is.Zero);
        Assert.That(model.Resource("MANA"), Is.EqualTo(10000));
        Assert.That(player.FindStatus(297, player.GameObjectId) == null, Is.EqualTo(immediate),
            "The early press must precede Galvanize application. The delayed press must follow it.");
        tank.SetPosition(player.Position);
        Submit(3585);
        Assert.That(player.FindStatus(297, player.GameObjectId), Is.Not.Null, model.BarrierReason);
        Assert.That(player.FindStatus(1918, player.GameObjectId), Is.Not.Null, model.BarrierReason);
        Assert.That(player.ConfirmedShieldHp, Is.Positive);
        Assert.That(tank.FindStatus(297, player.GameObjectId), Is.Not.Null, model.BarrierReason);
        Assert.That(tank.FindStatus(1918, player.GameObjectId), Is.Null);
        if (!crossPull)
        {
            Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth));
            Assert.That(model.Resource("IN_COMBAT"), Is.Zero);
            Advance(scenario.CountdownRemaining!.Value + .3);
        }
        Assert.That(scenario.PartyPreparation, Is.False);
        Assert.That(model.Resource("IN_COMBAT"), Is.EqualTo(1));
        Submit(166);
        Assert.That(model.Resource("AETHERFLOW"), Is.EqualTo(3));
        Assert.That(model.SelectManualAction(166, allowQueue: false), Is.Null);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void Scholar90CanDeployTheReleasedShieldBeforeTheHealArrives()
    {
        var fake = FakeGame.Install();
        var native = fake.BattleCharas.Player;
        native.ClassJob = 28;
        native.Level = 90;
        native.Health = native.MaxHealth = 150000;
        native.Mana = native.MaxMana = 10000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(new TrainingScenario(1, 90) { UsesSelectedProfile = true },
            new LocalPartyProvider { RoleOverride = PartyRole.ShieldHealer }, null, 0, 7));
        for (var i = 0; i < 10; ++i) fake.Frame(.05f, game.Tick);
        var player = game.Player!;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        tank.SetPosition(player.Position);
        var model = CombatAllJobsManualInputTests.BindPreset(runtime, player, 28, out var advance);
        void Wait(double seconds)
        {
            for (; seconds > .00001; seconds -= .05)
            {
                fake.Frame(.05f, game.Tick);
                advance(game.Events.Elapsed);
            }
        }
        ushort seq = 0;
        void Press(uint id)
        {
            var skill = model.SelectManualAction(id, allowQueue: false);
            Assert.That(skill, Is.Not.Null, $"Unavailable {id} {model.Failure}");
            var cast = skill!.CastSeconds;
            var request = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, id, player.GameObjectId.Id, cast, ++seq);
            Assert.That(runtime.BeginPlayerModelInput(request, false, () => { }), Is.True);
            Wait(cast);
            Assert.That(runtime.CompletePlayerModelInput(request with { Step = PlayerActionStep.Resolved, CastSeconds = 0 }, () => { }),
                Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Failure);
        }
        Press(16542);
        Wait(1.2);
        Press(185);
        for (var i = 0; i < 20 && model.SelectManualAction(3585, allowQueue: false) == null; i++) Wait(.05);
        Assert.That(player.FindStatus(297, player.GameObjectId), Is.Null);
        Press(3585);
        Wait(1.2);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(player.FindStatus(1918, player.GameObjectId), Is.Not.Null, model.BarrierReason);
        Assert.That(tank.FindStatus(297, player.GameObjectId), Is.Not.Null, model.BarrierReason);
        Assert.That(tank.FindStatus(1918, player.GameObjectId), Is.Null);
        Assert.That(tank.ConfirmedShieldHp, Is.Positive);
    }

    [Test]
    public void SelectedScholar90CanEnterCombatWithoutAnAutoAttackOrOffensiveSpell()
    {
        var fake = FakeGame.Install();
        var native = fake.BattleCharas.Player;
        native.ClassJob = 28;
        native.Level = 90;
        native.Health = native.MaxHealth = 150000;
        native.Mana = native.MaxMana = 10000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(new TrainingScenario(1, 90) { UsesSelectedProfile = true },
            new LocalPartyProvider { Solo = true }, null, 0, 7));
        for (var i = 0; i < 10; ++i) fake.Frame(.05f, game.Tick);
        var player = game.Player!;
        var model = CombatAllJobsManualInputTests.BindPreset(runtime, player, 28, out _);
        model.Advance(.5, autoEnabled: false);
        Assert.That(model.SelectManualAction(166, allowQueue: false), Is.Null);
        model.Advance(.1, autoEnabled: false, partyEngaged: true);
        Assert.That(model.SelectManualAction(166, allowQueue: false)?.Ready, Is.True, model.Failure);
        Assert.That(model.Resource("AUTOS_ENGAGED"), Is.Zero);
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 166, player.GameObjectId.Id, 0, 1);
        Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True);
        Assert.That(runtime.CompletePlayerModelInput(input, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        model.Advance(.8, autoEnabled: false, partyEngaged: true);
        Assert.That(model.Resource("AETHERFLOW"), Is.EqualTo(3));
        Assert.That(model.SelectManualAction(166, allowQueue: false), Is.Null);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }
}
