using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrNativeInteractionTests
{
    [TestCase(false, "pyretic")] [TestCase(true, "pyretic")]
    [TestCase(false, "boundary")] [TestCase(true, "boundary")]
    public void NativePositionObservationEnforcesExistingMovementRulesWithoutFreezingProtection(bool protection, string mechanic)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = protection };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => protection);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame(); Frame();
        var slot = (int)game.World.Party.PlayerRole;
        var player = game.World.Party.Get(slot)!;
        var hp = player.Health;
        if (mechanic == "pyretic") scenario.Encounter.ObserveStatus(slot, 960, 1, 5);
        Frame();
        Assert.That(scenario.Encounter.Failures, Is.Empty, "A stationary native player is not a movement failure.");
        player.SetPosition(mechanic == "boundary" ? new Vector3(30, 0, 0) : player.Position + new Vector3(1, 0, 0));
        Frame();
        var reason = mechanic == "boundary" ? "离开场地边界" : "热病期间移动";
        Assert.That(scenario.Encounter.Failures.Any(failure => failure.Slot == slot && failure.Reason == reason), Is.True);
        Assert.That(scenario.Encounter.Failed, Is.EqualTo(!protection));
        Assert.That(scenario.Encounter.Paused, Is.EqualTo(!protection));
        Assert.That(player.Health, Is.EqualTo(protection ? hp : 0));
        if (protection)
        {
            var clock = scenario.Encounter.Time; Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThan(clock));
        }
    }

    [TestCase("success")] [TestCase("wrong-action")] [TestCase("healer")]
    [TestCase("untargetable")] [TestCase("unowned")]
    public void SuccessfulProvokeTargetsOnlyTheCurrentOwnedEnemyAndTank(string mode)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 21;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.05f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P2Thordan, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); fake.Frame(.05f, game.Tick);
        var boss = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        var source = game.World.Party.Get(mode == "healer" ? 2 : 1)!;
        var target = mode == "unowned" ? game.World.SpawnEnemy(new EnemySpawnConfig(0x313C, Targetable: true))! : boss;
        if (mode == "untargetable") target.SetTargetable(false);
        scenario.OnPlayerAction(new(PlayerActionStep.Resolved, ActionType.Action, 7533, boss.GameObjectId));
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.Zero,
            "Accepted input precedes the source engine's response commit and cannot change encounter aggro.");
        scenario.ObserveSuccessfulAction(source, target, mode == "wrong-action" ? 9u : 7533u);
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.EqualTo(mode == "success" ? 1 : 0));
    }

    private sealed class ProvokeResolver(bool succeeds) : IDsrNpcCombatResolver
    {
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = new(0, 2.5f, 0, 100, 7533); return true; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => succeeds;
    }

    [TestCase(false)] [TestCase(true)]
    public void NpcProvokeCallbackFollowsSuccessfulResponseCommit(bool succeeds)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 21;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.05f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P2Thordan, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); fake.Frame(.05f, game.Tick);
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var source = (SimPartyNpc)game.World.Party.Get(1)!; source.AiEnabled = true;
        var target = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        var scheduler = new DsrNpcCombat(new ProvokeResolver(succeeds), scenario.ObserveSuccessfulAction);
        scheduler.Update(scenario.Encounter, game.World, new Dictionary<string, SimEnemy> { ["BossP2"] = target });
        source.Casting.Tick(.1f); game.World.Events.Tick(.1f); fake.BattleCharas.Tick(.1f);
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.Zero,
            "The snapshot precedes the native response release.");
        source.Casting.Tick(.4f); game.World.Events.Tick(.4f); fake.BattleCharas.Tick(.4f);
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.EqualTo(succeeds ? 1 : 0));
    }
}
