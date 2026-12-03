using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrUltimateEndBossVisualTests
{
    [TestCase(1)] [TestCase(19)]
    public void ExistingOriginalBossEmitsEachSelfVisualOnceAtRetainedAnchorsWithoutDamageOrPoseChanges(int seed)
    {
        using var f=new Fixture(seed);var boss=f.Boss;var position=boss.Position;var hp=boss.Health;
        var partyHp=f.Game.World.Party.AllMembers().Select(actor=>actor.Health).ToArray();
        f.Advance(151.15f);Assert.That(f.Actions(25532),Is.Empty);
        var rotation=boss.Rotation;
        f.Advance(151.35f);Assert.That(f.Actions(25532),Has.Length.EqualTo(1));Assert.That(f.Actions(25533),Is.Empty);
        f.Advance(156.2f);Assert.That(f.Actions(25533),Is.Empty);
        var knights=f.Knights();Assert.That(knights,Has.Length.EqualTo(12));
        f.Advance(156.45f);Assert.That(f.Actions(25533),Has.Length.EqualTo(1));
        var targetable=boss.Targetable;
        f.Advance(164.5f);
        foreach(var id in new[]{25532u,25533u})
        {
            var visual=f.Actions(id).Single();
            Assert.That(visual["actor"],Is.EqualTo(boss.EntityId.ToString("X8")));
            Assert.That(visual["targets"],Is.EqualTo(boss.EntityId.ToString("X8")));
            Assert.That(visual["damage_type"],Is.Empty);
        }
        Assert.That(boss.Position,Is.EqualTo(position));Assert.That(boss.Rotation,Is.EqualTo(rotation));
        Assert.That(boss.Health,Is.EqualTo(hp));Assert.That(boss.Targetable,Is.EqualTo(targetable));
        Assert.That(f.Game.World.Party.AllMembers().Select(actor=>actor.Health),Is.EqualTo(partyHp));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Count(actor=>actor.BNpcBaseId==0x313C),Is.EqualTo(1));
        Assert.That(f.Scenario.Encounter.Actors.Single().Position.X,Is.Zero);Assert.That(f.Scenario.Encounter.Actors.Single().Position.Y,Is.Zero);
        Assert.That(f.Scenario.Encounter.Cues.Any(cue=>cue.ActionId is 25532 or 25533),Is.False,"These visuals do not insert a new damage/cast rule.");
        var rows=f.Fake.Timeline.Rows.Count;
        using var snapshot=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.UltimateEndSceneSnapshot));
        var visualState=snapshot.RootElement.GetProperty("BossVisuals");
        Assert.That(visualState.GetProperty("OwnerEntityId").GetUInt32(),Is.EqualTo(boss.EntityId));
        Assert.That(visualState.GetProperty("ReappearSubmitted").GetBoolean(),Is.True);
        Assert.That(visualState.GetProperty("UltimateEndSubmitted").GetBoolean(),Is.True);
        Assert.That(f.Fake.Timeline.Rows.Count,Is.EqualTo(rows));
        f.Advance(166.1f);Assert.That(knights.All(actor=>!actor.IsActive),Is.True);
        Assert.That(f.Actions(25534),Has.Length.EqualTo(1));
    }

    [Test]
    public void ExistingModelReadinessDefersOneRequestWithoutUsingVisibilityAsReadiness()
    {
        using var f=new Fixture(19){AutoReady=false};f.Advance(152);
        Assert.That(f.Actions(25532),Is.Empty);
        var native=f.Fake.BattleCharas.ActorAt(f.Boss.Proxy!.Slot)!;
        native.IsModelReady=true;native.IsDrawObjectVisible=false;
        f.Frame();Assert.That(f.Actions(25532),Has.Length.EqualTo(1));
        f.Advance(157);Assert.That(f.Actions(25532),Has.Length.EqualTo(1));Assert.That(f.Actions(25533),Has.Length.EqualTo(1));
        Assert.That(native.IsDrawObjectVisible,Is.False);
    }

    [TestCase(157f,0,1)] [TestCase(165f,0,0)]
    public void ReadinessCannotReplayAnEarlierVisualAfterItsOriginalWindow(float readyAt,int arrival,int ultimate)
    {
        using var f=new Fixture(19){AutoReady=false};f.Advance(readyAt);
        f.Fake.BattleCharas.ActorAt(f.Boss.Proxy!.Slot)!.IsModelReady=true;
        for(var i=0;i<20;i++)f.Frame();
        Assert.That(f.Actions(25532),Has.Length.EqualTo(arrival));Assert.That(f.Actions(25533),Has.Length.EqualTo(ultimate));
    }

    [TestCase(150f,0,0)] [TestCase(153f,1,0)] [TestCase(157f,1,1)]
    public void JumpCancelsEveryFutureRequestAndNeverCreatesAReplacementBoss(float at,int arrival,int ultimate)
    {
        using var f=new Fixture(19);f.Advance(at);var boss=f.Boss;
        f.Game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<100;i++)f.Frame();
        Assert.That(boss.IsActive,Is.False);Assert.That(f.Actions(25532),Has.Length.EqualTo(arrival));Assert.That(f.Actions(25533),Has.Length.EqualTo(ultimate));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(actor=>actor.BNpcBaseId==0x313C),Is.False);
    }

    [TestCase("restart")] [TestCase("leave")] [TestCase("dead")]
    public void OriginalOwnerTeardownDoesNotContinueItsVisualSequence(string ending)
    {
        using var f=new Fixture(19);f.Advance(153);var boss=f.Boss;
        if(ending=="leave")f.Game.Leave();
        else if(ending=="dead")boss.ApplyDamage(boss.Health,7,"original boss completed before Ultimate End visual");
        else f.Game.StartScenario(new(new DsrScenario(DsrStart.P2Thordan,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<160;i++)f.Frame();
        Assert.That(boss.IsActive,Is.False);Assert.That(f.Actions(25532),Has.Length.EqualTo(1));Assert.That(f.Actions(25533),Is.Empty);
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);internal bool AutoReady=true;
        internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(actor=>actor.BNpcBaseId==0x313C);
        internal Fixture(int seed)
        {
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,seed));Frame();
        }
        internal void Frame()
        {
            if(AutoReady)foreach(var actor in Game.World.Children.OfType<SimEnemy>())
                if(actor.Proxy is {} proxy&&Fake.BattleCharas.ActorAt(proxy.Slot) is {} native)native.IsModelReady=true;
            Fake.Frame(.05f,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        internal SimEnemy[] Knights()=>Game.World.Children.OfType<SimEnemy>().Where(actor=>DsrUltimateEndScene.Lineup.Any(id=>id.Oid==actor.BNpcBaseId)).ToArray();
        internal Dictionary<string,string>[] Actions(uint id)=>Fake.Timeline.Rows.Where(row=>row["kind"]=="ability"&&row["id"]==id.ToString()).ToArray();
        public void Dispose()=>Game.Dispose();
    }
}
