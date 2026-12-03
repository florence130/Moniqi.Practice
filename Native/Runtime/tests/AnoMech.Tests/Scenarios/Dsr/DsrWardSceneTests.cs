using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrWardSceneTests
{
    private static readonly (uint Oid,uint Name,float Bearing)[] Expected=
    [(0x315A,3637,0),(0x315B,3638,45),(0x3158,3635,90),(0x315D,3641,135),(0x313A,3639,180),(0x315C,3640,225),(0x3139,3634,270),(0x3159,3636,315)];

    [TestCase(1)] [TestCase(19)]
    public void EightOriginalRingIdentitiesRetainTheirOriginalChargeAndGuideSources(int seed)
    {
        using var f=new Fixture(seed);var boss=f.Boss;var position=boss.Position;var hp=boss.Health;
        f.Advance(23.75f);Assert.That(f.Knights(),Is.Empty);
        f.Advance(24.1f);var knights=f.Knights();var ringRowsFrom=f.Fake.Timeline.Rows.Count;Assert.That(knights,Has.Length.EqualTo(8));
        foreach(var (oid,name,bearing) in Expected)
        {
            var actor=knights.Single(a=>a.BNpcBaseId==oid);var angle=bearing*MathF.PI/180;
            var p=new Vector3(8*MathF.Sin(angle),0,-8*MathF.Cos(angle));
            Assert.That(actor.SpawnConfig.NameId,Is.EqualTo(name));Assert.That(Vector3.Distance(actor.Position,p),Is.LessThan(.001f));
            Assert.That(MathF.Abs(MathF.IEEERemainder(actor.Rotation-MathF.Atan2(-p.X,-p.Z),MathF.Tau)),Is.LessThan(.001f));
            Assert.That(actor.Targetable,Is.False);Assert.That(actor.SpawnConfig.EnemyList,Is.EqualTo(EnemyListMode.Never));
            Assert.That(f.Timelines(actor,4562),Is.EqualTo(1));
        }
        f.Advance(32.1f);Assert.That(knights.All(a=>a.IsActive),Is.True);
        Assert.That(knights.All(a=>f.Timelines(a,7737)==0),Is.True);
        f.Advance(32.3f);Assert.That(knights.All(a=>f.Timelines(a,7737)==1),Is.True);
        Assert.That(knights.All(a=>a.IsActive),Is.True,"Unobserved playback completion is not guessed.");
        f.Advance(35.5f);
        Assert.That(f.Fake.Timeline.Rows.Skip(ringRowsFrom).Any(row=>row["kind"]=="ability"&&knights.Any(a=>row["actor"]==a.EntityId.ToString("X8"))),Is.False);
        f.Advance(35.8f);Assert.That(f.Knights().Select(a=>a.BNpcBaseId),Is.EquivalentTo(Expected.Select(e=>e.Oid)));
        f.Advance(45.3f);Assert.That(f.Knights().Select(a=>a.BNpcBaseId),Is.EquivalentTo(new uint[]{0x3139,0x3158,0x313A,0x315C}));
        f.Advance(65.4f);Assert.That(knights.All(a=>!a.IsActive),Is.True);Assert.That(f.Knights().Any(a=>knights.Contains(a)),Is.False);Assert.That(boss.Position,Is.EqualTo(position));Assert.That(boss.Health,Is.EqualTo(hp));
        Assert.That(f.Scenario.Encounter.Actors,Has.Count.EqualTo(1));Assert.That(f.Scenario.FriendlyCombatActors,Is.Empty);
    }

    [Test]
    public void ADeadRingKnightIsNotReplacedOrGivenTheLaterWarp()
    {
        using var f=new Fixture(19);f.Advance(24.2f);var actors=f.Knights();var dead=actors[0];var entity=dead.EntityId;
        dead.ApplyDamage(dead.Health,7,"owned presentation actor dies");f.Advance(32.4f);
        Assert.That(dead.Dead,Is.True);Assert.That(f.Knights().Count(a=>a.BNpcBaseId==dead.BNpcBaseId),Is.EqualTo(1));
        Assert.That(f.Timelines(entity,4562),Is.EqualTo(1));Assert.That(f.Timelines(entity,7737),Is.Zero);
        Assert.That(f.Scenario.Encounter.Actors,Has.Count.EqualTo(1));
        Assert.That(f.Scenario.CurrentPhaseId,Is.EqualTo(nameof(DsrStart.P2Thordan)));
    }

    [Test]
    public void EachRingModelWaitsForReadinessAndLateUnshownActorsDoNotPopInAfterWarp()
    {
        using var f=new Fixture(19){AutoReady=false};f.Advance(24.1f);var actors=f.Knights();
        Assert.That(actors.All(a=>f.Timelines(a,4562)==0),Is.True);
        var native=f.Fake.BattleCharas.ActorAt(actors[0].Proxy!.Slot)!;native.IsModelReady=true;native.IsDrawObjectVisible=false;
        f.Frame();Assert.That(f.Timelines(actors[0],4562),Is.EqualTo(1));
        f.Advance(32.3f);
        Assert.That(actors.Skip(1).All(a=>!a.IsActive),Is.True);
        Assert.That(f.Timelines(actors[0],7737),Is.EqualTo(1));
        Assert.That(actors.Skip(1).All(a=>f.Timelines(a,4562)==0&&f.Timelines(a,7737)==0),Is.True);
    }

    [TestCase("unavailable")] [TestCase("nan")] [TestCase("not-started")]
    public void WarpRetirementNeedsObservedValidPlaybackRatherThanAnAssumedDuration(string unreadable)
    {
        using var f=new Fixture(19);f.Advance(32.3f);var actors=f.Knights();
        var actor=actors[2];var entity=actor.EntityId;var proxy=(FakeBattleChara)actor.Proxy!;
        if(unreadable=="unavailable")proxy.TimelineReadbackAvailable=false;
        if(unreadable=="nan")proxy.PlayingTimelines[7737]=float.NaN;
        f.Advance(34);Assert.That(actor.IsActive,Is.True);
        proxy.TimelineReadbackAvailable=true;proxy.PlayingTimelines[7737]=.5f;f.Frame();
        var before=f.Fake.Timeline.Rows.Count;
        using var snapshot=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.WardSceneSnapshot));
        Assert.That(snapshot.RootElement.GetProperty("Actors").EnumerateArray().Single(a=>a.GetProperty("EntityId").GetUInt32()==actor.EntityId).GetProperty("ObservedWarpStart").GetBoolean(),Is.True);
        Assert.That(f.Fake.Timeline.Rows.Count,Is.EqualTo(before));
        proxy.PlayingTimelines.Remove(7737);f.Frame();
        Assert.That(actor.IsActive,Is.True,"Original guide is retained for its authored later return.");Assert.That(actors.Where(a=>a!=actor).All(a=>a.IsActive),Is.True);
        Assert.That(f.Timelines(entity,4562),Is.EqualTo(1));Assert.That(f.Timelines(entity,7737),Is.EqualTo(1));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("transition")]
    public void RunBoundariesDoNotLeaveOrReplayTheRing(string operation)
    {
        using var f=new Fixture(19);f.Advance(25.2f);var actors=f.Knights();Assert.That(actors,Has.Length.EqualTo(8));
        if(operation=="leave")f.Game.Leave();
        else if(operation=="transition")f.Boss.ApplyDamage(f.Boss.Health,7,"original P2completion");
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<60;i++)f.Frame();
        Assert.That(actors.All(a=>!a.IsActive),Is.True);Assert.That(f.Knights(),Is.Empty);
        Assert.That(actors.All(a=>f.Timelines(a,7737)==0),Is.True);
    }

    [Test]
    public void AFrameThatMissesTheEntireAppearanceWindowCannotSpawnAnOldRing()
    {
        FakeGame.Install();using var world=new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>world.Events.Elapsed));
        var e=new AnoMech.Scenarios.Dsr.Rules.DsrEncounter(19){ProtectedPractice=true};e.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P2Thordan);e.SetPaused(false);
        while(e.Time<33)e.Advance(.2f);
        var boss=world.SpawnEnemy(new EnemySpawnConfig(0x313C));
        var scene=new DsrWardScene();scene.Update(e,world,new Dictionary<string,SimEnemy>{{"BossP2",boss!}});
        Assert.That(world.Children.OfType<SimEnemy>().Count(),Is.EqualTo(1));scene.Clear();
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);internal bool AutoReady=true;
        internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==0x313C);
        internal Fixture(int seed)
        {
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,seed));Frame();
        }
        internal void Frame()
        {
            if(AutoReady)foreach(var actor in Game.World.Children.OfType<SimEnemy>())
                if(actor.Proxy is {} p&&Fake.BattleCharas.ActorAt(p.Slot) is {} native)native.IsModelReady=true;
            Fake.Frame(.05f,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        internal SimEnemy[] Knights()=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&Expected.Any(e=>e.Oid==a.BNpcBaseId)).ToArray();
        internal int Timelines(SimEnemy actor,ushort id)=>Timelines(actor.EntityId,id);
        internal int Timelines(uint entity,ushort id)=>Fake.Timeline.Rows.Count(row=>row["kind"]=="ac"&&row["actor"]==entity.ToString("X8")&&row["id"]=="0x197"&&row["p"]==SimTimeline.Params(id));
        public void Dispose()=>Game.Dispose();
    }
}
