using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongStageReadinessTests
{
    private sealed class EmptyStage : IScenario
    {
        internal readonly DragonsongChoreography.Stage Stage = new();
        public string Name => "Shared stage readiness fixture";
        public IPhase Phase => DragonsongZone.Thordan;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai)
        {
            Stage.Play(world, [], 0);
            world.Events.Add(20, () => { });
        }
        public void OnRunEnd(SimWorld world) => Stage.Clear();
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private EmptyStage scene = null!;
    private SimEnemy actor = null!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        scene = new();
        game.ZoneIn(scene.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scene, new LocalPartyProvider(), null, 0, 2026));
        fake.Frame(.01f, game.Tick);
        actor = game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerVellguine, Level: 90,
            Visibility: SpawnVisibility.HiddenUntilShown))!;
        fake.Frame(0, game.World.Tick);
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.IsModelReady = false;
    }

    [TearDown]
    public void Stop() => game.Dispose();

    private void Step(float seconds)
    {
        for (var left = seconds; left > .0001f; left -= .05f) fake.Frame(MathF.Min(.05f, left), game.Tick);
    }
    private int Reveals() => fake.Timeline.Rows.Count(row => row["actor"] == actor.EntityId.ToString("X8")
        && row["kind"] == "ac" && row["id"] == "0x197" && row["p"] == SimTimeline.Params(ActionTimelineId.WarpEnd));
    private void Ready()
    {
        var native = fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;
        native.IsModelReady = true;
        native.IsDrawObjectVisible = false;
    }

    [Test]
    public void AModelThatLoadsAfterThreeSecondsStillReceivesOneReadyReveal()
    {
        scene.Stage.Reveal(actor);
        Step(4);
        Assert.That(Reveals(), Is.Zero);
        Ready();
        Step(.2f);
        Assert.That(Reveals(), Is.EqualTo(1));
        Step(2);
        Assert.That(Reveals(), Is.EqualTo(1));
    }

    [TestCase("hide")][TestCase("clear")][TestCase("context")]
    [TestCase("dead")][TestCase("revived")][TestCase("despawn")]
    public void ADelayedRevealCannotUndoAnAppearanceOrSceneRetirement(string reason)
    {
        scene.Stage.Reveal(actor);
        if (reason == "hide") DragonsongChoreography.Stage.Hide(actor);
        else if (reason == "clear") scene.Stage.Clear();
        else if (reason == "context") game.World.SetDamageContext("next scene");
        else if (reason == "despawn") actor.Despawn();
        else { actor.Defeat(corpseFadeDelay: 30); if (reason == "revived") actor.ClearRunState(); }
        if (actor.IsActive && actor.Proxy is { Exists: true }) Ready();
        Step(4);
        Assert.That(Reveals(), Is.Zero);
    }

    [Test]
    public void ANewRevealInvalidatesTheOldWaitingRequest()
    {
        scene.Stage.Reveal(actor);
        scene.Stage.Reveal(actor);
        Ready();
        Step(.2f);
        Assert.That(Reveals(), Is.EqualTo(1));
    }

    [Test]
    public void AnUnavailableModelCannotKeepTheSceneAlivePastItsDeclaredWork()
    {
        scene.Stage.Reveal(actor);
        Step(21);
        Assert.That(Reveals(), Is.Zero);
        Assert.That(game.Events.IsEmpty, Is.True);
    }

    [TestCase("clear")][TestCase("context")]
    public void ScheduledOwnedVisualsCannotFireAfterTheStageIsRetired(string reason)
    {
        scene.Stage.Own(BNpcBaseId.SerVellguine, () => actor).Play(game.World,
            [new DragonsongChoreography.Cue(5, BNpcBaseId.SerVellguine, 0, 25532, 0, 0, 0, 0)], 0);
        if (reason == "clear") scene.Stage.Clear();
        else game.World.SetDamageContext("replacement stage");
        Step(6);
        Assert.That(fake.Timeline.Rows.Any(row => row["actor"] == actor.EntityId.ToString("X8")
            && row["kind"] == "ability" && row["id"] == "25532"), Is.False);
    }
}
