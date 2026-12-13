using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruPresentationTests
{
    private sealed class Pull : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly List<(float Time, string Text)> Messages = [];
        internal FruEncounterScenario Scenario => (FruEncounterScenario)Game.ActiveScenario!;
        internal int WinTracks => Fake.Timeline.Rows.Count(r => r["kind"] == "bgm" && r["id"] == "18");

        internal Pull(bool mute = false)
        {
            Fake.BattleCharas.Player.ClassJob = 35;
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { SuppressBgm = mute });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.GodMode = true;
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            Game.World.Announced += text => Messages.Add((Game.Events.Elapsed, text));
        }

        internal void Start(FruEncounterScenario scenario)
        {
            Game.StartScenario(scenario.CreateRun(1079));
            Frame();
            // This fixture supplies the HP inputs and isolates the presentation from job rotations.
            foreach (var bot in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        }

        internal void StartAfterCountdown(EdenPhase phase)
        {
            Start(FruEncounterScenario.FromStage(phase));
            FruTestPull.FinishCountdown(Fake, Game, Scenario);
        }

        internal void Frame() => Fake.Frame(.04f, Game.Tick);
        internal void Until(Func<bool> ready, float timeout)
        {
            for (int i = 0; !ready() && i < Math.Ceiling(timeout / .04); i++) Frame();
            Assert.That(ready(), Is.True, $"Stage {Scenario.CombatPhase} at {Game.Events.Elapsed:F2}");
        }

        internal SimEnemy Target(EdenActor actor, float timeout)
        {
            Until(() => Scenario.DamageTargets.Any(boss => boss.BNpcBaseId == (uint)actor), timeout);
            return Scenario.DamageTargets.First(boss => boss.BNpcBaseId == (uint)actor);
        }

        internal void Hit(SimEnemy target)
        {
            Assert.That(target.ApplyDamage(target.Health, 4243, source: Game.World.Party.Player), Is.Positive);
            Frame();
        }

        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void LocalEntryShowsOneProtectedFatebreakerBeforeStartAndHandsItToThePull()
    {
        using var pull = new Pull();
        SimEnemy[] Breakers() => pull.Game.World.Children.OfType<SimEnemy>()
            .Where(enemy => enemy.BNpcBaseId == (uint)EdenActor.Fatebreaker && enemy.IsActive).ToArray();
        for (int i = 0; i < 500; ++i) pull.Frame();
        var original = Breakers().Single();
        Assert.That(pull.Fake.Zone.ArenaViewInitializations, Is.EqualTo(1));
        var snapshot = pull.Fake.Timeline.Rows.Last(r => r["kind"] == "map_effect_snapshot");
        Assert.That(snapshot["detail"], Is.EqualTo($"states={string.Join(",", FruZone.Instance.DutyInitData.MapEffectSnapshot)}"));
        Assert.That(pull.Game.ActiveScenario, Is.Null);
        Assert.That(original.SpawnConfig.Engaged, Is.False);
        Assert.That(original.Targetable, Is.True);
        Assert.That(original.ApplyDamage(original.MaxHealth, 1), Is.Zero);
        pull.Start(new FruEncounterScenario());
        Assert.That(pull.Scenario.CountdownTarget, Is.SameAs(original));
        pull.Until(() => pull.Messages.Any(m => m.Text == "距离开战还有 1 秒。"), 15);
        Assert.That(original.ApplyDamage(original.MaxHealth, 1), Is.Zero);
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        Assert.That(pull.Fake.BattleCharas.ActionEffects.Any(x => x.Effect.ActionId == 40116), Is.False);
        Assert.That(pull.Target(EdenActor.Fatebreaker, 1.2f), Is.SameAs(original));
        Assert.That(Breakers(), Is.EqualTo(new[] { original }));
        pull.Game.Reset();
        pull.Frame();
        var replacement = Breakers().Single();
        Assert.That(replacement, Is.Not.SameAs(original));
        pull.Start(FruEncounterScenario.FromStage(EdenPhase.Usurper));
        Assert.That(Breakers(), Is.Empty);
        pull.Game.Reset();
        pull.Frame();
        Assert.That(Breakers(), Has.Length.EqualTo(1));
        pull.Game.Leave();
        pull.Frame();
        Assert.That(Breakers(), Is.Empty);
    }

    [TestCase(EdenPhase.Both)]
    [TestCase(EdenPhase.Pandora)]
    public void StageStartsWhenEnemyModelsArriveThreeFramesLater(EdenPhase stage)
    {
        using var pull = new Pull();
        pull.Frame();
        pull.Fake.BattleCharas.PacketSpawnFrames = (3, 3);
        pull.StartAfterCountdown(stage);
        var expected = stage == EdenPhase.Both ? EdenActor.JointUsurper : EdenActor.Pandora;
        var boss = pull.Target(expected, 2);
        Assert.That(boss.Health, Is.EqualTo(FruEncounterRules.Maximum(expected)));
        Assert.That(boss.ApplyDamage(123, 4243, source: pull.Game.World.Party.Player), Is.EqualTo(123));
    }

    [Test]
    public void FullPullShowsEightSkyImagesAndOnlyThreeFire()
    {
        using var pull = new Pull();
        var duty = new FruControlDuty(pull.Game, developmentEntry: true);
        Assert.That(duty.Describe().phases.First(p => p.available).id, Is.EqualTo(nameof(FruEncounterScenario)));
        pull.Start(new FruEncounterScenario());
        var boss = pull.Target(EdenActor.Fatebreaker, 17);
        SimEnemy[] Images() => pull.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.BNpcBaseId == 17820 && e.IsActive).ToArray();
        pull.Until(() => Images().Length == 8, 45);
        var ring = Images();
        Assert.That(ring.Select(e => e.Position).Distinct().Count(), Is.EqualTo(8));
        var blades = ring.Where(e => e.SpawnConfig.ModelState == 4).ToArray();
        Assert.That(blades.Length, Is.EqualTo(3));
        var releases = pull.Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == "40157");
        pull.Until(() => releases.Count() == 3, 12);
        Assert.That(releases.Select(row => row["actor"]), Is.EquivalentTo(blades.Select(e => e.EntityId.ToString("X8"))));
        pull.Until(() => ring.All(e => !e.IsActive) && boss.Targetable, 40);
        Assert.That(pull.Target(EdenActor.Fatebreaker, 1), Is.SameAs(boss));
    }

    [Test]
    public void FreshStageReplacesArenaSlotsAndOpeningRestoresEntryWeatherAndTalk()
    {
        using var pull = new Pull();
        pull.Start(FruEncounterScenario.FromStage(EdenPhase.Both));
        var states = FruZone.Instance.DutyInitData.MapEffectSnapshot.ToArray();
        foreach (var (slot, state) in FruZone.P4.ArenaMapEffectOverrides) states[slot] = state;
        var snapshots = pull.Fake.Timeline.Rows.Where(row => row["kind"] == "map_effect_snapshot");
        Assert.That(snapshots.Last()["detail"], Is.EqualTo($"states={string.Join(",", states)}"));
        pull.Start(new FruEncounterScenario());
        Assert.That(pull.Fake.Timeline.Rows.Last(row => row["kind"] == "weather")["id"], Is.EqualTo("2"));
        Assert.That(snapshots.Last()["detail"], Is.EqualTo($"states={string.Join(",", FruZone.Instance.DutyInitData.MapEffectSnapshot)}"));
        int start = pull.Fake.Timeline.Rows.Count;
        var talks = pull.Fake.Timeline.Rows.Skip(start).Where(row => row["kind"] == "director" && row["id"] == "0x80000027");
        pull.Until(() => talks.Count() >= 3, 170f);
        Assert.That(pull.Game.World.Children.OfType<SimEnemy>().Any(e => e.Casting.ActionId == 40128), Is.True);
        var actor = pull.Target(EdenActor.Fatebreaker, 1f);
        Assert.That(talks.Select(row => row["p"]), Is.EqualTo(Enumerable.Range(0, 3).Select(line =>
            SimTimeline.Params(0x80000027, (uint)line, 2, 9707, actor.EntityId, 0, 0))));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IceKeepsGaiaThroughJunctionAndRetiresHerCuesOnRestart(bool muted)
    {
        using var pull = new Pull(muted);
        pull.StartAfterCountdown(EdenPhase.Ice);
        var gaia = pull.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 17830);
        var actorId = gaia.EntityId;
        for (int i = 0; i < 4; i++) pull.Hit(pull.Target(EdenActor.Light, 20));
        pull.Hit(pull.Target(EdenActor.Veil, 1));
        pull.Until(() => pull.Fake.Timeline.Rows.Any(r => r["p"] == SimTimeline.Params(0x80000027, 23, 2, 9326, actorId, 0, 0)), 1);
        Assert.That(gaia.IsActive, Is.True);
        Assert.That(pull.Fake.Timeline.Rows.Count(r => r["kind"] == "spawn" && r["id"] == "17830"), Is.EqualTo(1));
        Assert.That(pull.Fake.Timeline.Rows.Count(r => r["kind"] == "yell" && r["id"] == "18313"), Is.EqualTo(1));
        var tracks = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "bgm").Select(r => r["id"]);
        Assert.That(tracks, Is.EqualTo(muted ? Array.Empty<string>() : new[] { "20136", "20105" }));
        pull.StartAfterCountdown(EdenPhase.Pandora);
        int restarted = pull.Fake.Timeline.Rows.Count;
        pull.Until(() => pull.Game.Events.Elapsed > 31f, 32);
        Assert.That(gaia.IsActive, Is.False);
        Assert.That(pull.Fake.Timeline.Rows.Skip(restarted).Any(r => r["p"].StartsWith("0x80000027,0x18,") || r["id"] == "20105"), Is.False);
    }

    [Test]
    public void DestroyedDarkCrystalShowsGuardianInsteadOfPandora()
    {
        using var pull = new Pull();
        pull.StartAfterCountdown(EdenPhase.Ice);
        pull.Hit(pull.Target(EdenActor.Dark, 20));
        for (int i = 0; i < 4; i++) pull.Hit(pull.Target(EdenActor.Light, 1));
        pull.Hit(pull.Target(EdenActor.Veil, 1));
        pull.Hit(pull.Target(EdenActor.Oracle, 31));
        pull.Hit(pull.Target(EdenActor.JointOracle, 210));
        pull.Hit(pull.Target(EdenActor.JointUsurper, 1));
        pull.Until(() => pull.Game.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == 17838 && e.IsActive), 22);
        var guardian = pull.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 17838);
        Assert.That(guardian.Targetable, Is.False);
        uint id = guardian.EntityId;
        pull.Until(() => pull.Scenario.CombatPhase == EdenPhase.Wipe, 26);
        foreach (uint line in new uint[] { 31, 32 })
            Assert.That(pull.Fake.Timeline.Rows.Count(r => r["p"] == SimTimeline.Params(0x80000027, line, 2, 9814, id, 0, 0)), Is.EqualTo(1));
        Assert.That(pull.Fake.Timeline.Rows.Any(r => r["kind"] == "spawn" && r["id"] == "17839"), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PandoraRestoresTheLimitGaugeOnceDuringTheFinalCast(bool finishWithMeleeLimit)
    {
        using var pull = new Pull();
        pull.StartAfterCountdown(EdenPhase.Pandora);
        var boss = pull.Target(EdenActor.Pandora, 1);
        pull.Until(() => boss.Casting.ActionId == 40327, 255);
        var gauge = pull.Game.World.Party.LimitBreak;
        gauge.Set(.75f);
        var actorId = boss.EntityId.ToString("X8");
        pull.Until(() => pull.Fake.Timeline.Rows.Any(r => r["actor"] == actorId && r["kind"] == "ability" && r["id"] == "40327"), 13);
        var release = pull.Game.Events.Elapsed;
        Assert.That(gauge.FilledBars, Is.LessThan(3));
        pull.Until(() => gauge.FilledBars == 3, 1);
        Assert.That(pull.Game.Events.Elapsed - release, Is.InRange(.45f, .55f));
        gauge.Spend();
        for (int i = 0; i < 40; i++) pull.Frame();
        Assert.That(gauge.FilledBars, Is.Zero);
        Assert.That(boss.IsAlive(), Is.True);
        var dialogue = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "director" && r["id"] == "0x80000027")
            .Select(r => Convert.ToInt32(r["p"].Split(',')[1], 16));
        Assert.That(dialogue, Is.EqualTo(new[] { 36, 35, 39, 40, 41, 42, 34, 38, 43, 44, 37, 45, 46, 47, 48, 49, 50 }));
        uint entity = finishWithMeleeLimit ? 0xE0000000 : boss.EntityId;
        if (finishWithMeleeLimit) pull.Hit(boss);
        else pull.Until(() => pull.Scenario.CombatPhase == EdenPhase.Wipe, 15);
        uint line = finishWithMeleeLimit ? 51u : 52u;
        uint name = finishWithMeleeLimit ? FruConstants.BNpcNameId.RyneAndGaia : FruConstants.BNpcNameId.Pandora;
        Assert.That(dialogue.Count(value => value is 51 or 52), Is.EqualTo(1));
        Assert.That(pull.Fake.Timeline.Rows.Count(r => r["p"] == SimTimeline.Params(0x80000027, line, 2, name, entity, 0, 0)), Is.EqualTo(1));
    }

    [Test]
    public void NaturalUsurperEntryRetainsFatebreakersMusicPlayer()
    {
        using var pull = new Pull();
        pull.Start(new FruEncounterScenario());
        var original = pull.Target(EdenActor.Fatebreaker, 25);
        var music = (FakeBgm)AnoMech.Core.Native.Interfaces.Natives.Bgm;
        var before = music.Resets;
        var openerId = original.EntityId.ToString("X8");
        pull.Hit(original);
        Assert.That(original.Dead && original.IsActive, Is.True);
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        var rows = pull.Fake.Timeline.Rows;
        Assert.That(rows.Count(r => r["kind"] == "map_effect" && r["id"] == "23" && r["detail"].Contains("flags=0x20001")), Is.EqualTo(1));
        float reveal = pull.Game.Events.Elapsed;
        pull.Until(() => pull.Scenario.CombatPhase == EdenPhase.Usurper, 5);
        Assert.That(pull.Game.Events.Elapsed - reveal, Is.EqualTo(4.2f).Within(.08f));
        Assert.That(original.IsActive, Is.False);
        Assert.That(rows.Any(r => r["kind"] == "ac" && r["id"] == "0x27" && r["actor"] == openerId), Is.True);
        Assert.That(music.PhaseTracks, Is.EqualTo(new[] { 20134, 20135 }));
        Assert.That(music.Resets, Is.EqualTo(before));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FatebreakerMusicStartsOnlyAtEngagement(bool mute)
    {
        using var pull = new Pull(mute);
        pull.Start(new FruEncounterScenario());
        int Cues() => pull.Fake.Timeline.Rows.Count(r => r["kind"] == "bgm" && r["id"] == "20134");
        pull.Until(() => pull.Messages.Any(m => m.Text == "距离开战还有 1 秒。"), 15);
        Assert.That(Cues(), Is.Zero);
        pull.Until(() => pull.Messages.Any(m => m.Text == "战斗开始！"), 1.2f);
        Assert.That(Cues(), Is.EqualTo(mute ? 0 : 1));
    }

    [Test]
    public void CountdownCuesReachThePartyAtTheOpeningBoundaryAndRestartCleanly()
    {
        using var pull = new Pull();
        pull.Start(new FruEncounterScenario());
        pull.Until(() => pull.Messages.Any(m => m.Text == "距离开战还有 5 秒。"), 11);
        Assert.That(pull.Scenario.PartyPreparation, Is.True);
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        pull.Messages.Clear();
        pull.Start(new FruEncounterScenario());
        pull.Until(() => pull.Messages.Any(m => m.Text == "距离开战还有 1 秒。"), 15);
        Assert.That(pull.Scenario.PartyPreparation, Is.True);
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        pull.Until(() => pull.Messages.Any(m => m.Text == "战斗开始！"), 1.2f);
        Assert.That(pull.Scenario.DamageTargets.Single().BNpcBaseId, Is.EqualTo((uint)EdenActor.Fatebreaker));
        Assert.That(pull.Messages.Select(m => m.Text), Is.EqualTo(new[] { "距离开战还有 15 秒。", "距离开战还有 10 秒。",
            "距离开战还有 5 秒。", "距离开战还有 4 秒。", "距离开战还有 3 秒。", "距离开战还有 2 秒。", "距离开战还有 1 秒。", "战斗开始！" }));
        var due = new[] { 0, 5, 10, 11, 12, 13, 14, 15 };
        for (int i = 0; i < due.Length; i++) Assert.That(pull.Messages[i].Time, Is.EqualTo(due[i]).Within(.05));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PracticeShowsTheOriginalPandoraDefeatAndHonorsTheMusicSetting(bool mute)
    {
        using var pull = new Pull(mute);
        pull.StartAfterCountdown(EdenPhase.Pandora);
        var boss = pull.Target(EdenActor.Pandora, 1);
        var player = pull.Game.World.Party.Player!;
        // A retired entrance actor can have used this slot before Pandora spawned.
        int afterSpawn = pull.Fake.Timeline.Rows.Count;
        pull.Messages.Clear();
        var decoy = pull.Game.World.SpawnEnemy(boss.SpawnConfig)!;
        pull.Hit(decoy);
        Assert.That(pull.Scenario.CombatPhase, Is.EqualTo(EdenPhase.Pandora));
        pull.Scenario.OnDamageApplied(new(Guid.NewGuid(), 4243, new(player, player.EntityId, player.GameObjectId.Id),
            new(boss, boss.EntityId, boss.GameObjectId.Id), boss.Health, 0, boss.Health, [], pull.Game.World.DamageContext));
        Assert.That(pull.Scenario.DamageTargets, Is.EqualTo(new[] { boss }));
        pull.Hit(boss);
        Assert.That(pull.Scenario.CombatPhase, Is.EqualTo(EdenPhase.StagePracticeComplete));
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        Assert.That(boss.Dead && boss.IsActive, Is.True);
        Assert.That(pull.Messages, Is.Empty);
        Assert.That(pull.WinTracks, Is.Zero);
        var id = boss.EntityId.ToString("X8");
        pull.Until(() => pull.Messages.Count > 0, 12);
        var rows = pull.Fake.Timeline.Rows.Skip(afterSpawn).Where(r => r["actor"] == id &&
            (r["kind"] == "despawn" || r["kind"] == "ac" && r["id"] is "0xE" or "0x27"));
        Assert.That(rows.Select(r => r["kind"] == "despawn" ? "despawn" : r["id"]), Is.EqualTo(new[] { "0xE", "0x27", "despawn" }));
        Assert.That(boss.IsActive, Is.False);
        Assert.That(pull.WinTracks, Is.EqualTo(mute ? 0 : 1));
        var closingMusic = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "bgm" && r["id"] is "fade" or "18").ToArray();
        Assert.That(closingMusic.Select(r => r["id"]), Is.EqualTo(mute ? Array.Empty<string>() : new[] { "fade", "18" }));
        Assert.That(pull.Messages.Select(m => m.Text), Is.EqualTo(new[] { "阶段练习完成。" }));
        Assert.That(GameRuntimeControlAdapter.DutyComplete(pull.Scenario, SessionStatus.Succeeded), Is.False);
        Assert.That(pull.Scenario.CanComplete, Is.False);
    }

    [Test]
    public void RestartDuringPandorasDeathRetiresTheOldPresentation()
    {
        using var pull = new Pull();
        pull.StartAfterCountdown(EdenPhase.Pandora);
        var old = pull.Target(EdenActor.Pandora, 1);
        pull.Hit(old);
        pull.StartAfterCountdown(EdenPhase.Pandora);
        var current = pull.Target(EdenActor.Pandora, 1);
        Assert.That(pull.Messages.Any(m => m.Text == "阶段练习完成。"), Is.False);
        pull.Messages.Clear();
        var observeUntil = pull.Game.Events.Elapsed + 12;
        pull.Until(() => pull.Game.Events.Elapsed >= observeUntil, 13);
        Assert.That(old.IsActive, Is.False);
        Assert.That(current.IsAlive(), Is.True);
        Assert.That(pull.WinTracks, Is.Zero);
        Assert.That(pull.Messages, Is.Empty);
        Assert.That(pull.Scenario.CanComplete, Is.False);
    }

    [Test]
    public void ContinuousEntryFinishesOnlyAfterTheOriginalPandoraDeathPresentation()
    {
        using var pull = new Pull();
        pull.Start(new FruEncounterScenario());
        // Exercise the regular HP and phase gates with controlled party damage and protected seats.
        pull.Hit(pull.Target(EdenActor.Fatebreaker, 16));
        pull.Hit(pull.Target(EdenActor.Usurper, 6));
        for (int i = 0; i < 4; i++) pull.Hit(pull.Target(EdenActor.Light, 220));
        pull.Hit(pull.Target(EdenActor.Veil, 2));
        pull.Hit(pull.Target(EdenActor.Oracle, 31));
        pull.Hit(pull.Target(EdenActor.JointOracle, 210));
        pull.Hit(pull.Target(EdenActor.JointUsurper, 1));
        SimEnemy? Arriving() => pull.Game.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.IsActive && e.BNpcBaseId == (uint)EdenActor.Pandora);
        pull.Until(() => Arriving() != null, 95);
        var arriving = Arriving()!;
        Assert.That(arriving.Targetable, Is.False);
        Assert.That(arriving.ApplyDamage(arriving.MaxHealth, 1), Is.Zero);
        var fusionTalks = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "director" && r["id"] == "0x80000027")
            .Select(r => Convert.ToUInt32(r["p"].Split(',')[1], 16)).Where(line => line >= 54 || line == 33);
        Assert.That(fusionTalks, Is.EqualTo(new[] { 54, 55, 57 }));
        var boss = pull.Target(EdenActor.Pandora, 40);
        Assert.That(fusionTalks, Is.EqualTo(new[] { 54, 55, 57, 58, 59, 60, 61, 33 }));
        Assert.That(boss, Is.SameAs(arriving));
        var talks = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "director" && r["id"] == "0x80000027");
        var ryneLines = talks.Where(r => Convert.ToUInt32(r["p"].Split(',')[1], 16) is 58 or 60)
            .Select(r => r["p"].Split(',')).ToList();
        Assert.That(ryneLines.Select(parts => Convert.ToUInt32(parts[1], 16)), Is.EqualTo(new[] { 58, 60 }));
        Assert.That(ryneLines.Select(parts => Convert.ToUInt32(parts[3], 16)), Is.All.EqualTo(FruConstants.RyneBattleTalk));
        Assert.That(ryneLines.Select(parts => Convert.ToUInt32(parts[4], 16)), Is.All.EqualTo(0xE0000000u));
        foreach (var line in new uint[] { 61, 33 })
            Assert.That(talks.Count(r => r["p"] == SimTimeline.Params(0x80000027, line, 2, FruConstants.BNpcNameId.Pandora, boss.EntityId, 0, 0)), Is.EqualTo(1));
        pull.Hit(boss);
        Assert.That(pull.Scenario.CombatPhase, Is.EqualTo(EdenPhase.Clear));
        Assert.That(boss.IsActive && boss.Dead, Is.True);
        Assert.That(pull.Scenario.CanComplete, Is.False);
        Assert.That(pull.Game.World.SimEvents.Meter.Capture(pull.Game.Events.Elapsed).finished, Is.True);
        Assert.That(GameRuntimeControlAdapter.DutyComplete(pull.Scenario, SessionStatus.Succeeded), Is.False);
        pull.Until(() => pull.Scenario.CanComplete, 12);
        Assert.That(GameRuntimeControlAdapter.DutyComplete(pull.Scenario, SessionStatus.Running), Is.False);
        Assert.That(GameRuntimeControlAdapter.DutyComplete(pull.Scenario, SessionStatus.CompletedFailed), Is.False);
        Assert.That(GameRuntimeControlAdapter.DutyComplete(pull.Scenario, SessionStatus.Succeeded), Is.True);
        Assert.That(boss.IsActive, Is.False);
        Assert.That(pull.Fake.Timeline.Rows.Where(r => r["kind"] == "bgm").Select(r => r["id"]),
            Is.EqualTo(new[] { "20134", "20135", "20136", "20105", "20137", "20099", "fade", "18" }));
        Assert.That(pull.Messages.Count(m => m.Text == "光暗未来绝境战通关！"), Is.EqualTo(1));
    }
}
