using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrChainSnapshotTests
{
    [Test]
    public void MovementFrameAndCachedPlanReadbackDoesNotReplanTickOrChangeAnyActorOrder()
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=28;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.025f,game.Tick);
        var scenario=new DsrScenario(DsrStart.P1Knights,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),0,0,2026));fake.Frame(.025f,game.Tick);
        fake.Frame(.1f,game.Tick);
        var before=fake.Timeline.Rows.Count;var time=scenario.Encounter.Time;
        var orders=game.World.Party.AllMembers().Select(actor=>(actor.EntityId,actor.MoveDestination,actor.Position)).ToArray();
        var first=JsonSerializer.Serialize(scenario.ChainSnapshot);
        Assert.That(JsonSerializer.Serialize(scenario.ChainSnapshot),Is.EqualTo(first));
        Assert.That(fake.Timeline.Rows.Count,Is.EqualTo(before));Assert.That(scenario.Encounter.Time,Is.EqualTo(time));
        Assert.That(game.World.Party.AllMembers().Select(actor=>(actor.EntityId,actor.MoveDestination,actor.Position)),Is.EqualTo(orders));
        using var snapshot=JsonDocument.Parse(first);
        var frames=snapshot.RootElement.GetProperty("Frames");
        Assert.That(frames.GetProperty("Minimum").GetSingle(),Is.EqualTo(.025f));Assert.That(frames.GetProperty("Maximum").GetSingle(),Is.EqualTo(.1f));
        var plan=snapshot.RootElement.GetProperty("AiPlan");
        Assert.That(plan.GetProperty("Members").GetArrayLength(),Is.EqualTo(8));
        foreach(var member in snapshot.RootElement.GetProperty("Members").EnumerateArray())
        {
            var motion=member.GetProperty("Motion");var slot=member.GetProperty("Slot").GetInt32();var actor=game.World.Party.Get(slot)!;
            Assert.That(motion.GetProperty("MovementLocked").GetBoolean(),Is.EqualTo(actor.MovementLocked));
            Assert.That(motion.GetProperty("AnimationLock").GetBoolean(),Is.EqualTo(actor.AnimationLock));
            Assert.That(motion.GetProperty("Cast").GetProperty("ActionId").GetUInt32(),Is.EqualTo(actor.Casting.ActionId));
        }
        var next=new DsrScenario(DsrStart.P1Knights,()=>true);
        game.StartScenario(new(next,new LocalPartyProvider(),null,0,19));fake.Frame(.05f,game.Tick);
        using var reset=JsonDocument.Parse(JsonSerializer.Serialize(next.ChainSnapshot));
        Assert.That(reset.RootElement.GetProperty("Frames").GetProperty("Count").GetInt64(),Is.EqualTo(1));
        Assert.That(reset.RootElement.GetProperty("AiPlan").ValueKind,Is.EqualTo(JsonValueKind.Null));
    }

    [TestCase(DsrStart.P1Knights, 80.4f)] [TestCase(DsrStart.P5Thordan, 111.9f)]
    public void SnapshotReadsTheActualLogicalPairAndObservedIdentityWithoutAControlOrReplay(DsrStart start, float at)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(start, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026)); Frame();
        while (scenario.Encounter.Time < at) Frame();
        var before = fake.Timeline.Rows.Count;
        using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(scenario.ChainSnapshot));
        Assert.That(fake.Timeline.Rows.Count, Is.EqualTo(before));
        Assert.That(snapshot.RootElement.GetProperty("CurrentReferenceSeed").GetInt32(), Is.EqualTo(scenario.Encounter.Seed));
        Assert.That(snapshot.RootElement.GetProperty("Time").GetSingle(), Is.EqualTo(scenario.Encounter.Time));
        var members = snapshot.RootElement.GetProperty("Members").EnumerateArray().ToArray();
        Assert.That(members, Has.Length.EqualTo(8));
        foreach (var p in scenario.Encounter.Party)
        {
            var read = members.Single(item => item.GetProperty("Slot").GetInt32() == p.Slot);
            Assert.That(read.GetProperty("EntityId").GetUInt32(), Is.EqualTo(game.World.Party.Get(p.Slot)!.EntityId));
            Assert.That(read.GetProperty("Pair").GetInt32(), Is.EqualTo(p.Pair));
            Assert.That(read.GetProperty("ChainBearing").GetInt32(), Is.EqualTo(p.ChainBearing));
            Assert.That(read.GetProperty("Position").GetProperty("X").GetSingle(), Is.EqualTo(p.Position.X));
            Assert.That(read.GetProperty("PairDistance").GetSingle(), Is.EqualTo(AnoMech.Scenarios.Dsr.Rules.Vec2.Distance(p.Position, scenario.Encounter.Party[p.Pair].Position)));
        }
        _ = scenario.ChainSnapshot;
        Assert.That(fake.Timeline.Rows.Count, Is.EqualTo(before));
    }
}
