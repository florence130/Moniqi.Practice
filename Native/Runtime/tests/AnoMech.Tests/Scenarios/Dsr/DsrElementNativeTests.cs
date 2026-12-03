using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrElementNativeTests
{
    [TestCase(false)] [TestCase(true)]
    public void OriginalStatusesTransformBeforeTheDiveAndNativeFreezeLocksEndOnActualCleanseOrJump(bool jump)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        while (scenario.Encounter.Time < 166) Frame();
        var e = scenario.Encounter;
        var hot = game.World.Party.Get(4)!; var cold = game.World.Party.Get(5)!;
        foreach (var slot in new[] { 4, 5 })
            foreach (var status in new[] { 2898, 2899, 960, 3480 }) e.ObserveStatus(slot, status, 0, 0);
        var dark = e.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27966);
        var light = e.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27967);
        hot.SetPosition(new Vector3(light.Origin.X, 0, -4)); cold.SetPosition(new Vector3(dark.Origin.X, 0, -4));
        e.ObserveStatus(4, 2898, 1, 20); e.ObserveStatus(5, 2899, 1, 20);
        while (e.Time < 166.85f) Frame();
        Assert.That(hot.ActiveStatuses.Any(s => s.StatusId == 2898), Is.True);
        Assert.That(cold.ActiveStatuses.Any(s => s.StatusId == 2899), Is.True);
        Assert.That(cold.MovementLocked || cold.ActionsLocked, Is.False);
        while (e.Time < 167) Frame();
        var heat = hot.ActiveStatuses.Single(s => s.StatusId == 960);
        var freeze = cold.ActiveStatuses.Single(s => s.StatusId == 3480);
        Assert.That(heat.RemainingTime, Is.GreaterThan(29)); Assert.That(freeze.RemainingTime, Is.GreaterThan(29));
        Assert.That(hot.ActiveStatuses.Any(s => s.StatusId == 2898), Is.False);
        Assert.That(cold.ActiveStatuses.Any(s => s.StatusId == 2899), Is.False);
        Assert.That(cold.MovementLocked && cold.ActionsLocked, Is.True);
        if (jump)
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 1)); Frame();
        }
        else while (e.Time < 168.9f) Frame();
        Assert.That(heat.IsActive || freeze.IsActive, Is.False);
        Assert.That(cold.MovementLocked || cold.ActionsLocked, Is.False);
    }
}
