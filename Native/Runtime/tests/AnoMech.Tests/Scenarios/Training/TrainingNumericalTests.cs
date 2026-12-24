using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios.Training;

namespace AnoMech.Tests;

public sealed class TrainingNumericalTests
{
    [Test]
    public void EveryLayoutOffersAnExplicitLevel90ProfileAndRejectsSilentFallback()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new TrainingControlDuty(game);
        var phases = duty.Describe().phases;
        var originals = new[] { "dummies1", "dummies3", "dummies5", "close1", "movement1" };
        Assert.That(phases.Where(p => TrainingControlDuty.RequestedLevel(p.id) == 0).Select(p => p.id), Is.EqualTo(originals));
        Assert.That(phases.Where(p => TrainingControlDuty.RequestedLevel(p.id) == 80 && p.available && p.name.Contains("475"))
            .Select(p => p.id), Is.EqualTo(originals.Select(id => "lv80." + id)));
        Assert.That(phases.Where(p => TrainingControlDuty.RequiresLevel90(p.id) && p.available && p.name.Contains("605"))
            .Select(p => p.id), Is.EqualTo(originals.Select(id => "lv90." + id)));
        Assert.That(TrainingControlDuty.RequiresLevel90("dummies1"), Is.False);
        Assert.That(TrainingControlDuty.RequiresLevel90(null), Is.False);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60, game.Tick);
        bool? accepted = null;
        duty.Start("lv90.dummies1", 123, result => accepted = result.Succeeded);
        Assert.That(accepted, Is.False);
        duty.Start("lv80.dummies1", 123, result => accepted = result.Succeeded);
        Assert.That(accepted, Is.False);
        Assert.That(game.ActiveScenario, Is.Null);
        game.Leave();
        fake.Frame(1f / 60, game.Tick);
    }

    [TestCase("", "lv90.dummies1", false, true)]
    [TestCase("lv90.dummies1", "lv90.dummies1", true, true)]
    [TestCase("lv90.dummies1", "lv90.movement1", true, true)]
    [TestCase("lv90.dummies1", "dummies1", true, false)]
    [TestCase("dummies1", "movement1", true, true)]
    [TestCase("close1", "dummies5", false, false)]
    public void LayoutSwitchPreservesAnExplicitlySelectedProfile(string current, string next, bool selected, bool expected)
        => Assert.That(GameRuntimeControlAdapter.KeepTrainingLevel90(current, next, selected), Is.EqualTo(expected));

    [Test]
    public void CapturedPreviewReportsActualSynchronizedAttributesWithoutActivatingTheProfile()
    {
        FakeGame.Install(); using var game = new Game();
        using var combat = new ClientCombatRuntime(game);
        var request = Core.Combat.CombatAttributeProfileTests.Request(22);
        var dsr = CombatAttributeProfile.Compose(request);
        var current = CombatAttributeProfile.Compose(request with { Profile = CombatAttributeProfile.Unsynced100 });
        var capture = new CombatAttributeObservation(1, 2, DateTimeOffset.UtcNow, current, dsr, "test", new string('a', 64));
        typeof(ClientCombatRuntime).GetField("attributeCapture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(combat, capture);
        var view = combat.Capture();
        Assert.Multiple(() =>
        {
            Assert.That(view.level, Is.EqualTo(90));
            Assert.That(view.mainStat, Is.EqualTo(dsr.Numeric.MainStat));
            Assert.That(view.criticalHit, Is.EqualTo(dsr.HitAttributes.CriticalHit));
            Assert.That(view.directHit, Is.EqualTo(dsr.HitAttributes.DirectHit));
            Assert.That(view.profileScope, Does.Contain("尚未启用"));
            Assert.That(view.numericProfile, Is.Empty);
            Assert.That(ClientCombatRuntime.NumericalTrainingLevel, Is.EqualTo(100));
        });
    }

    [TestCase(1, 90)]
    [TestCase(3, 80)]
    [TestCase(3, 90)]
    [TestCase(5, 100)]
    public void RequestedDummyLevelAndCountSurviveSpawnAndRestart(int count, int level)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 22;
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        void Frame() => fake.Frame(1f / 60, game.Tick);
        Frame();
        for (var run = 0; run < 2; run++)
        {
            game.StartScenario(new RunScenarioParams(new TrainingScenario(count, (byte)level), new LocalPartyProvider { Solo = true }, null, 0, 7));
            Frame();
            var enemies = game.World.Children.OfType<SimEnemy>().ToArray();
            Assert.That(enemies.Length, Is.EqualTo(count));
            Assert.That(enemies.All(e => e.SpawnConfig.Level == level && e.MaxHealth == 50_000_000), Is.True);
        }
        game.Leave(); Frame();
        Assert.That(game.Zone, Is.Null);
    }

    [Test]
    public void TrainingAdmitsExplicitActualEquipmentWithoutChangingItsUnsyncedDefault()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var combat = new ClientCombatRuntime(game);
        Assert.That(combat.IsDsrAttributeWorld, Is.False);
        Assert.That(TrainingZone.Instance.AppliesDutySync, Is.False);
        Assert.That(ClientCombatRuntime.NumericalTrainingLevel, Is.EqualTo(100));
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60, game.Tick);
        Assert.That(combat.IsDsrAttributeWorld, Is.True);
        game.Leave(); fake.Frame(1f / 60, game.Tick);
        Assert.That(combat.IsDsrAttributeWorld, Is.False);
    }
}
