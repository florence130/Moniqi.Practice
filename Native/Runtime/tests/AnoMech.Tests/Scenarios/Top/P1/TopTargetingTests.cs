using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Tests;

public sealed class TopTargetingTests
{
    [TestCase(TopControlDuty.Opening)]
    [TestCase(TopControlDuty.StackChasesFire)]
    [TestCase(TopControlDuty.FireChasesStack)]
    [TestCase(TopControlDuty.PantokratorStack)]
    [TestCase(TopControlDuty.PantokratorFire)]
    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(TopControlDuty.Monitors)]
    [TestCase(TopControlDuty.P4)]
    [TestCase(TopControlDuty.P5)]
    [TestCase("TopRun.P5.Delta")]
    [TestCase("TopRun.P5.Sigma")]
    [TestCase("TopRun.P5.Omega")]
    [TestCase(TopControlDuty.P6)]
    public void NativeAndSimulationAgreeAfterADelayedBossSpawn(string opening)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 90;
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        void Frames(int count)
        {
            for (var i = 0; i < count; i++) fake.Frame(.05f, game.Tick);
        }
        var duty = new TopControlDuty(game, TopRun.BeetleHealth);
        duty.Enter(opening, r => Assert.That(r.Succeeded, Is.True, r.Message));
        Frames(4);
        duty.Start(opening, 635, r => Assert.That(r.Succeeded, Is.True, r.Message));
        Frames(6);
        fake.BattleCharas.PacketSpawnFrames = (4, 4);
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Frames(312);
        var run = (TopRun)game.ActiveScenario!;
        var boss = run.Boss!;
        Assert.That(boss.PacketSpawnPending, Is.False);
        Assert.That(boss.InEnemyList, Is.True);
        Assert.That(((ICombatEncounter90)run).TargetsFor(game.Player!), Is.EqualTo(new[] { boss }));
        const byte targetable = (byte)ObjectTargetableFlags.IsTargetable;
        Assert.That(boss.Proxy!.TargetableStatus & targetable, Is.Not.Zero, "The client must receive the opening targetability.");
        var revision = boss.TargetabilityRevision;
        var native = fake.BattleCharas.Find(boss.EntityId)!;
        native.IsDrawObjectVisible = false;
        native.TargetableStatus = 0xD0;
        native.IsModelReady = true;
        Frames(1);
        Assert.That(native.TargetableStatus, Is.EqualTo(0xD0));
        // The local P3, P5 and P6 captures stayed at 0xF8 after the
        // model appeared. Preserve all the draw flags when restoring it.
        native.IsDrawObjectVisible = true;
        native.TargetableStatus = 0xF8;
        Frames(1);
        Assert.That(native.TargetableStatus, Is.EqualTo(0xFB));
        Assert.That(boss.TargetabilityRevision, Is.EqualTo(revision));
        // The draw check is one-shot. Neither a later native close nor a
        // replayed close may be overwritten by a background writer.
        native.TargetableStatus &= unchecked((byte)~targetable);
        Frames(1);
        Assert.That(native.TargetableStatus & targetable, Is.Zero);
        boss.SetTargetable(false);
        Frames(10);
        Assert.That(boss.Proxy.TargetableStatus & targetable, Is.Zero);
        Assert.That(((ICombatEncounter90)run).TargetsFor(game.Player!), Is.Empty);
        boss.SetTargetable(true);
        Frames(1);
        Assert.That(boss.Proxy.TargetableStatus & targetable, Is.Not.Zero);
        Assert.That(boss.TargetabilityRevision, Is.EqualTo(revision + 2));
        if (opening != TopControlDuty.StackChasesFire) return;

        native.IsModelReady = false;
        boss.SetTargetable(true);
        native.TargetableStatus &= unchecked((byte)~targetable);
        boss.ObserveTargetable(false);
        native.IsModelReady = true;
        Frames(1);
        Assert.That(native.TargetableStatus & targetable, Is.Zero);
        Assert.That(boss.Targetable, Is.False);

        var closed = game.World.SpawnEnemy(boss.SpawnConfig with { Targetable = true })!;
        Assert.That(closed.PacketSpawnPending, Is.True);
        closed.SetTargetable(true);
        closed.SetTargetable(false);
        Frames(8);
        Assert.That(closed.Targetable, Is.False);
        Assert.That(closed.Proxy!.TargetableStatus & targetable, Is.Zero);
        Assert.That(closed.TargetabilityRevision, Is.EqualTo(2));
        fake.BattleCharas.Find(closed.EntityId)!.IsModelReady = true;
        Frames(1);
        Assert.That(closed.Proxy.TargetableStatus & targetable, Is.Zero);
        closed.Despawn();
    }
}
