using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public class DragonsongRunTests
{
    // A phase picked on its own in the console runs on to P7 from that block, so its boss is HP-gated.
    [Test]
    public void APhaseStartedAloneRunsOnToTheEndFromItsBlock()
    {
        var run = new DragonsongRunFrom(new AnoMech.Scenarios.Dragonsong.P45Rescue.DragonsongP45RescueScenario());
        Assert.That(run.Current, Is.TypeOf<AnoMech.Scenarios.Dragonsong.P45Rescue.DragonsongP45RescueScenario>());
        Assert.That(run.Name, Does.StartWith("连续练习 P4.5–P7"));
        Assert.That(run.CanComplete, Is.False);
    }

    [Test]
    public void NaturalBoundaryWaitsForTheScoreAndDoesNotRestartTheSameTrack()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        var run = new DragonsongRun([new BoundaryBlock(8.6f), new BoundaryBlock(12.6f)]);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), null, 0, 2026));
        for (var i = 0; i < 3 * 60; i++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(run.BlockIndex, Is.Zero, "An empty event queue must not skip the musical rest.");
        for (var i = 0; i < 90; i++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(run.BlockIndex, Is.EqualTo(1));
        var music = fake.Timeline.Rows.Where(r => r.GetValueOrDefault("kind") == "bgm").ToArray();
        Assert.That(music, Has.Length.EqualTo(1));
        Assert.That(music[0]["detail"], Is.EqualTo("seconds_in=8.60"));
    }

    [Test]
    public void NaturalBoundaryKeepsPlayerAndPendingWorkButRemovesOldActors()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10000;
        using var game = new Game();
        Install(game);
        var first = new BoundaryBlock();
        var next = new BoundaryBlock();
        var run = new DragonsongRun([first, next]);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), null, 0, 2026));
        for (var i = 0; i < 30; i++) fake.Frame(1f / 60f, game.Tick);
        var player = game.Player!;
        Assert.That(player.TrySpendMana(1234), Is.True);
        player.AddStatus(1211, 100f);
        var mana = fake.BattleCharas.Player.Mana;
        var entity = player.EntityId;
        var pendingRan = false;
        game.Events.Add(.7f, () => pendingRan = true);
        for (var i = 0; i < 120; i++) fake.Frame(1f / 60f, game.Tick);
        Assert.Multiple(() =>
        {
            Assert.That(run.BlockIndex, Is.EqualTo(1));
            Assert.That(game.Player, Is.SameAs(player));
            Assert.That(game.Player!.EntityId, Is.EqualTo(entity));
            Assert.That(fake.BattleCharas.Player.Mana, Is.EqualTo(mana));
            Assert.That(player.HasStatus(1211), Is.True);
            Assert.That(pendingRan, Is.True);
            Assert.That(first.Actor!.IsActive, Is.False);
            Assert.That(next.Actor!.IsActive, Is.True);
        });
        game.Reset();
        for (var i = 0; i < 120; i++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(game.Events.IsEmpty, Is.True);
        Assert.That(next.Actor!.IsActive, Is.False);
    }

    [TestCase(1)]
    [TestCase(2026)]
    public void ProtectedContinuousPracticeReachesEveryBlock(int seed)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        game.GodMode = true;
        var run = new DragonsongRun();
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, seed));
        DebugBotControl.Enabled = true;
        var visited = new HashSet<int>();
        try
        {
            for (var i = 0; i < 1500 * 60; i++)
            {
                fake.Frame(1f / 60f, game.Tick);
                visited.Add(run.BlockIndex);
                if (run.BlockIndex == 14 && game.Events.IsEmpty) break;
            }
            Assert.That(visited.Order(), Is.EqualTo(Enumerable.Range(0, 15)));
            Assert.That(game.Events.IsEmpty, Is.True);
            Assert.That(game.Paused, Is.False);
        }
        finally { DebugBotControl.Enabled = false; }
    }

    // P4.5's rewind straight into P5's opening, then Death of the Heavens at P5 80s, on one P5 track.
    [Test]
    public void PhaseFiveRunChainsTheRewindTheOpeningAndBothHalves()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        game.GodMode = true;
        var run = new DragonsongP5Run();
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DebugBotControl.Enabled = true;
        var starts = new Dictionary<int, float>();
        try
        {
            for (var i = 0; i < 400 * 60; i++)
            {
                fake.Frame(1f / 60f, game.Tick);
                starts.TryAdd(run.BlockIndex, game.Events.Elapsed);
                if (run.BlockIndex == 2 && game.Events.IsEmpty) break;
            }
        }
        finally { DebugBotControl.Enabled = false; }
        var lead = AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens.DragonsongP5WrathOfTheHeavensScenario.IntroLead;
        Assert.That(starts.Keys.Order(), Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(starts[1], Is.EqualTo(64.78f).Within(0.5f), "P5 opens as the rewind ends.");
        Assert.That(starts[2] - starts[1], Is.EqualTo(lead + 80f).Within(0.1f), "Death of the Heavens starts at P5 80s.");
        var p5Music = fake.Timeline.Rows.Where(r => r.GetValueOrDefault("kind") == "bgm" && r["id"] == "925").ToArray();
        Assert.That(p5Music, Has.Length.EqualTo(1), "One P5 track across both halves.");
        Assert.That(float.Parse(p5Music[0]["t"], System.Globalization.CultureInfo.InvariantCulture) - starts[1],
            Is.EqualTo(lead - AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens.DragonsongP5WrathOfTheHeavensScenario.MusicLead).Within(0.05f));
    }

    // The party waits through the P6-P7 interlude where P7 opens, so the first Exaflare's Edge finds it
    // in formation (it used to wipe when P7 began with the party still on the Touchdown spots).
    [TestCase(2026)]
    [TestCase(7)]
    public void TouchdownIntoPhaseSevenSurvivesTheFirstExaflares(int seed)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        var run = new DragonsongRun([new AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6TouchdownScenario(),
            new AnoMech.Scenarios.Dragonsong.P7DragonKing.DragonsongP7Scenario()]);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, seed));
        DebugBotControl.Enabled = true;
        float? p7Start = null;
        try
        {
            for (var i = 0; i < 260 * 60; i++)
            {
                fake.Frame(1f / 60f, game.Tick);
                if (run.BlockIndex == 1) p7Start ??= game.Events.Elapsed;
                if (p7Start is { } s && game.Events.Elapsed > s + 25f) break;
            }
        }
        finally { DebugBotControl.Enabled = false; }
        Assert.That(p7Start, Is.Not.Null);
        Assert.That(game.World.Party.ActiveMembers().Where(m => !m.IsAlive()), Is.Empty);
    }

    // Final Chorus waits for Nidhogg's model (here never drawn, so the full second) in a run too. Its fog
    // and Hraesvelgr's wings come with the cast; sent on the first frame they never showed (video 2 diff).
    [Test]
    public void FinalChorusWaitsForNidhoggsModelWhenReachedFromAnEarlierBlock()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        game.GodMode = true;
        var run = new DragonsongRun([new BoundaryBlock(), new AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario()]);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
        float? p3Start = null, chorus = null;
        for (var i = 0; i < 30 * 60 && chorus is null; i++)
        {
            fake.Frame(1f / 60f, game.Tick);
            if (run.BlockIndex == 1) p3Start ??= game.Events.Elapsed;
            if (p3Start != null && fake.BattleCharas.ActionEffects.Any(x => x.Effect.ActionId == DragonsongConstants.ActionId.FinalChorus))
                chorus = game.Events.Elapsed;
        }
        Assert.That(p3Start, Is.GreaterThan(1f), "P3 must start after the old absolute deadline to test it.");
        Assert.That(chorus - p3Start, Is.EqualTo(1.05f).Within(0.1f));
        // Aimed at Nidhogg himself, as logged, so the target-side wings play.
        var effect = fake.BattleCharas.ActionEffects.First(x => x.Effect.ActionId == DragonsongConstants.ActionId.FinalChorus);
        Assert.That(effect.Effect.Targets?.Select(t => t.Id.ObjectId), Is.EqualTo(new[] { effect.Source }));
    }

    private static void Install(Game game)
    {
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
    }

    private sealed class BoundaryBlock(float musicOffset = 0) : IScenario
    {
        public string Name => "boundary probe";
        public IPhase Phase => DragonsongZone.Thordan;
        public float BgmSecondsAtStart => musicOffset;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public SimEnemy? Actor;
        public void Run(SimWorld world, int? ai)
        {
            world.Events.Add(0, () => Actor = world.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.KingThordan)));
            world.Events.Add(1, () => { });
        }
    }
}
