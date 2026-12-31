using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;

namespace AnoMech.Tests;

public sealed class DragonsongP2ArenaBoundaryTests
{
    [Test]
    public void RoundFenceKillsOnlyBeyond21AndRetiresWhenTheSquareFloorAppears()
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new DragonsongP2UltimateEndScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
        void Until(float time)
        {
            for (var i = 0; i < 5000 && game.Events.Elapsed < time; i++) fake.Frame(.025f, game.Tick);
            Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(time));
        }
        Until(.1f);
        var world = game.World;
        var fence = world.Children.OfType<SimArenaBoundary>().Single();
        var actors = world.Party.ActiveMembers().OfType<SimPartyNpc>().Take(2).ToArray();
        var edge = new Vector3(21, 0, 0);
        var outside = new Vector3(0, 0, 21.1f);
        Assert.That(world.IsOutsideArena(edge), Is.False);
        Assert.That(world.IsOutsideArena(outside), Is.True);
        actors[0].SetPosition(edge);
        actors[1].SetPosition(outside);
        game.GodMode = false;
        fence.Tick(.025f);
        Assert.That(actors[0].Dead, Is.False);
        Assert.That(actors[1].Dead, Is.True);
        game.GodMode = true;
        var corner = new Vector3(16, 0, 16);
        Until(DragonsongP2UltimateEndState.P3FloorAt - .1f);
        Assert.That(world.IsOutsideArena(corner), Is.True);
        Until(DragonsongP2UltimateEndState.P3FloorAt + .1f);
        Assert.That(world.IsOutsideArena(corner), Is.False);
        Assert.That(world.Children.OfType<SimArenaBoundary>(), Is.Empty);
    }
}
