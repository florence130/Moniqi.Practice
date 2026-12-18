using AnoMech.Core.Game;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Scenarios.Fru.Encounter.FruDragoonPlayer;

namespace AnoMech.Tests;

public sealed class FruDragoonContinuousSwingTests
{
    [Test]
    public void OriginalsYieldOnlyBeforeTheirDamageChecks()
    {
        var fate = FruEncounterRules.Maximum(EdenActor.Fatebreaker);
        var usurper = FruEncounterRules.Maximum(EdenActor.Usurper);
        var oracle = FruEncounterRules.Maximum(EdenActor.Oracle);
        Assert.That(CanYieldEarlySwing(EdenPhase.Fatebreaker, EdenActor.Fatebreaker, fate, 20, 15, false), Is.True);
        Assert.That(CanYieldEarlySwing(EdenPhase.Fatebreaker, EdenActor.Fatebreaker, fate / 2, 120, null, false), Is.True);
        Assert.That(CanYieldEarlySwing(EdenPhase.Fatebreaker, EdenActor.Fatebreaker, fate / 20, 153, null, false), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Fatebreaker, EdenActor.Fatebreaker, fate, 34, 1.58, false), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Usurper, EdenActor.Usurper, usurper, 94, 37, false), Is.True);
        Assert.That(CanYieldEarlySwing(EdenPhase.Usurper, EdenActor.Usurper, usurper, 129, 2, false), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Usurper, EdenActor.Usurper, usurper / 6, 175, null, true), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Oracle, EdenActor.Oracle, oracle / 2, 80, null, false), Is.True);
        Assert.That(CanYieldEarlySwing(EdenPhase.Oracle, EdenActor.Oracle, oracle / 6, 148, null, false), Is.False);
    }

    [Test]
    public void JointHideUsesTheActualOriginalAndNeverHoldsTheReturnOrIce()
    {
        static bool Joint(EdenActor actor, double at) =>
            CanYieldEarlySwing(EdenPhase.Both, actor, 4_000_000, at, null, false);
        Assert.That(Joint(EdenActor.JointUsurper, 20), Is.True);
        Assert.That(Joint(EdenActor.JointUsurper, 97), Is.False);
        Assert.That(Joint(EdenActor.JointOracle, 97), Is.True);
        Assert.That(Joint(EdenActor.JointOracle, 98), Is.False);
        Assert.That(Joint(EdenActor.JointOracle, 150), Is.False);
        Assert.That(Joint(EdenActor.Fragment, 20), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Ice, EdenActor.Light, 900_000, 25, null, false), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Ice, EdenActor.Veil, 900_000, 54, null, false), Is.False);
        Assert.That(CanYieldEarlySwing(EdenPhase.Pandora, EdenActor.Pandora, 900_000, 268, null, false), Is.False);
    }

    [Test]
    public void FatebreakerDefersOneDueSwingWithoutResettingItsWeaponClock()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079));
        fake.Frame(.04f, game.Tick);
        FruTestPull.FinishCountdown(fake, game, scenario);
        for (int i = 0; i < 3; i++) fake.Frame(.04f, game.Tick);
        var party = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var boss = scenario.DamageTargets.Single();
        player.SetPosition(boss.Position);
        party.DragoonAiActive = true;
        fake.PlayerInput.AutoAttackTargetId = boss.GameObjectId.Id;
        var model = party.Model(player)!;
        model.SetAutoTarget(party.ManualSwingTarget(player));
        Assert.That(model.AutoTarget, Is.Not.Null);
        model.Advance(.6);
        if (model.ConfirmedAutoApplications == 0) model.Advance(2.8);
        Assert.That(model.ConfirmedAutoApplications, Is.EqualTo(1));
        model.Advance(2.1);
        var now = party.DragoonSwingElapsed;
        Assert.That(now, Is.Not.Null);
        Assert.That(party.DragoonPandoraElapsed, Is.Null);
        // Pull 2411. The swing came 2.308s after the key, 182ms before recovery.
        party.PandoraSwing.Observe(now, .182, true);
        var held = party.HoldDragoonSwing(player, model.AutoTarget);
        Assert.That(held, Is.True);
        model.Advance(.15, holdSwing: held);
        Assert.That(model.ConfirmedAutoApplications, Is.EqualTo(1));
        Assert.That(party.HoldDragoonSwing(player, model.AutoTarget), Is.False);
        model.Advance(.56);
        Assert.That(model.ConfirmedAutoApplications, Is.EqualTo(2));
        model.Advance(2.1);
        Assert.That(model.ConfirmedAutoApplications, Is.EqualTo(2));
        party.DragoonAiActive = false;
        party.PandoraSwing.Observe(now, .1, true);
        Assert.That(party.HoldDragoonSwing(player, model.AutoTarget), Is.False);
        Assert.That(party.Model(player), Is.SameAs(model));
        model.Advance(.71);
        Assert.That(model.ConfirmedAutoApplications, Is.EqualTo(3));
    }
}
