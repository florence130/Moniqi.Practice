using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrHeavenlyHeelCastTests
{
    [TestCase(DsrStart.P2Thordan, 75.6f, 0x313Cu)]
    [TestCase(DsrStart.P5Thordan, 83.1f, 0x3143u)]
    public void HeavenlyHeelRetainsItsCastStartTargetAcrossProvokeAndReleasesOnlyOnce(DsrStart phase, float at, uint oid)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 21;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(phase, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        for (var slot = 0; slot < 8; slot++)
            game.World.Party.Get(slot)!.SetPosition(new System.Numerics.Vector3(slot == 0 ? -10 : slot == 1 ? 10 : 0, 0, slot < 2 ? 0 : 15));
        while (scenario.Encounter.Time < at + .2f) Frame();
        var boss = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == oid);
        Assert.That(boss.Casting.TargetId, Is.EqualTo(game.World.Party.Get(0)!.GameObjectId));
        scenario.ObserveSuccessfulAction(game.World.Party.Get(1)!, boss, 7533);
        while (scenario.Encounter.Time < at + 4.5f) Frame();
        var resolves = scenario.Encounter.Cues.Where(cue => cue.ActionId == 25543 && cue.Kind == "Resolve").ToArray();
        Assert.That(resolves, Has.Length.EqualTo(1));
        Assert.That(resolves[0].TargetSlot, Is.Zero, "An already-casting buster does not retarget when the other tank provokes.");
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "25543"), Is.EqualTo(1));
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25543");
        Assert.That(release["targets"].Split(' '), Is.EqualTo(new[] { game.World.Party.Get(0)!.EntityId.ToString("X8") }));
    }
}
