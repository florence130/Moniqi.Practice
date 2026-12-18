using AnoMech.Core.Game;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruDragoonSwingOrderTests
{
    [Test]
    public void PandoraYieldsOnlyUntilTheWeaponskillOrFirstRefusal()
    {
        var order = new FruDragoonPlayer.PandoraSwingOrder();
        // 2411, 05:45:55.749. The preceding weaponskill went out at 05:45:53.406.
        order.Observe(43.05, .147, true);
        Assert.That(order.YieldOnce(43.05), Is.True);
        Assert.That(order.YieldOnce(43.05), Is.False);
        order.Observe(43.18, .017, true);
        Assert.That(order.YieldOnce(43.18), Is.True);
        order.Observe(43.20, null, false);
        Assert.That(order.YieldOnce(43.20), Is.False);
        order.Observe(46, .08, true);
        order.Observe(46.08, 0, true);
        Assert.That(order.YieldOnce(46.08), Is.False);
    }

    [Test]
    public void NeverWaitForUnknownRecastBlockedControlsOrStaleSample()
    {
        var order = new FruDragoonPlayer.PandoraSwingOrder();
        foreach (var left in new double?[] { null, double.NaN, -1, 0, .201, 2.49 })
        {
            order.Observe(10, left, true);
            Assert.That(order.YieldOnce(10), Is.False);
        }
        order.Observe(10, .1, false);
        Assert.That(order.YieldOnce(10), Is.False);
        order.Observe(null, .1, true);
        Assert.That(order.YieldOnce(null), Is.False);
        order.Observe(10, .1, true);
        Assert.That(order.YieldOnce(10.02), Is.False);
        order.Observe(10.24, .1, true);
        order.Observe(10.25, .1, true);
        Assert.That(order.YieldOnce(10.25), Is.False);
        order.Observe(11, .1, true);
        Assert.That(order.YieldOnce(11), Is.False);
    }

    [Test]
    public void FinalSwingIsNotHeldAtRelease()
    {
        var order = new FruDragoonPlayer.PandoraSwingOrder();
        order.Observe(268, .20, true);
        Assert.That(order.YieldOnce(268, 2.01), Is.True);
        order.Observe(268.01, .19, true);
        Assert.That(order.YieldOnce(268.01, 2), Is.False);
        Assert.That(order.YieldOnce(268.01), Is.False);
    }

    [Test]
    public void DueSwingStillHitsOnceThenUsesTheFullWeaponDelay()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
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
        var now = party.DragoonPandoraElapsed;
        Assert.That(now, Is.Not.Null);
        party.PandoraSwing.Observe(now, .147, true);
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
