using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrBossHealthTests
{
    [TestCase("P2Thordan", 0x313C, 7439000u)]
    [TestCase("P3Nidhogg", 0x313D, 6449440u)]
    [TestCase("P5Thordan", 0x3143, 5821796u)]
    [TestCase("P6Dragons", 0x3144, 4535368u)]
    [TestCase("P6Dragons", 0x3145, 4535368u)]
    [TestCase("P7DragonKing", 0x3148, 12178508u)]
    [TestCase("P4Eyes", 0x3141, 3979000u)]
    [TestCase("P4Eyes", 0x3142, 4860608u, 2430304u)]
    [TestCase("P1Knights", 0x3139, 3337516u)]
    [TestCase("P1Knights", 0x313A, 3337516u)]
    public void DelayedSpawnUsesConfigurationAndNeverRefillsObservedDamage(string phase, int oid, uint maximum, uint? initial = null)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        fake.BattleCharas.PacketSpawnFrames = (4, 4);
        void Frames(int count = 1) { for (var i = 0; i < count; i++) fake.Frame(1f / 60f, game.Tick); }
        void AwaitP7Body()
        {
            if(game.ActiveScenario is not DsrScenario scenario||scenario.CurrentPhaseId!="P7DragonKing")return;
            Assert.That(game.World.Children.OfType<SimEnemy>().Any(x=>x.BNpcBaseId==0x3148),Is.False);
            for(var frame=0;frame<3200&&scenario.Encounter.Time<52.2f;frame++)Frames();
        }
        var duty = new DsrControlDuty(game, () => true, () => true);
        duty.Enter(_ => { }); Frames();
        duty.Start(phase, 7, _ => { }); Frames(12);
        AwaitP7Body();
        var enemy = game.World.Children.OfType<SimEnemy>().Single(x => x.BNpcBaseId == (uint)oid);
        Assert.That(enemy.MaxHealth, Is.EqualTo(maximum));
        var starting = initial ?? maximum;
        Assert.That(enemy.Health, Is.EqualTo(starting));
        enemy.ApplyDamage(1001, 31); Frames(12);
        Assert.That(enemy.Health, Is.EqualTo(starting - 1001));
        Assert.That(enemy.MaxHealth, Is.EqualTo(maximum));
        duty.Restart(8, _ => { }); Frames(12);
        AwaitP7Body();
        var restarted = game.World.Children.OfType<SimEnemy>().Single(x => x.BNpcBaseId == (uint)oid);
        Assert.That(restarted, Is.Not.SameAs(enemy));
        Assert.That(restarted.Health, Is.EqualTo(starting));
        duty.Jump("P7DragonKing", 9, _ => { }); Frames(12);
        AwaitP7Body();
        var jumped = game.World.Children.OfType<SimEnemy>().Single(x => x.BNpcBaseId == 0x3148);
        Assert.That(jumped.Health, Is.EqualTo(12178508));
        Assert.That(DsrDuty.FullDutyReady, Is.False);
        Assert.That(DsrDuty.NativeValidated, Is.False);
        game.Leave(); Frames();
    }

    [Test]
    public void EyeCandidatesKeepMaximumSeparateFromFirstObservedHealth()
    {
        Assert.That(DsrBossHealth.MaxHealth(Rules.Phase.P4Eyes, "RightEyeP4"), Is.EqualTo(4860608u));
        Assert.That(DsrBossHealth.InitialHealth(Rules.Phase.P4Eyes, "RightEyeP4"), Is.EqualTo(2430304u));
        Assert.That(DsrBossHealth.InitialHealth(Rules.Phase.P4Eyes, "LeftEyeP4"), Is.EqualTo(3979000u));
        Assert.That(DsrBossHealth.InitialHealth(Rules.Phase.P4Rescue, "RightEyeP4"), Is.Null);
    }

    [Test]
    public void UnknownActorsDoNotInheritBossNumbersAndZeroIsRejected()
    {
        Assert.That(DsrBossHealth.MaxHealth(Rules.Phase.P5Thordan, "Meteor0"), Is.Null);
        Assert.That(DsrBossHealth.MaxHealth(Rules.Phase.P4Rescue, "Haurchefant"), Is.Null);
        Assert.That(DsrBossHealth.MaxHealth(Rules.Phase.P1PureHeart, "SerCharibert"), Is.Null);
        Assert.That(DsrBossHealth.MaxHealth(Rules.Phase.P1Knights, "SerCharibert"), Is.Null);
        Assert.That(DsrBossHealth.MaxHealth(Rules.Phase.P2Thordan, "SerAdelphel"), Is.Null);
        var fake = FakeGame.Install();
        var result = fake.BattleCharas.SpawnBattleNpcFromPacket(new(0x313C, MaxHealth: 0), default, out var id);
        Assert.That(result, Is.Null);
        Assert.That(id, Is.Zero);
    }

    [Test]
    public void EyeActorsUseEastAndWestInTheNativeCoordinateSpace()
    {
        var encounter = new Rules.DsrEncounter(1);
        encounter.SelectPhase(Rules.Phase.P4Eyes);
        Assert.That(encounter.Actors.Single(a => a.Key == "LeftEyeP4").Position.X, Is.EqualTo(10));
        Assert.That(encounter.Actors.Single(a => a.Key == "RightEyeP4").Position.X, Is.EqualTo(-10));
    }

    [TestCase(null, 10u)]
    [TestCase(100u, 0u)]
    [TestCase(100u, 101u)]
    public void InvalidInitialHealthIsRejectedBeforeAllocatingAnActor(uint? maximum, uint initial)
    {
        var fake = FakeGame.Install();
        var result = fake.BattleCharas.SpawnBattleNpcFromPacket(new(0x3142, MaxHealth: maximum, InitialHealth: initial), default, out var id);
        Assert.That(result, Is.Null);
        Assert.That(id, Is.Zero);
    }
}

