using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using Moniqi.Control.Protocol;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongConsoleFlowTests
{
    private readonly List<string> messages = [];
    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongControlDuty duty = null!;
    private string directory = "";

    [SetUp]
    public void SetUp()
    {
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 25;
        game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Game), game);
        directory = Directory.CreateTempSubdirectory("dragonsong-").FullName;
        duty = new(game, directory);
        messages.Clear();
        game.World.Announced += messages.Add;
        duty.Enter(r => Assert.That(r.Succeeded, Is.True));
        Frame();
    }

    [TearDown]
    public void TearDown()
    {
        game.Dispose();
        Directory.Delete(directory, true);
    }

    private void Frame() => fake.Frame(.04f, game.Tick);
    private void Until(float time)
    {
        while (game.Events.Elapsed < time && !game.Paused) Frame();
        Assert.That(game.Paused, Is.False);
    }
    private DragonsongRun Start(string entry, int seed = 1079)
    {
        ControlOutcome? result = null;
        duty.Start(entry, seed, r => result = r);
        Frame();
        Assert.That(result?.Succeeded, Is.True);
        return (DragonsongRun)game.ActiveScenario!;
    }
    private SimEnemy Boss(uint type) => game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == type && e.IsActive);

    [TestCase("P1.5"), TestCase("P2"), TestCase("P4.5")]
    public void BothPickersResolveTheSameSavedOpeningAndSeed(string phase)
    {
        var stages = new[] { DragonsongZone.Knights, DragonsongZone.PureOfHeart, DragonsongZone.Thordan,
            DragonsongZone.Nidhogg, DragonsongZone.Eyes, DragonsongZone.Rescue, DragonsongZone.ThordanReturns,
            DragonsongZone.Dragons, DragonsongZone.DragonKing };
        var saved = stages.Single(p => p.Name == phase);
        new DragonsongPracticeSave(directory).Record(saved, 912);
        duty = new(game, directory);
        var catalog = duty.Describe();
        var entries = PracticeEntry.Available(catalog);
        Assert.That(entries.Select(e => e.Id), Is.EqualTo(stages.Select(p => PracticeEntry.ForStage("dragonsong", p.Name)!.Id)
            .Append(DragonsongControlDuty.ResumeId)));
        Assert.That(entries.Last().Group, Is.EqualTo(PracticeEntry.ResumeGroup));
        var selected = PracticeEntry.ForStage("dragonsong", phase)!;
        Assert.That(PracticeEntry.WithCustomSeed(catalog, DragonsongControlDuty.ResumeId), Is.EqualTo(selected.Id));
        Assert.That(Start(DragonsongControlDuty.ResumeId, -10).Opening.Phase, Is.SameAs(saved));
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(selected.Id));
        Assert.That(game.World.Rng.Seed, Is.EqualTo(912));
    }

    [Test]
    public void OrdinaryDragonsongTeachingFollowsBothLiveSlashMarks()
    {
        game.GodMode = true;
        game.World.Teaching.Enabled = true;
        Start(nameof(DragonsongRun));
        var frames = new List<object>();
        var truth = new Dictionary<string, bool>();
        for (int step = 0; step < 2000; step++)
        {
            Frame();
            if (step % 5 != 0 || game.World.Teaching.Read() is not { } cue || !cue.title.StartsWith("多维空间斩")) continue;
            truth[cue.title] = cue.instruction.Contains("你有点名");
            Assert.That(cue.hasPoint, Is.True);
            var actors = game.World.Party.FilledSlots().Select(s => new { role = (int)s.role, you = s.member == game.Player,
                name = "", x = s.member.Position.X, z = s.member.Position.Z }).Concat(game.World.Children.OfType<SimEnemy>()
                .Where(e => e.Targetable && e.IsAlive()).Select(e => new { role = -1, you = false, name = e.DisplayName, x = e.Position.X, z = e.Position.Z })).ToArray();
            frames.Add(new { t = game.Events.Elapsed, cue.title, cue.instruction, cue.possible, cue.hasPoint, cue.x, cue.z, actors });
        }
        Assert.That(truth.Count, Is.EqualTo(2));
        Assert.That(truth.Values, Is.EquivalentTo(new[] { true, false }));
        if (Environment.GetEnvironmentVariable("MONIQI_TEACHING_PREVIEW") is { Length: > 0 } path)
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(frames));
    }

    [TestCase(nameof(DragonsongRun), BNpcBaseId.SerGrinnaux)]
    [TestCase(nameof(DragonsongThordanCheckpoint), BNpcBaseId.KingThordan)]
    public void OpeningCountsDownWithoutDamageOrPassiveGauge(string entry, uint bossId)
    {
        Start(entry);
        Until(14.6f);
        Assert.That(messages, Is.EqualTo(new[] { 15, 10, 5, 4, 3, 2, 1 }.Select(n => $"距离开战还有 {n} 秒。")));
        var boss = Boss(bossId);
        Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth));
        CombatDamageAdmissionState Admission() => DragonsongFight.QuoteOutgoingDamage(game.World, game.Player!, boss,
            CombatDamageCategory.Direct, 152).State;
        Assert.That(Admission(), Is.EqualTo(CombatDamageAdmissionState.Denied));
        Until(15.2f);
        Assert.That(messages.Count(m => m == "开战！"), Is.EqualTo(1));
        Assert.That(Admission(), Is.EqualTo(CombatDamageAdmissionState.Allowed));
        Assert.That(game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
        Assert.That(Boss(bossId), Is.SameAs(boss));
    }

    [Test]
    public void AutomaticPullWaitsForTheConfirmedCasterAtTheCountdownBoundary()
    {
        game.RunStarting += (parameters, _) => ((DragonsongP1KnightsScenario)((DragonsongRun)parameters.Scenario).Opening)
            .ConfigurePreparation(_ => true, precast: true);
        var knights = (DragonsongP1KnightsScenario)Start(nameof(DragonsongRun)).Opening;
        var opening = DragonsongFight.Of(game.World)!;
        Until(2);
        opening.OpeningCastStarted(game.World, game.Player!, 152, 3);
        Until(12.1f);
        Assert.That(knights.StartedAt, Is.Null);
        var release = game.Events.Elapsed + 3;
        opening.OpeningCastStarted(game.World, game.Player!, 152, 3);
        Until(15.25f);
        Assert.That(knights.StartedAt, Is.InRange(release, release + .08f));
        Assert.That(messages.Count(m => m == "开战！"), Is.EqualTo(1));
    }

    [Test]
    public void FailedPreparationKeepsTheEncounterUnpulled()
    {
        game.RunStarting += (parameters, _) => ((DragonsongP1KnightsScenario)((DragonsongRun)parameters.Scenario).Opening)
            .ConfigurePreparation(_ => false, precast: true);
        var knights = (DragonsongP1KnightsScenario)Start(nameof(DragonsongRun)).Opening;
        Until(20.5f);
        Assert.That(knights.PreparationFailed, Is.True);
        Assert.That(knights.StartedAt, Is.Null);
        Assert.That(messages, Does.Not.Contain("开战！"));
        Assert.That(game.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == BNpcBaseId.SerGrinnaux), Is.False);
        Assert.That(game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PullMusicStartsOnceAtTheFullOpeningUnlessMuted(bool muted)
    {
        Plugin.Config.SuppressBgm = muted;
        Start(nameof(DragonsongThordanCheckpoint));
        int Tracks() => fake.Timeline.Rows.Count(r => r["kind"] == "bgm" && r["id"] == "921");
        Until(14.8f);
        Assert.That(Tracks(), Is.Zero);
        Until(15.25f);
        Assert.That(Tracks(), Is.EqualTo(muted ? 0 : 1));
        Assert.That(messages.Count(m => m == "开战！"), Is.EqualTo(1));
    }

    [Test]
    public void JumpDuringCountdownCancelsTheOldPullAndDoesNotEarnTheJumpedPhase()
    {
        Start(nameof(DragonsongRun));
        Until(6);
        int before = messages.Count;
        Start(nameof(DragonsongP3DiveFromGraceScenario));
        Until(16);
        Assert.That(messages.Skip(before).Any(m => m.Contains("开战")), Is.False);
        Assert.That(duty.Describe().phases.Any(p => p.id == DragonsongControlDuty.ResumeId), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NaturalTransitionPersistsOnlyUnprotectedProgressAndReopensWithItsSeed(bool protectedPractice)
    {
        game.GodMode = protectedPractice;
        var run = Start(nameof(DragonsongP2UltimateEndScenario));
        Until(1);
        var original = Boss(BNpcBaseId.KingThordan);
        original.ApplyDamage(original.Health, 7, source: game.Player);
        Until(9);
        Assert.That(run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        duty = new(game, directory);
        Assert.That(duty.Describe().phases.Any(p => p.id == DragonsongControlDuty.ResumeId), Is.EqualTo(!protectedPractice));
        if (protectedPractice) return;
        var restored = Start(DragonsongControlDuty.ResumeId, -5);
        Assert.That(restored.Opening.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(game.World.Rng.Seed, Is.EqualTo(1079));
        Assert.That(restored.FinalVictory, Is.False);
    }

    [Test]
    public void SavedThordanUsesTheFullOpeningAndKeepsHigherProgress()
    {
        var save = new DragonsongPracticeSave(directory);
        save.Record(DragonsongZone.Thordan, -7);
        save.Record(DragonsongZone.PureOfHeart, 4);
        duty = new(game, directory);
        Assert.That(Start(DragonsongControlDuty.ResumeId), Is.TypeOf<DragonsongThordanCheckpoint>());
        Assert.That(game.World.Rng.Seed, Is.EqualTo(-7));
        Assert.That(Boss(BNpcBaseId.KingThordan).Health, Is.EqualTo(Boss(BNpcBaseId.KingThordan).MaxHealth));
    }

    [TestCase("{}")]
    [TestCase("broken")]
    [TestCase("{\"Phase\":\"P99\",\"Seed\":2}")]
    public void InvalidFileCannotStartADifferentPractice(string json)
    {
        File.WriteAllText(Path.Combine(directory, "dragonsong-practice-v1.json"), json);
        duty = new(game, directory);
        Assert.That(duty.Describe().phases.Any(p => p.id == DragonsongControlDuty.ResumeId), Is.False);
        duty.Start(DragonsongControlDuty.ResumeId, 0, r => Assert.That(r.Succeeded, Is.False));
        Assert.That(game.ActiveScenario, Is.Null);
    }
}
