using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrRequiredActionsTests
{
    private sealed class Resolver : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public bool Ready = true, Succeeds = true, WrongAction, OrdinaryEnabled;
        public uint ExpectedAction = 7533;
        public int Required, Ordinary, Support, Begun, Released, Cancelled;
        public bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcActionIntent intent, out DsrNpcCastPlan? plan)
        {
            Required++;
            Assert.That(intent.ActionId, Is.EqualTo(ExpectedAction));
            plan = Ready ? new(0, .65f, 0, 25, WrongAction ? 9u : intent.ActionId, SourceOwnedMana: true) : null;
            return Ready;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { Ordinary++; plan = OrdinaryEnabled ? new(0, 10, 0, 100, 9) : null; return OrdinaryEnabled; }
        public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
        { Support++; plan = null; return false; }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan) { Begun++; return true; }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => Cancelled++;
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => throw new InvalidOperationException();
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        {
            if (!Succeeds) return false;
            Released++;
            source.Casting.NativeActionEffect(plan.ActionId, 0, (ushort)plan.ActionId, 0, ActionType.Action, 0,
                animationTargetId: target.GameObjectId, targets: [new(target.GameObjectId, [ActionEffectEntry.ActionMarker(plan.ActionId)])]);
            return true;
        }
    }

    [TestCase("success")] [TestCase("not-ready")] [TestCase("reject")]
    [TestCase("already-swapped")] [TestCase("wrong-action")]
    public void RequiredSwapUsesOnlyAReadySourcePlanAndConfirmedRelease(string mode)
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
        scenario.Encounter.Party[0].HeavenlyHeelVulnerable = true;
        var resolver = new Resolver { Ready = mode != "not-ready", Succeeds = mode != "reject", WrongAction = mode == "wrong-action" };
        var scheduler = new DsrNpcCombat(resolver, scenario.ObserveSuccessfulAction);
        scheduler.Update(scenario.Encounter, game.World, new Dictionary<string, SimEnemy> { ["BossP2"] = target });
        Assert.That(resolver.Required, Is.EqualTo(1));
        Assert.That(resolver.Ordinary + resolver.Support, Is.Zero);
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.Zero);
        if (mode == "already-swapped") scenario.ObserveSuccessfulAction(source, target, 7533);
        source.Casting.Tick(.5f); game.World.Events.Tick(.5f); fake.BattleCharas.Tick(.5f);
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.EqualTo(mode is "success" or "already-swapped" ? 1 : 0));
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "7533"), Is.EqualTo(mode == "success" ? 1 : 0));
        Assert.That(resolver.Released, Is.EqualTo(mode == "success" ? 1 : 0));
        if (mode is "reject" or "already-swapped") Assert.That(resolver.Cancelled, Is.EqualTo(1));
    }

    [Test]
    public void RequiredOffGlobalSwapIsNotBlockedByTheOrdinaryGlobalCooldownThrottle()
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
        var actors = new Dictionary<string, SimEnemy> { ["BossP2"] = target };
        var resolver = new Resolver { OrdinaryEnabled = true };
        var scheduler = new DsrNpcCombat(resolver, scenario.ObserveSuccessfulAction);
        scheduler.Update(scenario.Encounter, game.World, actors);
        source.Casting.Tick(.5f); game.World.Events.Tick(.5f); fake.BattleCharas.Tick(.5f);
        Assert.That(resolver.Released, Is.EqualTo(1));
        scenario.Encounter.Party[0].HeavenlyHeelVulnerable = true;
        scheduler.Update(scenario.Encounter, game.World, actors);
        Assert.That(resolver.Required, Is.EqualTo(1));
        source.Casting.Tick(.5f); game.World.Events.Tick(.5f); fake.BattleCharas.Tick(.5f);
        Assert.That(resolver.Released, Is.EqualTo(2));
        Assert.That(scenario.Encounter.FindActor("BossP2").TargetSlot, Is.EqualTo(1));
    }

    [TestCase((ushort)1191, false, true)] [TestCase((ushort)1191, true, false)]
    [TestCase((ushort)155, false, false)] [TestCase((ushort)1457, false, false)]
    public void OnlyCurrentKnownUniversalDamageReductionSatisfiesTheExistingBusterCheck(ushort statusId, bool remove, bool expected)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 21;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P2Thordan, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        var tank = game.World.Party.Get(0)!;
        tank.AddStatus(statusId, 20);
        if (remove) tank.RemoveStatus(statusId);
        scenario.Encounter.Hazards.Add(new Rules.Hazard { ActionId = 25543, ActorKey = "BossP2", Shape = Rules.Shape.Circle,
            Label = "天踵坦克", Radius = 1, TargetSlot = 0, FollowTarget = true, Resolve = scenario.Encounter.Time + .1f });
        Frame(); Frame(); Frame();
        Assert.That(scenario.Encounter.Party[0].ObservedDamageReduction, Is.EqualTo(expected));
        Assert.That(scenario.Encounter.Party[0].MitigationUntil, Is.Zero, "No synthetic duration is written over the existing rule field.");
        Assert.That(scenario.Encounter.Failures.Any(failure => failure.Slot == 0 && failure.Reason.Contains("未减伤")), Is.EqualTo(!expected));
    }

    [TestCase((byte)19, 7538u, true)] [TestCase((byte)23, 7551u, true)]
    [TestCase((byte)19, 7538u, false)] [TestCase((byte)23, 7551u, false)]
    public void RequiredInterjectOrHeadGrazeUsesSourceReadinessAndOnlySuccessfulReleaseInterrupts(byte job, uint actionId, bool ready)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var resolver = new Resolver { Ready = ready, ExpectedAction = actionId };
        var scenario = new DsrScenario(DsrStart.P1Knights, () => true, resolver);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var source = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(npc => npc.ClassJob == job); source.AiEnabled = true;
        var knight = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3139);
        source.SetPosition(knight.Position);
        scenario.Encounter.Casts.Add(new Rules.CastState { ActorKey = "SerAdelphel", ActionId = 25296, Interruptible = true,
            StartedAt = scenario.Encounter.Time, EndsAt = scenario.Encounter.Time + 4 });
        scenario.OnPlayerAction(new(PlayerActionStep.Resolved, ActionType.Action, actionId, knight.GameObjectId));
        var ai = new DsrMechanicAi(); ai.Update(scenario.Encounter, game.World, sourceOwnsRequiredActions: true);
        Assert.That(scenario.Encounter.CurrentCast("SerAdelphel"), Is.Not.Null,
            "Neither early accepted input nor the old managed interrupt module owns source-backed success.");
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == actionId.ToString()), Is.False);
        var scheduler = new DsrNpcCombat(resolver, scenario.ObserveSuccessfulAction);
        scheduler.Update(scenario.Encounter, game.World, new Dictionary<string, SimEnemy> { ["SerAdelphel"] = knight });
        Assert.That(resolver.Required, Is.EqualTo(1));
        Assert.That(resolver.Ordinary + resolver.Support, Is.Zero);
        Assert.That(scenario.Encounter.CurrentCast("SerAdelphel"), Is.Not.Null);
        source.Casting.Tick(.5f); game.World.Events.Tick(.5f); fake.BattleCharas.Tick(.5f);
        Assert.That(scenario.Encounter.CurrentCast("SerAdelphel") == null, Is.EqualTo(ready));
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == actionId.ToString()), Is.EqualTo(ready ? 1 : 0));
        Assert.That(resolver.Released, Is.EqualTo(ready ? 1 : 0));
    }

    [Test]
    public void OnePendingInterruptReservesTheCasterAcrossAllEligibleNpcJobs()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.05f, game.Tick);
        var resolver = new Resolver { ExpectedAction = 7538 };
        var scenario = new DsrScenario(DsrStart.P1Knights, () => true, resolver);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); fake.Frame(.05f, game.Tick);
        var knight = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3139);
        var candidates = game.World.Party.AllMembers().OfType<SimPartyNpc>().Where(npc => npc.ClassJob is 19 or 21 or 23).ToArray();
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        { npc.AiEnabled = candidates.Contains(npc); npc.SetPosition(knight.Position); }
        scenario.Encounter.Casts.Add(new Rules.CastState { ActorKey = "SerAdelphel", ActionId = 25296, Interruptible = true,
            StartedAt = scenario.Encounter.Time, EndsAt = scenario.Encounter.Time + 4 });
        var scheduler = new DsrNpcCombat(resolver, scenario.ObserveSuccessfulAction);
        scheduler.Update(scenario.Encounter, game.World, new Dictionary<string, SimEnemy> { ["SerAdelphel"] = knight });
        Assert.That(candidates, Has.Length.EqualTo(3));
        Assert.That(resolver.Required, Is.EqualTo(1), "The two tanks and ranged player share one interrupt requirement, not three independent source cooldown spends.");
        Assert.That(resolver.Begun, Is.EqualTo(1));
        foreach (var npc in candidates) npc.Casting.Tick(.5f);
        game.World.Events.Tick(.5f); fake.BattleCharas.Tick(.5f);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(scenario.Encounter.CurrentCast("SerAdelphel"), Is.Null);
    }
}
