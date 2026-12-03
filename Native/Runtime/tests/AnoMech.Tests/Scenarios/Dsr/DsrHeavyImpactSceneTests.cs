using System.Numerics;
using System.Reflection;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHeavyImpactSceneTests
{
    private static readonly float[] Times=[41.7f,43.6f,45.5f,47.4f,49.3f];

    [TestCase(1)] [TestCase(19)]
    public void OriginalGuerriqueAndOneMeshlessHelperOwnTheWindupAndAllFiveUnchangedRingReleases(int seed)
    {
        using var f=new Fixture(seed);f.Advance(24.2f);var body=f.Body;var bodyId=body.EntityId;
        f.Advance(33.7f);Assert.That(f.Body,Is.SameAs(body));Assert.That(body.EntityId,Is.EqualTo(bodyId));
        Assert.That(body.Position,Is.EqualTo(new Vector3(0,0,16)));Assert.That(f.Timeline(bodyId,7747),Is.EqualTo(1));
        f.Advance(35.1f);Assert.That(f.Helper,Is.Null);f.Advance(35.6f);var helper=f.Helper!;var helperId=helper.EntityId;
        Assert.That(helper.SpawnConfig.Visibility,Is.EqualTo(SpawnVisibility.InvisibleHelper));
        Assert.That(helper.SpawnConfig.NameId,Is.EqualTo(3641));Assert.That(helper.Targetable,Is.False);
        Assert.That(helper.Position,Is.EqualTo(new Vector3(0,0,16)));Assert.That(helper.BNpcBaseId,Is.EqualTo(0x233C));
        f.Advance(36f);
        Assert.That(f.Rows("cast",25557).Single()["actor"],Is.EqualTo(Id(bodyId)));
        Assert.That(f.Rows("cast",25558).Single()["actor"],Is.EqualTo(Id(helperId)));
        Assert.That(f.Rows("cast",25558).Single()["target"],Is.EqualTo(Id(helperId)));
        Assert.That(f.Rows("ability",25557),Is.Empty);
        f.Advance(40.5f);var windup=f.Rows("ability",25557).Single();
        Assert.That(windup["actor"],Is.EqualTo(Id(bodyId)));Assert.That(windup["targets"],Is.EqualTo(Id(bodyId)));
        Assert.That(windup["damage_type"],Is.Empty);Assert.That(body.Health,Is.EqualTo(1));
        ((SimPartyNpc)f.Game.World.Party.Get(7)!).OnKilled(false);
        for(var i=0;i<5;i++)
        {
            f.Advance(Times[i]-.2f);var h=f.Scenario.Encounter.Hazards.Single(h=>h.ActionId==25558+i);
            foreach(var member in f.Game.World.Party.AllMembers())member.SetPosition(new Vector3(i*6+3,0,16));
            f.Advance(Times[i]+.4f);var release=f.Rows("ability",(uint)(25558+i)).Single();
            Assert.That(release["actor"],Is.EqualTo(Id(helperId)));Assert.That(release["damage_type"],Is.Empty);
            Assert.That(release["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(h.ResolvedHitSlots!.Select(slot=>Id(f.Game.World.Party.Get(slot)!.EntityId))));
            Assert.That(h.ResolvedHitSlots,Is.EquivalentTo(Enumerable.Range(0,7)));
            Assert.That(h.Origin.X,Is.Zero);Assert.That(h.Origin.Y,Is.EqualTo(16));
            Assert.That(h.Radius,Is.EqualTo((i+1)*6));Assert.That(h.InnerRadius,Is.EqualTo(i*6));Assert.That(h.Resolve,Is.EqualTo(Times[i]));
            Assert.That(h.Shape,Is.EqualTo(i==0?Shape.Circle:Shape.Donut));Assert.That(f.Helper,Is.SameAs(helper));
        }
        Assert.That(body.IsActive,Is.False);Assert.That(helper.IsActive,Is.True,"The meshless reference source has no calibrated post-ring retirement event.");
        Assert.That(f.Scenario.Encounter.Actors,Has.Count.EqualTo(1));Assert.That(f.Scenario.FriendlyCombatActors,Is.Empty);
        var before=f.Fake.Timeline.Rows.Count;
        using var snapshot=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.HeavyImpactSceneSnapshot));
        Assert.That(snapshot.RootElement.GetProperty("RingCount").GetInt32(),Is.EqualTo(5));
        Assert.That(f.Fake.Timeline.Rows.Count,Is.EqualTo(before));
        f.Game.Leave();f.Frame();Assert.That(helper.IsActive,Is.False);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("natural")]
    public void OwnedSourcesAndTheirPendingNativeBarsCannotLeakAcrossRunBoundaries(string operation)
    {
        using var f=new Fixture(19);f.Advance(operation=="natural"?64:37);var body=f.BodyOrNull;var helper=f.Helper!;
        var proxy=(FakeBattleChara)helper.Proxy!;var before=Enumerable.Range(25557,6).Sum(id=>f.Rows("ability",(uint)id).Length);
        if(operation=="leave")f.Game.Leave();
        else if(operation=="natural")f.Boss.ApplyDamage(f.Boss.Health,7,"normal targetable P2completion after the trio");
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<160;i++)f.Frame();
        Assert.That(helper.IsActive,Is.False);Assert.That(proxy.IsCasting,Is.False);
        if(body!=null)Assert.That(body.IsActive,Is.False);
        Assert.That(Enumerable.Range(25557,6).Sum(id=>f.Rows("ability",(uint)id).Length),Is.EqualTo(before));
    }

    [TestCase("body")] [TestCase("helper")]
    public void DeadSourceDoesNotReleaseOrGetReplacedWhileTheOtherOriginalOwnerRemainsIndependent(string dying)
    {
        using var f=new Fixture(19);f.Advance(37);var body=f.Body;var helper=f.Helper!;var source=dying=="body"?body:helper;
        var entity=source.EntityId;source.ApplyDamage(source.Health,7,"original source dies during its cast");f.Frame();
        Assert.That(source.Proxy!.IsCasting,Is.False);f.Advance(50);
        Assert.That(f.Rows("ability",25557),Has.Length.EqualTo(dying=="body"?0:1));
        Assert.That(Enumerable.Range(25558,5).Sum(id=>f.Rows("ability",(uint)id).Length),Is.EqualTo(dying=="helper"?0:5));
        Assert.That(f.Rows("cast",25558),Has.Length.EqualTo(1));
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.ActionId is >=25558 and <=25562&&c.Kind=="Resolve"),Is.EqualTo(5));
        Assert.That(Enumerable.Range(25557,6).SelectMany(id=>f.Rows("ability",(uint)id)).Any(r=>r["actor"]==Id(entity)),Is.False);
    }

    [Test]
    public void OriginalMeshlessCasterDoesNotWaitForTheSeparateGuerriqueModelToReturn()
    {
        using var f=new Fixture(19);f.Advance(32);var body=f.Body;f.BodyReady=false;f.Advance(35.6f);
        var helper=f.Helper;Assert.That(helper,Is.Not.Null);Assert.That(f.Rows("cast",25557),Is.Empty);
        f.Advance(36);Assert.That(f.Rows("cast",25558),Has.Length.EqualTo(1));
        Assert.That(f.Timeline(body.EntityId,7747),Is.Zero);
        f.BodyReady=true;f.Frame();Assert.That(f.Timeline(body.EntityId,7747),Is.EqualTo(1));
        f.Advance(50);Assert.That(f.Helper,Is.SameAs(helper));
        Assert.That(Enumerable.Range(25558,5).Sum(id=>f.Rows("ability",(uint)id).Length),Is.EqualTo(5));
    }

    [Test]
    public void OnlyActualOriginalHazardInstancesCanSelectTheOwnedSharedSource()
    {
        using var f=new Fixture(19);f.Advance(42.1f);
        var scene=(DsrHeavyImpactScene)typeof(DsrScenario).GetField("heavyImpactScene",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(f.Scenario)!;
        var cue=f.Scenario.Encounter.Cues.Single(c=>c.ActionId==25558&&c.Kind=="Resolve");
        Assert.That(scene.TrySource(cue,out var original),Is.True);Assert.That(original,Is.SameAs(f.Helper));
        var clone=new Cue{Kind="Resolve",ActionId=25558,At=cue.At,Position=cue.Position,AssociatedHazard=new Hazard{ActionId=25558,Resolve=41.7f,Origin=cue.Position}};
        Assert.That(scene.TrySource(clone,out _),Is.False,"Equal numeric fields cannot impersonate the original ring object.");
        var wrongAction=new Cue{Kind="Resolve",ActionId=25562,AssociatedHazard=cue.AssociatedHazard};
        Assert.That(scene.TrySource(wrongAction,out _),Is.False);
        f.Game.Leave();f.Frame();Assert.That(scene.TrySource(cue,out _),Is.False);
    }

    private static string Id(uint id)=>id.ToString("X8");
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario=new(DsrStart.P2Thordan,()=>true);
        internal bool BodyReady=true;
        internal SimEnemy? BodyOrNull=>Game.World.Children.OfType<SimEnemy>().SingleOrDefault(a=>a.BNpcBaseId==0x315D);
        internal SimEnemy Body=>BodyOrNull!;
        internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==0x313C);
        internal SimEnemy? Helper
        {
            get
            {
                using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.HeavyImpactSceneSnapshot));
                var id=doc.RootElement.GetProperty("Helper").GetProperty("EntityId").GetUInt32();
                return id==0?null:Game.World.Children.OfType<SimEnemy>().SingleOrDefault(a=>a.EntityId==id);
            }
        }
        internal Fixture(int seed)
        {
            Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,seed));Frame();
        }
        internal void Frame()
        {
            foreach(var actor in Game.World.Children.OfType<SimEnemy>())
                if(actor.Proxy is {} p&&Fake.BattleCharas.ActorAt(p.Slot) is {} native)native.IsModelReady=actor.BNpcBaseId!=0x315D||BodyReady;
            Fake.Frame(.05f,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time)Frame();}
        internal Dictionary<string,string>[] Rows(string kind,uint action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint entity,ushort timeline)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==Id(entity)&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(timeline));
        public void Dispose()=>Game.Dispose();
    }
}
