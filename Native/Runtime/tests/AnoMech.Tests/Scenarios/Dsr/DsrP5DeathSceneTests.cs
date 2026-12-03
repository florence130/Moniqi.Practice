using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP5DeathSceneTests
{
    private static readonly uint[] BodyOids=[0x315D,0x3166,0x3156,0x3130];
    private static bool IsDeathAction(int action)=>action is 27531 or 27533 or 27539 or 25549 or >=25558 and <=25562;

    [TestCase(.05f,1)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void ExistingSixteenDeathHitsKeepTheirOriginalSourcesAndWindupHasNoExtraPartyHit(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(112);var bodies=f.Bodies;var carriers=f.Carriers;
        Assert.That(bodies.Select(a=>a.BNpcBaseId),Is.EquivalentTo(BodyOids));Assert.That(carriers,Has.Length.EqualTo(9));
        foreach(var body in bodies)Assert.That(f.Appearance(body),Is.EqualTo(1));
        Assert.That(f.Rows("cast",27531),Is.Empty);
        f.Advance(117);foreach(var action in new[]{25557,25558,27531,27533,27539})Assert.That(f.Rows("cast",action),Has.Length.EqualTo(1));
        f.Advance(129);
        Assert.That(f.Resolver.Prepared,Has.Count.EqualTo(16));Assert.That(f.Packets.Count(p=>IsDeathAction((int)p.Effect.ActionId)),Is.EqualTo(16));
        var ringSources=new HashSet<uint>();var lightningSources=new HashSet<uint>();
        foreach(var p in f.Resolver.Prepared)
        {
            Assert.That(p.Releases,Is.EqualTo(1));
            var packet=f.Packets.Single(e=>e.Source==p.Source.EntityId&&e.Effect.ActionId==p.Cue.ActionId);
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(p.HitIds));
            if(p.Cue.ActionId==25549)
            {
                lightningSources.Add(packet.Source);Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(f.Game.World.Party.Get(p.Cue.TargetSlot)!.EntityId));
            }
            else
            {
                Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
                Assert.That(packet.Effect.Position.X,Is.EqualTo(p.Cue.Position.X+100).Within(.001));
                Assert.That(packet.Effect.Position.Z,Is.EqualTo(p.Cue.Position.Y+100).Within(.001));
                if(p.Cue.ActionId is >=25558 and <=25562)ringSources.Add(packet.Source);
                else Assert.That(packet.Source,Is.EqualTo(bodies.Single(a=>a.BNpcBaseId==(p.Cue.ActionId==27531?0x3166u:p.Cue.ActionId==27533?0x3156u:0x3130u)).EntityId));
            }
        }
        Assert.That(ringSources,Has.Count.EqualTo(1));Assert.That(lightningSources,Has.Count.EqualTo(8));Assert.That(ringSources.Overlaps(lightningSources),Is.False);
        var visual=f.Packets.Single(e=>e.Effect.ActionId==25557);Assert.That(visual.Source,Is.EqualTo(bodies.Single(a=>a.BNpcBaseId==0x315D).EntityId));
        Assert.That(visual.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(new[]{visual.Source}));
        Assert.That(f.Scenario.Encounter.Actors.Any(a=>BodyOids.Contains(a.OID)),Is.False);
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Count(),Is.EqualTo(16));
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Any(a=>a.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.False);
        f.Advance(148);Assert.That(bodies.Concat(carriers).All(a=>!a.IsActive),Is.True);Assert.That(f.Snapshot.GetProperty("Retired").GetBoolean(),Is.True);
    }

    [Test]
    public void OriginalResolvePreparesOnceBeforeTargetMotionAndStatusChanges()
    {
        using var f=new Fixture();f.Advance(122.1f);var lightning=f.Resolver.Prepared.Where(p=>p.Cue.ActionId==25549).ToArray();Assert.That(lightning,Has.Length.EqualTo(8));
        var versions=lightning.Select(p=>p.HitIds.ToArray()).ToArray();
        foreach(var actor in f.Game.World.Party.AllMembers()){actor.AddStatus(1191,20);actor.SetPosition(new Vector3(35,0,35));}
        f.Advance(123);
        for(var i=0;i<lightning.Length;i++)
        {
            var p=lightning[i];Assert.That(p.Releases,Is.EqualTo(1));Assert.That(f.Resolver.Prepared.Count(x=>ReferenceEquals(x.Cue,p.Cue)),Is.EqualTo(1));
            var packet=f.Packets.Single(x=>x.Source==p.Source.EntityId&&x.Effect.ActionId==25549);
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(versions[i]));
        }
    }

    [TestCase("ring")] [TestCase("dive-before-hazard")] [TestCase("windup")]
    public void DeadOriginalSourceCancelsNativeBarAndDoesNotRespawnOrFallBack(string which)
    {
        using var f=new Fixture();f.Advance(117);var victim=which=="ring"?f.Carriers.Single(a=>a.Proxy!.CastActionId==25558):f.Bodies.Single(a=>a.BNpcBaseId==(which=="windup"?0x315Du:0x3166u));
        if(which=="dive-before-hazard")Assert.That(f.Scenario.Encounter.Hazards.Any(h=>h.ActionId==27531),Is.False);
        var native=f.Fake.BattleCharas.ActorAt(victim.Proxy!.Slot)!;Assert.That(native.IsCasting,Is.True);victim.ApplyDamage(victim.Health,9);f.Frame();Assert.That(native.IsCasting,Is.False);
        f.Advance(129);Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.At>=100.7f&&IsDeathAction(c.ActionId)),Is.EqualTo(16));
        Assert.That(f.Packets.Count(p=>IsDeathAction((int)p.Effect.ActionId)),Is.EqualTo(which=="ring"?11:which=="windup"?16:15));
        if(which=="windup")Assert.That(f.Packets.Any(p=>p.Effect.ActionId==25557),Is.False);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void BoundaryCancelsAllOriginalBarsAndDelayedActions(string operation)
    {
        using var f=new Fixture();f.Advance(117);var owners=f.Bodies.Concat(f.Carriers).ToArray();var natives=owners.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();
        Assert.That(natives.Count(a=>a.IsCasting),Is.GreaterThanOrEqualTo(4));var count=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true,f.Resolver),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<10;i++)f.Frame();Assert.That(natives.All(a=>!a.IsCasting),Is.True);Assert.That(owners.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(count).Any(p=>IsDeathAction((int)p.Effect.ActionId)),Is.False);
    }

    [Test]
    public void LateNativeArrivalDoesNotReplayOrPreparePastOriginalHits()
    {
        using var f=new Fixture();f.Fake.BattleCharas.PacketSpawnFrames=(600,600);f.Advance(129);
        Assert.That(f.Resolver.Prepared,Is.Empty);Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Count(a=>a.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.EqualTo(16));
        f.Fake.BattleCharas.PacketSpawnFrames=(0,0);f.Advance(145);
        Assert.That(f.Bodies.Concat(f.Carriers).All(a=>a.Proxy is{Exists:true}),Is.True);
        Assert.That(f.Resolver.Prepared,Is.Empty);Assert.That(f.Packets.Any(p=>IsDeathAction((int)p.Effect.ActionId)),Is.False);
    }

    [Test]
    public void FirstWrathSameActionNumberCannotBeClaimedAndNoLateReplayAfterRetirement()
    {
        using var f=new Fixture();f.Advance(112);var scene=new DsrP5DeathScene();scene.Update(f.Scenario.Encounter,f.Game.World);
        var cue=new Cue{Kind="Resolve",ActionId=27533,AssociatedHazard=new(){ActionId=27533,Resolve=69.4f}};
        Assert.That(scene.TrySource(cue,out _),Is.False);scene.Clear();f.Advance(148);
        Assert.That(f.Snapshot.GetProperty("Retired").GetBoolean(),Is.True);
    }

    internal sealed record Prepared(Cue Cue,SimCharacter Source,uint[] HitIds){internal int Releases;}
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<Prepared> Prepared=[];
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.Kind!="Resolve"||cue.At<100.7f||!IsDeathAction(cue.ActionId))return;
            Assert.That(context.Caster.Proxy is{Exists:true},Is.True,$"{cue.ActionId} at {cue.At}");
            var p=new Prepared(cue,context.Caster,context.Hits.Select(a=>a.EntityId).ToArray());Prepared.Add(p);
            context.RegisterExternalResponse(()=>{p.Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly Resolver Resolver=new();
        internal readonly DsrScenario Scenario;private readonly float dt;private readonly int before;
        internal IReadOnlyList<(uint Source,ActionEffectData Effect)> Packets=>Fake.BattleCharas.ActionEffects.Skip(before).ToArray();
        internal JsonElement Snapshot{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P5DeathSceneSnapshot));return d.RootElement.Clone();}}
        internal SimEnemy[] Bodies{get{var ids=Snapshot.GetProperty("Actors").EnumerateArray().Select(a=>a.GetProperty("EntityId").GetUInt32()).ToHashSet();return Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&ids.Contains(a.EntityId)).ToArray();}}
        internal SimEnemy[] Carriers{get{var ids=Snapshot.GetProperty("LightningSources").EnumerateArray().Select(a=>a.GetProperty("EntityId").GetUInt32()).ToHashSet();ids.Add(Snapshot.GetProperty("RingSource").GetProperty("EntityId").GetUInt32());return Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&ids.Contains(a.EntityId)).ToArray();}}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P5Thordan,()=>true,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();Advance(105);before=Fake.BattleCharas.ActionEffects.Count;
        }
        internal void Frame(){foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}Fake.Frame(dt,Game.Tick);}
        internal Dictionary<string,string>[] Rows(string kind,int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>105).ToArray();
        internal int Appearance(SimEnemy actor)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==actor.EntityId.ToString("X8")&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(actor.BNpcBaseId==0x3156?7748u:7747u)&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>105);
        internal void Advance(float t){var budget=(int)Math.Ceiling(Math.Max(0,t-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
