using System.Text.Json;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP5WrathSceneTests
{
    private static readonly uint[] Bodies=[0x3156,0x3157,0x313A];
    private static readonly int[] Actions=[27533,27534,25306,25547,25573,27536];

    [TestCase(.05f,1)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void WholeWrathTailUsesThreeOriginalBodiesAndFourteenReadySourcesExactlyOnce(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(61);var bodies=f.BodyActors;
        Assert.That(bodies.Select(a=>a.BNpcBaseId),Is.EquivalentTo(Bodies));var ids=bodies.ToDictionary(a=>a.BNpcBaseId,a=>a.EntityId);
        Assert.That(f.Helpers,Has.Length.EqualTo(14));
        Assert.That(f.Rows("cast",27533),Is.Empty);Assert.That(f.Rows("cast",27534),Is.Empty);
        foreach(var body in bodies)Assert.That(f.Timeline(ids[body.BNpcBaseId],body.BNpcBaseId==0x313A?(ushort)7747:(ushort)7748),Is.EqualTo(1));
        f.Advance(65.5f);
        foreach(var action in new[]{27533,27534,25306})Assert.That(f.Rows("cast",action),Has.Length.EqualTo(1));
        f.Advance(71.5f);
        var helpers=f.Helpers;Assert.That(helpers.Select(a=>a.EntityId).Distinct().Count(),Is.EqualTo(14));
        foreach(var (action,count) in new[]{(27533,1),(27534,1),(25306,1),(25547,8),(25573,4),(27536,2)})
        {
            var cues=f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==action).ToArray();
            Assert.That(cues,Has.Length.EqualTo(count));Assert.That(f.Rows("ability",action),Has.Length.EqualTo(count));
            foreach(var cue in cues)
            {
                var prepared=f.Resolver.Prepared.Single(p=>ReferenceEquals(p.Cue,cue));
                Assert.That(prepared.Source.Proxy!.Exists,Is.True);Assert.That(prepared.Releases,Is.EqualTo(1));
                var packet=f.Fake.BattleCharas.ActionEffects.Single(e=>e.Source==prepared.Source.EntityId&&e.Effect.ActionId==action);
                Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(cue.ResolvedHitSlots!.Select(s=>f.Game.World.Party.Get(s)!.EntityId)));
                Assert.That(packet.Effect.Position.X,Is.EqualTo(cue.Position.X+100).Within(.001));Assert.That(packet.Effect.Position.Z,Is.EqualTo(cue.Position.Y+100).Within(.001));
                if(action==25573)Assert.That(packet.Effect.AnimationTarget,Is.Null);
                else Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
                if(action is 27533 or 27534 or 25306)Assert.That(packet.Source,Is.EqualTo(ids[action==27533?0x3156u:action==27534?0x3157u:0x313Au]));
                else Assert.That(helpers.Any(a=>a.EntityId==packet.Source&&a.BNpcBaseId==0x233C),Is.True);
            }
        }
        Assert.That(f.Resolver.Prepared,Has.Count.EqualTo(17));Assert.That(bodies.Concat(helpers).All(a=>!a.Proxy!.IsCasting),Is.True);
        Assert.That(f.Rows("cast",25573),Has.Length.EqualTo(4));Assert.That(f.Scenario.Encounter.Actors.All(a=>!Bodies.Contains(a.OID)),Is.True);
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().All(e=>!e.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.True);
        f.Advance(75);Assert.That(bodies.All(a=>!a.IsActive),Is.True);
    }

    [Test]
    public void OriginalResolvedLightningAndGroundPositionsAndPreparedHitsetsDoNotFollowALaterMove()
    {
        using var f=new Fixture();f.Advance(67.45f);
        var first=f.Resolver.Prepared.First(p=>p.Cue.ActionId==25573);var oldPosition=first.Cue.Position;var ids=first.Hits.Select(a=>a.EntityId).ToArray();
        foreach(var actor in first.Hits){actor.SetPosition(new Vector3(35,0,35));actor.AddStatus(1191,20);}
        f.Advance(68.1f);Assert.That(first.Releases,Is.EqualTo(1));Assert.That(f.Resolver.Prepared.Count(p=>ReferenceEquals(p.Cue,first.Cue)),Is.EqualTo(1));
        var packet=f.Fake.BattleCharas.ActionEffects.Single(p=>p.Source==first.Source.EntityId&&p.Effect.ActionId==25573);
        Assert.That(packet.Effect.Position.X,Is.EqualTo(oldPosition.X+100).Within(.001));Assert.That(packet.Effect.Position.Z,Is.EqualTo(oldPosition.Y+100).Within(.001));
        Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(ids));
    }

    [TestCase("dragon")] [TestCase("altar")] [TestCase("grinnaux-before-hazard")]
    public void DeathCancelsOriginalNativeOnlyBarWithoutFallbackOrDeletingItsRuleHit(string which)
    {
        using var f=new Fixture();f.Advance(65);
        var victim=which=="altar"?f.Helpers.First(a=>a.Proxy!.IsCasting&&a.Proxy.CastActionId==25573):f.BodyActors.Single(a=>a.BNpcBaseId==(which=="dragon"?0x3156u:0x313Au));
        var action=which=="altar"?25573:which=="dragon"?27533:25306;var expected=action==25573?3:0;
        if(which=="grinnaux-before-hazard")Assert.That(f.Scenario.Encounter.Hazards.Any(h=>h.ActionId==25306),Is.False);
        var native=f.Fake.BattleCharas.ActorAt(victim.Proxy!.Slot)!;Assert.That(native.IsCasting,Is.True);
        victim.ApplyDamage(victim.Health,7,"owned Wrath presentation source dies");f.Frame();Assert.That(native.IsCasting,Is.False);
        f.Advance(71.5f);Assert.That(f.Rows("ability",action),Has.Length.EqualTo(expected));
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==action),Is.EqualTo(action==25573?4:1));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void RunBoundaryCancelsRealBarsIncludingTheOriginalGrinnauxBeforeItsHazardExists(string operation)
    {
        using var f=new Fixture();f.Advance(65);var owners=f.BodyActors.Concat(f.Helpers).ToArray();
        var natives=owners.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();Assert.That(natives.Count(a=>a.IsCasting),Is.GreaterThanOrEqualTo(3));
        var before=f.Fake.BattleCharas.ActionEffects.Count(e=>Actions.Contains((int)e.Effect.ActionId));
        if(operation=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true,f.Resolver),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<10;i++)f.Frame();Assert.That(natives.All(n=>!n.IsCasting),Is.True);Assert.That(owners.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e=>Actions.Contains((int)e.Effect.ActionId)),Is.EqualTo(before));
    }

    [Test]
    public void SourceStillUnboundAtOriginalResolveIsNotPreparedAgainAfterArrival()
    {
        using var f=new Fixture();f.Advance(57);
        f.Fake.BattleCharas.PacketSpawnFrames=(300,300);f.Advance(71.5f);
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&Actions.Contains(c.ActionId)),Is.EqualTo(17));
        Assert.That(f.Resolver.Prepared,Has.Count.EqualTo(3));
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Count(e=>e.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.EqualTo(14));
        f.Fake.BattleCharas.PacketSpawnFrames=(0,0);f.Advance(76);
        Assert.That(f.Helpers.All(a=>a.Proxy is{Exists:true}),Is.True);
        Assert.That(f.Resolver.Prepared,Has.Count.EqualTo(3));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e=>Actions.Contains((int)e.Effect.ActionId)),Is.EqualTo(3));
    }

    [Test]
    public void LaterSameNumberedDeathTrioCuesAreNotClaimedByThisWrathScene()
    {
        using var f=new Fixture();f.Advance(71.5f);var scene=new DsrP5WrathScene();scene.Update(f.Scenario.Encounter,f.Game.World);
        var cue=new Cue{Kind="Resolve",ActionId=27533,AssociatedHazard=new(){ActionId=27533,Resolve=124.8f}};
        Assert.That(scene.TrySource(cue,out _),Is.False);Assert.That(scene.TryDestination(cue,out _),Is.False);scene.Clear();
        cue=new Cue{Kind="Resolve",ActionId=25573,AssociatedHazard=new(){ActionId=25573,Start=124.8f,Resolve=128.8f}};
        Assert.That(scene.TrySource(cue,out _),Is.False);
    }

    internal sealed record Prepared(Cue Cue,SimCharacter Source,SimCharacter[] Hits){internal int Releases;}
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal List<Prepared> Prepared=[];
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.Kind!="Resolve"||!Actions.Contains(cue.ActionId))return;
            Assert.That(context.Caster.Proxy is{Exists:true},Is.True,$"{cue.ActionId} at {cue.At} owner {(context.Caster as SimEnemy)?.BNpcBaseId:X} origin {cue.Position}");var p=new Prepared(cue,context.Caster,context.Hits.ToArray());Prepared.Add(p);
            context.RegisterExternalResponse(()=>{p.Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly Resolver Resolver=new();internal readonly DsrScenario Scenario;private readonly float dt;
        internal SimEnemy[] BodyActors=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&Bodies.Contains(a.BNpcBaseId)).ToArray();
        internal JsonElement Snapshot{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P5WrathSceneSnapshot));return d.RootElement.Clone();}}
        internal SimEnemy[] Helpers{get{var ids=Snapshot.GetProperty("ReservedHelpers").EnumerateArray().Select(a=>a.GetProperty("EntityId").GetUInt32()).ToHashSet();return Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&ids.Contains(a.EntityId)).ToArray();}}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P5Thordan,()=>true,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}
            Fake.Frame(dt,Game.Tick);
        }
        internal Dictionary<string,string>[] Rows(string kind,int action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()).ToArray();
        internal int Timeline(uint id,ushort timeline)=>Fake.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["actor"]==id.ToString("X8")&&r["id"]=="0x197"&&r["p"]==SimTimeline.Params(timeline));
        internal void Advance(float t){var budget=(int)Math.Ceiling(Math.Max(0,t-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
