using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Ucob.P5Exaflares;

namespace AnoMech.Tests;

public class InstanceSessionTests
{
    [Test]
    public void TwoRunsResetInsideOneStayAndLeaveRestoresTheOriginalPose()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var origin = new Vector3(12, 3, -8);
        fake.BattleCharas.Player.Position = origin;
        fake.BattleCharas.Player.Rotation = 1.2f;
        fake.BattleCharas.Player.ClassJob = PartyPresets.Standard[(int)PartyRole.RegenHealer].ClassJob;
        var scenario = game.Catalog.Scenarios.Single(s => s is UcobP5ExaflaresScenario);
        var exits = 0;
        game.InstanceExited += () => exits++;
        void Frame() => fake.Frame(1f / 60f, game.Tick);

        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        Frame();
        for (var iteration = 0; iteration < 2; iteration++)
        {
            game.StartScenario(new RunScenarioParams(scenario,
                new LocalPartyProvider { RoleOverride = PartyRole.RegenHealer }, 0, 0, iteration + 1));
            Frame();
            Assert.That(game.ActiveScenario, Is.SameAs(scenario));
            Assert.That(fake.UserActions.ScenarioStarts, Is.EqualTo(iteration + 1));
            game.Reset();
            Frame();
            Assert.Multiple(() =>
            {
                Assert.That(game.ActiveScenario, Is.Null);
                Assert.That(game.Status, Is.EqualTo(SessionStatus.InZone));
                Assert.That(fake.Zone.IsActive, Is.True);
                Assert.That(game.Events.IsEmpty, Is.True);
                Assert.That(fake.UserActions.SessionStarts, Is.EqualTo(1));
                Assert.That(fake.UserActions.SessionEnds, Is.Zero);
                Assert.That(exits, Is.Zero);
            });
        }
        game.Leave();
        Frame();
        Assert.Multiple(() =>
        {
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Offline));
            Assert.That(fake.Zone.IsActive, Is.False);
            Assert.That(game.World.Map.IsInInstance, Is.False);
            Assert.That(fake.UserActions.SessionEnds, Is.EqualTo(1));
            Assert.That(exits, Is.EqualTo(1));
            Assert.That(fake.BattleCharas.Player.Position, Is.EqualTo(origin));
            Assert.That(fake.BattleCharas.Player.Rotation, Is.EqualTo(1.2f));
        });
        game.Leave();
        Frame();
        Assert.That(fake.UserActions.SessionEnds, Is.EqualTo(1));
    }
}
