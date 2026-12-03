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
