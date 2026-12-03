using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrRequiredMitigationTests
{
    private sealed class Resolver : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public bool Ready = true, Succeeds = true;
        public uint ActionId = 7531;
        public int Required, Begun, Released, Cancelled;
        public bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcActionIntent intent, out DsrNpcCastPlan? plan)
        {
            Required++;
            Assert.That(intent.Kind, Is.EqualTo(DsrNpcActionKind.UniversalMitigation));
            Assert.That(intent.ActionId, Is.Zero);
            Assert.That(intent.Target, Is.SameAs(source));
            plan = Ready ? new(0, .65f, 0, 0, ActionId, SourceOwnedMana: true) : null;
            return Ready;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = null; return false; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => throw new InvalidOperationException();
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan) { Begun++; return true; }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => Cancelled++;
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        {
            Assert.That(target, Is.SameAs(source));
            if (!Succeeds) return false;
            Released++; target.AddStatus(1191, 20);
            source.Casting.NativeActionEffect(plan.ActionId, 0, (ushort)plan.ActionId, 0, ActionType.Action, 0,
                animationTargetId: target.GameObjectId, targets: [new(target.GameObjectId, [ActionEffectEntry.ActionMarker(plan.ActionId)])]);
            return true;
        }
    }

    [TestCase("success")] [TestCase("not-ready")] [TestCase("failed-release")]
    [TestCase("already-covered")] [TestCase("retargeted")]
    [TestCase("zero-action")] [TestCase("expired-requirement")]
    public void ImminentBusterRequestsARealSourceSelectedSelfActionAndRechecksAtRelease(string mode)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.05f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P2Thordan, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); fake.Frame(.05f, game.Tick);
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var source = (SimPartyNpc)game.World.Party.Get(1)!; source.AiEnabled = true;
        var target = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        var hazard = new Rules.Hazard { ActionId = 25543, ActorKey = "BossP2", Shape = Rules.Shape.Circle,
            Label = "天踵坦克", Radius = 1, TargetSlot = 1, FollowTarget = true, Resolve = scenario.Encounter.Time + 2 };
        scenario.Encounter.Hazards.Add(hazard);
        var resolver = new Resolver { Ready = mode != "not-ready", Succeeds = mode != "failed-release", ActionId = mode == "zero-action" ? 0u : 7531u };
        var scheduler = new DsrNpcCombat(resolver);
        scheduler.Update(scenario.Encounter, game.World, new Dictionary<string, SimEnemy> { ["BossP2"] = target });
        Assert.That(resolver.Required, Is.EqualTo(1));
        Assert.That(resolver.Begun, Is.EqualTo(mode is "not-ready" or "zero-action" ? 0 : 1));
        Assert.That(source.HasStatus(1191), Is.False);
        if (mode == "already-covered") source.AddStatus(1191, 10);
        if (mode == "retargeted") hazard.TargetSlot = 0;
        if (mode == "expired-requirement") hazard.Resolved = true;
        source.Casting.Tick(.5f); game.World.Events.Tick(.5f); fake.BattleCharas.Tick(.5f);
        Assert.That(resolver.Released, Is.EqualTo(mode == "success" ? 1 : 0));
        Assert.That(resolver.Cancelled, Is.EqualTo(mode is "failed-release" or "already-covered" or "retargeted" or "expired-requirement" ? 1 : 0));
        Assert.That(source.HasStatus(1191), Is.EqualTo(mode is "success" or "already-covered"));
        Assert.That(scenario.Encounter.Party[1].MitigationUntil, Is.Zero);
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "7531"), Is.EqualTo(mode == "success" ? 1 : 0));
    }

    [TestCase((ushort)1191, 10f, 2f, false)] [TestCase((ushort)1191, .5f, 2f, true)]
    [TestCase((ushort)1457, 10f, 2f, true)] [TestCase((ushort)155, 10f, 2f, true)]
    [TestCase((ushort)0, 0f, 4f, false)]
    public void OnlyRealUniversalMitigationCoveringTheUpcomingHitSuppressesTheRequest(ushort statusId, float duration, float delay, bool requested)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.05f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P2Thordan, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); fake.Frame(.05f, game.Tick);
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var source = (SimPartyNpc)game.World.Party.Get(1)!; source.AiEnabled = true;
        if (statusId != 0) source.AddStatus(statusId, duration);
        scenario.Encounter.Hazards.Add(new Rules.Hazard { ActionId = 25543, ActorKey = "BossP2", Shape = Rules.Shape.Circle,
            Label = "天踵坦克", Radius = 1, TargetSlot = 1, FollowTarget = true, Resolve = scenario.Encounter.Time + delay });
        var resolver = new Resolver();
        new DsrNpcCombat(resolver).Update(scenario.Encounter, game.World,
            new Dictionary<string, SimEnemy> { ["BossP2"] = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C) });
        Assert.That(resolver.Required > 0, Is.EqualTo(requested));
    }
}
