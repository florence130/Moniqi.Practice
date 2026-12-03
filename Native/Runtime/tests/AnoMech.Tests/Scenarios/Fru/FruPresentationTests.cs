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
    public void PandoraRestoresTheLimitGaugeOnceDuringTheFinalCast()
    {
        using var pull = new Pull();
        pull.Start(FruEncounterScenario.FromStage(EdenPhase.Pandora));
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
    }

    [Test]
    public void CountdownCuesReachThePartyAtTheOpeningBoundaryAndRestartCleanly()
    {
        using var pull = new Pull();
        pull.Start(new FruEncounterScenario());
        pull.Until(() => pull.Messages.Any(m => m.Text == "Pull in 5 seconds."), 11);
        Assert.That(pull.Scenario.PartyPreparation, Is.True);
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        pull.Messages.Clear();
        pull.Start(new FruEncounterScenario());
        pull.Until(() => pull.Messages.Any(m => m.Text == "Pull in 1 second."), 15);
        Assert.That(pull.Scenario.PartyPreparation, Is.True);
        Assert.That(pull.Scenario.DamageTargets, Is.Empty);
        pull.Until(() => pull.Messages.Any(m => m.Text == "Engage!"), 1.2f);
        Assert.That(pull.Scenario.DamageTargets.Single().BNpcBaseId, Is.EqualTo((uint)EdenActor.Fatebreaker));
        Assert.That(pull.Messages.Select(m => m.Text), Is.EqualTo(new[] { "Pull in 15 seconds.", "Pull in 10 seconds.",
            "Pull in 5 seconds.", "Pull in 4 seconds.", "Pull in 3 seconds.", "Pull in 2 seconds.", "Pull in 1 second.", "Engage!" }));
        var due = new[] { 0, 5, 10, 11, 12, 13, 14, 15 };
        for (int i = 0; i < due.Length; i++) Assert.That(pull.Messages[i].Time, Is.EqualTo(due[i]).Within(.05));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PracticeShowsTheOriginalPandoraDefeatAndHonorsTheMusicSetting(bool mute)
    {
        using var pull = new Pull(mute);
        pull.Start(FruEncounterScenario.FromStage(EdenPhase.Pandora));
        var boss = pull.Target(EdenActor.Pandora, 1);
        var player = pull.Game.World.Party.Player!;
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
        var rows = pull.Fake.Timeline.Rows.Where(r => r["actor"] == id &&
            (r["kind"] == "despawn" || r["kind"] == "ac" && r["id"] is "0xE" or "0x27"));
        Assert.That(rows.Select(r => r["kind"] == "despawn" ? "despawn" : r["id"]), Is.EqualTo(new[] { "0xE", "0x27", "despawn" }));
        Assert.That(boss.IsActive, Is.False);
        Assert.That(pull.WinTracks, Is.EqualTo(mute ? 0 : 1));
        var closingMusic = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "bgm" && r["id"] is "fade" or "18").ToArray();
        Assert.That(closingMusic.Select(r => r["id"]), Is.EqualTo(mute ? Array.Empty<string>() : new[] { "fade", "18" }));
        Assert.That(pull.Messages.Select(m => m.Text), Is.EqualTo(new[] { "Stage practice complete." }));
        Assert.That(GameRuntimeControlAdapter.DutyComplete(pull.Scenario, SessionStatus.Succeeded), Is.False);
        Assert.That(pull.Scenario.CanComplete, Is.False);
    }

    [Test]
    public void RestartDuringPandorasDeathRetiresTheOldPresentation()
    {
        using var pull = new Pull();
        pull.Start(FruEncounterScenario.FromStage(EdenPhase.Pandora));
        var old = pull.Target(EdenActor.Pandora, 1);
        pull.Hit(old);
        pull.Start(FruEncounterScenario.FromStage(EdenPhase.Pandora));
        var current = pull.Target(EdenActor.Pandora, 1);
        pull.Until(() => pull.Game.Events.Elapsed >= 12, 13);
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
        var boss = pull.Target(EdenActor.Pandora, 100);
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
        Assert.That(pull.WinTracks, Is.EqualTo(1));
        Assert.That(pull.Messages.Count(m => m.Text == "Futures Rewritten (Ultimate) complete."), Is.EqualTo(1));
    }
}
