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

public sealed class DsrP5FinaleSceneTests
{
    private static bool IsFinaleAction(int id)=>id is 25308 or 25311 or 25553 or 25554;

    [TestCase(.05f,1)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void ThreeOriginalKnightsAndTenReadyCarriersPreserveOriginalElevenHits(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(131.5f);var bodies=f.Bodies;var carriers=f.Carriers;
        Assert.That(bodies.Select(a=>a.BNpcBaseId),Is.EquivalentTo(new uint[]{0x313B,0x315F,0x313A}));Assert.That(carriers,Has.Length.EqualTo(10));
        var charibert=bodies.Single(a=>a.BNpcBaseId==0x313B);var noudenet=bodies.Single(a=>a.BNpcBaseId==0x315F);var grinnaux=bodies.Single(a=>a.BNpcBaseId==0x313A);
        Assert.That(charibert.Position.X,Is.EqualTo(-9).Within(.001));Assert.That(charibert.Position.Z,Is.EqualTo(0).Within(.001));
        Assert.That(noudenet.Position.X,Is.EqualTo(0).Within(.001));Assert.That(noudenet.Position.Z,Is.EqualTo(-9).Within(.001));Assert.That(grinnaux.Position,Is.EqualTo(Vector3.Zero));
        foreach(var actor in bodies)Assert.That(f.Appearance(actor),Is.EqualTo(1));
        f.Advance(134);foreach(var action in new[]{25308,25310,27543})Assert.That(f.Rows("cast",action),Has.Length.EqualTo(1));
        f.Advance(141);
        Assert.That(f.Resolver.Prepared,Has.Count.EqualTo(11));
        Assert.That(f.Packets.Count(p=>IsFinaleAction((int)p.Effect.ActionId)),Is.EqualTo(11));
        foreach(var p in f.Resolver.Prepared)
        {
            Assert.That(p.Releases,Is.EqualTo(1));var packet=f.Packets.Single(e=>e.Source==p.Source.EntityId&&e.Effect.ActionId==p.Cue.ActionId);
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(p.HitIds));
            if(p.Cue.ActionId==25311)
            {
                Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(f.Game.World.Party.Get(p.Cue.TargetSlot)!.EntityId));
                Assert.That(carriers.Any(a=>a.EntityId==packet.Source),Is.True);
            }
            else
            {
                Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
                Assert.That(packet.Effect.Position.X,Is.EqualTo(p.Cue.Position.X+100).Within(.001));Assert.That(packet.Effect.Position.Z,Is.EqualTo(p.Cue.Position.Y+100).Within(.001));
                Assert.That(p.Cue.ActionId==25308?packet.Source==grinnaux.EntityId:carriers.Any(a=>a.EntityId==packet.Source),Is.True);
            }
        }
        var meteor=f.Packets.Single(e=>e.Effect.ActionId==27543);Assert.That(meteor.Source,Is.EqualTo(noudenet.EntityId));
        Assert.That(meteor.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(new[]{noudenet.EntityId}));
        Assert.That(f.Packets.Any(e=>e.Effect.ActionId==25310),Is.False);
        Assert.That(f.Scenario.Encounter.Actors.Count(a=>a.Key.StartsWith("Meteor")),Is.EqualTo(8));
        Assert.That(f.Scenario.Encounter.Actors.Any(a=>a.OID is 0x313A or 0x313B or 0x315F),Is.False);
        Assert.That(bodies.Concat(carriers).All(a=>!a.Proxy!.IsCasting),Is.True);
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Any(a=>a.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.False);
        f.Advance(148);Assert.That(bodies.Concat(carriers).All(a=>!a.IsActive),Is.True);
    }

    [Test]
    public void OriginalFireQuoteAndHitIdentityAreNotRepreparedAfterMovementOrStatusChanges()
    {
        using var f=new Fixture();f.Advance(137.8f);var fire=f.Resolver.Prepared.Where(p=>p.Cue.ActionId==25311).ToArray();Assert.That(fire,Has.Length.EqualTo(8));
        foreach(var actor in f.Game.World.Party.AllMembers()){actor.SetPosition(new Vector3(35,0,35));actor.AddStatus(1191,20);}
        f.Advance(138.5f);
        foreach(var p in fire)
        {
            Assert.That(p.Releases,Is.EqualTo(1));Assert.That(f.Resolver.Prepared.Count(x=>ReferenceEquals(x.Cue,p.Cue)),Is.EqualTo(1));
            var packet=f.Packets.Single(e=>e.Source==p.Source.EntityId&&e.Effect.ActionId==25311);
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(p.HitIds));
        }
    }

    [TestCase("grinnaux-before-hazard")] [TestCase("charibert")] [TestCase("noudenet")]
    public void OriginalCasterDeathCancelsItsActualBarAndPendingSelfVisual(string which)
    {
        using var f=new Fixture();f.Advance(which=="grinnaux-before-hazard"?132:134);
        var oid=which=="charibert"?0x313Bu:which=="noudenet"?0x315Fu:0x313Au;var actor=f.Bodies.Single(a=>a.BNpcBaseId==oid);
        if(which=="grinnaux-before-hazard")Assert.That(f.Scenario.Encounter.Hazards.Any(h=>h.ActionId==25308),Is.False);
        var native=f.Fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;Assert.That(native.IsCasting,Is.True);actor.ApplyDamage(actor.Health,9);f.Frame();Assert.That(native.IsCasting,Is.False);
        f.Advance(141);Assert.That(f.Packets.Count(p=>IsFinaleAction((int)p.Effect.ActionId)),Is.EqualTo(which=="grinnaux-before-hazard"?10:11));
        if(which=="noudenet")Assert.That(f.Packets.Any(p=>p.Effect.ActionId==27543),Is.False);
        Assert.That(f.Scenario.Encounter.Actors.Count(a=>a.Key.StartsWith("Meteor")),Is.EqualTo(8));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void RunBoundaryCancelsBarsAndMeteorVisualWithoutLateRelease(string operation)
    {
        using var f=new Fixture();f.Advance(134);var owners=f.Bodies.Concat(f.Carriers).ToArray();var natives=owners.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();
        Assert.That(natives.Count(a=>a.IsCasting),Is.EqualTo(3));var before=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true,f.Resolver),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<10;i++)f.Frame();Assert.That(natives.All(a=>!a.IsCasting),Is.True);Assert.That(owners.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(before).Any(e=>IsFinaleAction((int)e.Effect.ActionId)||e.Effect.ActionId==27543),Is.False);
    }

    [Test]
    public void LateModelArrivalDoesNotResnapshotPastCueOrInventLateMeteorRelease()
    {
        using var f=new Fixture();f.Fake.BattleCharas.PacketSpawnFrames=(240,240);f.Advance(139);
        Assert.That(f.Resolver.Prepared,Is.Empty);Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Count(a=>a.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.EqualTo(11));
        f.Fake.BattleCharas.PacketSpawnFrames=(0,0);f.Advance(145);
        Assert.That(f.Bodies.Concat(f.Carriers).All(a=>a.Proxy is{Exists:true}),Is.True);Assert.That(f.Resolver.Prepared,Is.Empty);
        Assert.That(f.Packets.Any(e=>IsFinaleAction((int)e.Effect.ActionId)||e.Effect.ActionId==27543),Is.False);
    }

    [Test]
    public void EarlierSameNumberedP1AndP2HazardsCannotBeClaimed()
    {
        using var f=new Fixture();f.Advance(131);var scene=new DsrP5FinaleScene();scene.Update(f.Scenario.Encounter,f.Game.World);
        foreach(var (action,at) in new[]{(25308,55f),(25311,87.8f),(25553,105.9f),(25554,105.9f)})
        {
            var cue=new Cue{Kind="Resolve",ActionId=action,AssociatedHazard=new(){ActionId=action,Resolve=at}};
            Assert.That(scene.TrySource(cue,out _),Is.False);Assert.That(scene.TryDestination(cue,out _),Is.False);
        }
        scene.Clear();
    }

    internal sealed record Prepared(Cue Cue,SimCharacter Source,uint[] HitIds){internal int Releases;}
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<Prepared> Prepared=[];
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.Kind!="Resolve"||cue.At<125||!IsFinaleAction(cue.ActionId))return;
            Assert.That(context.Caster.Proxy is{Exists:true},Is.True,$"{cue.ActionId} at {cue.At}");var p=new Prepared(cue,context.Caster,context.Hits.Select(a=>a.EntityId).ToArray());Prepared.Add(p);
            context.RegisterExternalResponse(()=>{p.Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly Resolver Resolver=new();internal readonly DsrScenario Scenario;
        private readonly float dt;private readonly int before;
        internal IReadOnlyList<(uint Source,ActionEffectData Effect)> Packets=>Fake.BattleCharas.ActionEffects.Skip(before).ToArray();
        internal JsonElement Snapshot{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P5FinaleSceneSnapshot));return d.RootElement.Clone();}}
        internal SimEnemy[] Bodies=>From("Actors");internal SimEnemy[] Carriers=>From("Carriers");
        private SimEnemy[] From(string key){var ids=Snapshot.GetProperty(key).EnumerateArray().Select(a=>a.GetProperty("EntityId").GetUInt32()).ToHashSet();return Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&ids.Contains(a.EntityId)).ToArray();}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P5Thordan,()=>true,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();Advance(125);before=Fake.BattleCharas.ActionEffects.Count;
        }
        internal void Frame(){foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}Fake.Frame(dt,Game.Tick);}
        internal Dictionary<string,string>[] Rows(string kind,int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>125).ToArray();
        internal int Appearance(SimEnemy actor)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==actor.EntityId.ToString("X8")&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(7747)&&float.Parse(r["t"],System.Globalization.CultureInfo.InvariantCulture)>125);
        internal void Advance(float t){var budget=(int)Math.Ceiling(Math.Max(0,t-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
