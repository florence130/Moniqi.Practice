using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP2SwingObservationTests
{
    private sealed class EmptyP2 : IScenario
    {
        public string Name => "Observed Broad Swing fixture";
        public IPhase Phase => DragonsongZone.Thordan;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal DragonsongP2UltimateEndMoguAi? Strategy;
        public void Run(SimWorld world, int? ai) { }
        public void OnActionResolved(ActionResolved e) => Strategy?.Observe(e);
        public void OnActionReleased(ActionReleased e) => Strategy?.Observe(e);
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongP2UltimateEndMoguAi ai = null!;
    private DragonsongP2UltimateEndState hidden = null!;
    private SimCharacter Bot => game.World.Party.Get(PartyRole.OffTank)!;

    [SetUp]
    public void SetUp()
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var fixture = new EmptyP2();
        game.ZoneIn(fixture.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(fixture, new LocalPartyProvider { RoleOverride = PartyRole.MainTank }, null, 0, 2026));
        fake.Frame(.01f, game.Tick);
        game.Events.Clear();
        game.Events.Add(200, () => { });
        foreach (var member in game.World.Party.AllMembers()) member.SetPosition(new Vector3(0, 0, -4));
        ai = new();
        hidden = new(new Rng(17));
        fixture.Strategy = ai;
        ai.Run(hidden, game.World);
    }

    [TearDown]
    public void TearDown()
    {
        ai.End();
        DebugBotControl.Enabled = false;
        game.Dispose();
    }

    private void Step(float seconds)
    {
        for (var left = seconds; left > .0001f;)
        {
            var dt = MathF.Min(left, 1f / 60);
            fake.Frame(dt, game.Tick);
            ai.Tick(hidden, game.World, dt);
            left -= dt;
        }
    }

    private SimEnemy Actor(uint id, Vector3 at, float facing = 0)
    {
        var actor = game.World.SpawnEnemy(new EnemySpawnConfig(id, Level: 90, Placement: new(at, facing)))!;
        fake.Frame(0, game.World.Tick);
        return actor;
    }

    [TestCase(true)] [TestCase(false)]
    public void SelectedCastersStackAtAForUltimateEndThenUseTheObservedSwingBar(bool right)
    {
        game.World.Numbers = new DragonsongFight("P2", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        var healer = game.World.Party.Get(PartyRole.ShieldHealer)!;
        var boss = Actor(BNpcBaseId.KingThordan, DragonsongP2UltimateEndState.ThordanReturnSpot);
        boss.SetTargetable(true);
        game.World.Teaching.Enabled = true;
        Step(5f);
        var stack = new Vector3(0, 0, -14);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            Assert.That(Vector3.Distance(bot.Position, stack), Is.LessThan(.3f), bot.Role.ToString());
        var hint = game.World.Teaching.Read()!;
        Assert.That(hint.instruction, Does.Contain("A 点"));
        Assert.That(new Vector3(hint.x, 0, hint.z), Is.EqualTo(stack));
        Assert.That(game.World.Party.Player!.Position, Is.EqualTo(new Vector3(0, 0, -4)));
        boss.SetPosition(DragonsongP2UltimateEndState.ThordanSwingSpot);
        boss.Cast(new EnemyAction(right ? ActionId.BroadSwingRightLeft : ActionId.BroadSwingLeftRight)
            { Cast = new() { CastSecondsOverride = 4 } });
        Step(.05f);
        Assert.That(healer.MoveDestination, Is.Not.Null);
        Assert.That(healer.CastMoveBudget(game.World.Events.Elapsed), Is.GreaterThan(1f));
        Assert.That(Vector3.Distance(healer.MoveDestination!.Value, boss.Position), Is.EqualTo(1.25f).Within(.01f));
    }

    [TestCase(true, .6f)] [TestCase(false, -1.3f)]
    public void LocalSwingRouteCanStayStillThroughTheSecondCone(bool right, float facing)
    {
        DebugBotControl.Enabled = true;
        game.World.Numbers = new DragonsongFight("P2", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        var origin = new Vector3(0, 0, -9);
        Begin(right, origin, facing);
        Step(4.4f);
        var player = game.World.Party.Player!;
        var start = player.Position;
        var rear = Vector3.Lerp(origin, Spot(origin, facing - MathF.PI), .5f);
        Assert.That(Vector3.Distance(start, rear), Is.LessThan(.25f));
        var first = facing + (right ? -1 : 1) * MathF.PI / 3;
        Cone(origin, first);
        Step(.95f);
        var destination = Vector3.Lerp(origin, Spot(origin, first), .5f);
        Assert.That(Vector3.Distance(player.Position, destination), Is.LessThan(.25f));
        var secondDirection = Vector3.Normalize(Spot(origin, 2 * facing - first) - origin);
        for (var i = 0; i <= 10; i++)
            Assert.That(Vector3.Dot(Vector3.Normalize(Vector3.Lerp(start, destination, i / 10f) - origin), secondDirection), Is.LessThan(0f));
    }

    private SimEnemy Begin(bool right, Vector3 at, float facing, float bar = 4)
    {
        var actor = Actor(BNpcBaseId.KingThordan, at, facing);
        actor.Cast(new EnemyAction(right ? ActionId.BroadSwingRightLeft : ActionId.BroadSwingLeftRight)
            { Cast = new() { CastSecondsOverride = bar, FaceTarget = false } });
        Step(.05f);
        return actor;
    }

    private void Cone(Vector3 at, float rotation)
    {
        Actor(BNpcBaseId.Helper, at, rotation).Cast(DragonsongActions.BroadSwingAoe);
        Step(.05f);
    }

    private static Vector3 Spot(Vector3 origin, float rotation) => origin + new Vector3(MathF.Sin(rotation), 0, MathF.Cos(rotation)) * 2.5f;

    [Test]
    public void HiddenRollsAndHistoricalTimesCannotChooseASwingWithoutABar()
    {
        var original = Bot.Position;
        hidden.RightFirst[0] = true;
        hidden.Faced[0] = PartyRole.CasterDps;
        Step(32);
        Assert.That(Bot.Position, Is.EqualTo(original));
        hidden.RightFirst[0] = false;
        Step(5);
        Assert.That(Bot.Position, Is.EqualTo(original));
    }

    [TestCase(true, 0f, 0f)][TestCase(false, 0f, 0f)]
    [TestCase(true, 50f, .7f)][TestCase(false, 50f, -.7f)]
    public void TheActualBarAndFirstConeDriveTheDodgeAtShiftedTimesAndLocations(bool right, float delay, float facing)
    {
        Step(delay);
        hidden.RightFirst[0] = !right;
        var origin = new Vector3(3, 0, -7);
        Begin(right, origin, facing);
        var first = facing + (right ? -1 : 1) * MathF.PI / 3;
        var second = facing - (right ? -1 : 1) * MathF.PI / 3;
        Step(6);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, second)), Is.LessThan(.2f));
        Cone(origin, first);
        Step(.85f);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, first)), Is.LessThan(.2f));
        Cone(origin, second);
        Cone(origin, facing + MathF.PI);
        Step(.3f);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, first)), Is.LessThan(.2f));
    }

    [Test]
    public void UnreleasedOrUnrelatedConesCannotTriggerTheFirstStep()
    {
        var origin = new Vector3(0, 0, -9);
        Begin(true, origin, 0);
        Cone(origin, -MathF.PI / 3);
        Step(2);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, MathF.PI / 3)), Is.LessThan(.2f));
        Step(3);
        Cone(origin + new Vector3(5, 0, 0), -MathF.PI / 3);
        Cone(origin, MathF.PI / 3);
        Step(.8f);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, MathF.PI / 3)), Is.LessThan(.2f));
        Cone(origin, -MathF.PI / 3);
        Step(.8f);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, -MathF.PI / 3)), Is.LessThan(.2f));
    }

    [TestCase("cancel")][TestCase("context")][TestCase("life")][TestCase("end")]
    public void RetiredCastsCannotContinueMovingTheParty(string reason)
    {
        var actor = Begin(true, new Vector3(0, 0, -9), 0);
        if (reason == "cancel") actor.CancelCast(CastCancelReason.Interrupted);
        else if (reason == "context") game.World.SetDamageContext("replacement phase");
        else if (reason == "life") { actor.Defeat(corpseFadeDelay: 30); actor.ClearRunState(); }
        else ai.End();
        Step(.05f);
        var stopped = Bot.Position;
        Step(6);
        Assert.That(Vector3.Distance(Bot.Position, stopped), Is.LessThan(.01f));
    }

    [Test]
    public void AReplacementBarDiscardsThePreviousDirectionAndRelease()
    {
        var origin = new Vector3(0, 0, -9);
        var actor = Begin(true, origin, 0);
        actor.SetRotation(.9f);
        actor.Cast(new EnemyAction(ActionId.BroadSwingLeftRight) { Cast = new() { CastSecondsOverride = 4, FaceTarget = false } });
        Step(5);
        Cone(origin, -MathF.PI / 3);
        Step(.9f);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, .9f - MathF.PI / 3)), Is.LessThan(.2f));
        Cone(origin, .9f + MathF.PI / 3);
        Step(.9f);
        Assert.That(Vector3.Distance(Bot.Position, Spot(origin, .9f + MathF.PI / 3)), Is.LessThan(.2f));
    }

    [TestCase("human")][TestCase("disabled")]
    public void LosingBotControlRetiresOnlyTheStrategyOrder(string reason)
    {
        DebugBotControl.Enabled = true;
        Begin(true, new Vector3(0, 0, -9), 0);
        var member = reason == "human" ? game.World.Party.Player! : Bot;
        Assert.That(member.MoveDestination, Is.Not.Null);
        if (reason == "human") DebugBotControl.Enabled = false;
        else ((SimPartyNpc)member).AiEnabled = false;
        Step(.05f);
        var stopped = member.Position;
        Step(2);
        Assert.That(Vector3.Distance(member.Position, stopped), Is.LessThan(.01f));
    }

    [Test]
    public void ANewExternalMovementOrderSurvivesStrategyRetirement()
    {
        Begin(true, new Vector3(0, 0, -9), 0);
        var external = new Vector3(8, 0, 4);
        Bot.MoveTo(external, 6);
        ai.End();
        Assert.That(Bot.MoveDestination, Is.EqualTo(external));
    }

    [Test]
    public void AHumanSeatReceivesNoAutomatedDodge()
    {
        var player = game.World.Party.Player!;
        var original = player.Position;
        Begin(true, new Vector3(0, 0, -9), 0);
        Step(6);
        Cone(new Vector3(0, 0, -9), -MathF.PI / 3);
        Step(1);
        Assert.That(player.Position, Is.EqualTo(original));
    }

    [Test]
    public void FullScenarioKeepsThePartyOutsideAllThreeConesAcrossThirtyTwoSeeds()
    {
        ai.End();
        game.Dispose();
        for (var seed = 0; seed < 32; seed++)
        {
            var run = ScenarioRun.Execute(typeof(DragonsongP2UltimateEndScenario), 0, seed);
            Assert.That(run.Passed, Is.True, $"seed {seed}: {run}");
        }
    }
}
