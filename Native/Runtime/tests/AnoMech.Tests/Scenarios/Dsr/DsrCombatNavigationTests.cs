using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrCombatNavigationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void NativeFakeMovementContinuouslyApproachesSafeCombatGoal(bool unrelatedHazard)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { }); fake.Frame(1f / 60, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7), _ => { });
        fake.Frame(1f / 60, game.Tick);
        var bot = (SimPartyNpc)game.World.Party.Get(0)!; bot.AiEnabled = true;
        var encounter = new Rules.DsrEncounter(5) { ProtectedPractice = true, EnableNominalAutoAttacks = false };
        encounter.Timeline.Clear(); encounter.Hazards.Clear(); encounter.SetPaused(false);
        var destination = new Vector3(-10, 0, 0);
        var goals = new Dictionary<int, Vector3> { [0] = destination, [(int)game.World.Party.PlayerRole] = destination };
        if (unrelatedHazard) encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Circle,
            Origin = new(15, 15), Radius = 2, Resolve = 5 });
        var playerBefore = game.World.Party.Player!.Position;
        var ai = new DsrMechanicAi();
        var previous = Vector3.Distance(bot.Position, destination);
        for (var frame = 0; frame < 180; frame++)
        {
            for (var slot = 0; slot < 8; slot++)
                if (game.World.Party.Get(slot) is { } member)
                    encounter.Party[slot].Position = new(member.Position.X, member.Position.Z);
            encounter.Advance(1f / 60);
            ai.Update(encounter, game.World, goals);
            fake.Frame(1f / 60, bot.Tick);
            var distance = Vector3.Distance(bot.Position, destination);
            Assert.That(distance, Is.LessThanOrEqualTo(previous + .001f), $"frame {frame} reversed towards a cached origin");
            previous = distance;
        }
        Assert.That(previous, Is.LessThan(.1f));
        Assert.That(game.World.Party.Player.Position, Is.EqualTo(playerBefore));
        game.Leave(); fake.Frame(1f / 60, game.Tick);
    }

    [Test]
    public void CombatDestinationCannotOverrideTowerOrCrossPersistentHazard()
    {
        var encounter = new Rules.DsrEncounter(5); encounter.Hazards.Clear();
        encounter.Party[0].Position = new(-10, 0);
        var combat = new Dictionary<int, Vector3> { [0] = new(10, 0, 0) };
        var puddle = new Rules.Hazard { Shape = Rules.Shape.Circle, Origin = new(0, 0), Radius = 3,
            Resolved = true, Resolve = 0, PersistentUntil = 10 };
        encounter.Hazards.Add(puddle);
        var goal = DsrMechanicAi.Plan(encounter, -1, combat)[0];
        for (var i = 0; i <= 100; i++)
            Assert.That(puddle.Contains(encounter.Party[0].Position + (goal - encounter.Party[0].Position) * (i / 100f)), Is.False);
        encounter.Hazards.Clear();
        encounter.Hazards.Add(new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(-12, 0), Radius = 3,
            AllowedMask = 1, RequiredCount = 1, MaxCount = 1, Resolve = 2 });
        Assert.That(Rules.Vec2.Distance(DsrMechanicAi.Plan(encounter, -1, combat)[0], new(-12, 0)), Is.LessThan(3));
        encounter.Hazards.Clear();
        encounter.Party[0].Pair = 1; encounter.Party[1].Pair = 0;
        Assert.That(Rules.Vec2.Distance(DsrMechanicAi.Plan(encounter, -1, combat)[0], new(0, 18)), Is.LessThan(.1f));
    }
}

