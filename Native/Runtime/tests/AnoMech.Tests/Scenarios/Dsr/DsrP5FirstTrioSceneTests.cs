using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;
public sealed class DsrP5FirstTrioSceneTests
{
    [TestCase(.05f,1)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void OriginalModelsTethersLightningStatusAndFourSourceReleasesRemainOneContinuousChain(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(49.0f);Assert.That(f.Game.World.Children.OfType<SimTether>().Any(t=>t.TetherId==5),Is.False);
        f.Advance(53.9f);var plan=f.Scenario.Encounter.PinnedWrathPlan!;var bodies=f.Bodies;
        Assert.That(bodies.Select(a=>a.BNpcBaseId),Is.EquivalentTo(new uint[]{0x3166,0x315B,0x3159,0x315A}));
        Assert.That(bodies.All(a=>!a.Targetable&&!a.InEnemyList),Is.True);Assert.That(f.Scenario.Encounter.Actors.Any(a=>bodies.Any(b=>b.BNpcBaseId==a.OID)),Is.False);
        var links=f.Game.World.Children.OfType<SimTether>().Where(t=>t.IsActive&&t.TetherId==5).ToArray();Assert.That(links,Has.Length.EqualTo(2));
        foreach(var (oid,index) in new[]{(0x315Bu,0),(0x3159u,1)})Assert.That(links.Single(t=>(t.A as SimEnemy)?.BNpcBaseId==oid).B,Is.SameAs(f.Game.World.Party.Get(plan.Tethered[index])));
        var thunder=f.Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.BNpcBaseId==0x3156);
        var lightning=f.Packets.Single(p=>p.Effect.ActionId==27535);Assert.That(lightning.Source,Is.EqualTo(thunder.EntityId));Assert.That(lightning.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(thunder.EntityId));
        Assert.That(lightning.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(plan.Lightning.Select(slot=>f.Game.World.Party.Get(slot)!.EntityId)));
        foreach(var slot in plan.Lightning){var status=f.Game.World.Party.Get(slot)!.FindStatus(2833);Assert.That(status,Is.Not.Null);Assert.That(status!.ShownSource!.Value.ObjectId,Is.EqualTo(thunder.EntityId));}
        Assert.That(f.Game.World.Party.AllMembers().Count(a=>a.FindStatus(2833)!=null),Is.EqualTo(2));
        f.Advance(57);Assert.That(f.Resolver.Items,Has.Count.EqualTo(4));
        foreach(var item in f.Resolver.Items)
        {
            var packet=f.Packets.Single(p=>p.Source==item.Source.EntityId&&p.Effect.ActionId==item.Cue.ActionId);
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(item.HitIds));
            Assert.That(item.Releases,Is.EqualTo(1));
            Assert.That(((SimEnemy)item.Source).BNpcBaseId,Is.EqualTo(item.Cue.ActionId==27531?0x3166u:item.Cue.ActionId==29346?0x315Au:item.Cue.ActorKey=="SerIgnasse"?0x315Bu:0x3159u));
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(item.Cue.ActionId==27531?item.Source.EntityId:f.Game.World.Party.Get(item.Cue.TargetSlot)!.EntityId));
        }
        Assert.That(f.Game.World.Children.OfType<SimTether>().Any(t=>t.IsActive&&t.TetherId==5),Is.False);
        
        f.Advance(69);Assert.That(f.Game.World.Party.AllMembers().Any(a=>a.FindStatus(2833)!=null),Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==27536).Select(c=>c.TargetSlot),Is.EquivalentTo(plan.Lightning));
        Assert.That(f.Packets.Count(p=>p.Effect.ActionId==27536),Is.EqualTo(2));Assert.That(bodies.All(a=>!a.IsActive),Is.True);
    }

    [TestCase(.05f)] [TestCase(.7f)]
    public void VulnerabilityGainsAreFrozenPerOriginalCueAndNeverLeakLaterSkywardStateIntoEarlierQuotes(float dt)
    {
        using var f=new Fixture(dt);f.Advance(57);var expected=Enumerable.Range(0,8).ToDictionary(slot=>slot,_=>new HashSet<ushort>());
        foreach(var item in f.Resolver.Items.Where(i=>i.Cue.ActionId is 27530 or 29346))
        {
            foreach(var slot in Enumerable.Range(0,8))Assert.That(item.Statuses[slot],Is.EquivalentTo(expected[slot]),$"{item.Cue.ActionId} quote seat{slot}");
            foreach(var gain in item.Cue.WrathStatuses??[])expected[gain.Slot].Add(gain.Id);
        }
        Assert.That(f.Resolver.Items.Count(i=>i.Cue.ActionId==27530),Is.EqualTo(2));Assert.That(f.Resolver.Items.Count(i=>i.Cue.ActionId==29346),Is.EqualTo(1));
    }

    [Test]
    public void DeadDiveSourceCancelsItsRealPendingBarWithoutFallbackOrAffectingOtherOriginalSources()
    {
        using var f=new Fixture();f.Advance(52);var dive=f.Bodies.Single(a=>a.BNpcBaseId==0x3166);var native=f.Fake.BattleCharas.ActorAt(dive.Proxy!.Slot)!;Assert.That(native.IsCasting,Is.True);
        dive.ApplyDamage(dive.Health,9);f.Frame();Assert.That(native.IsCasting,Is.False);f.Advance(57);
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId==27531),Is.False);Assert.That(f.Resolver.Items,Has.Count.EqualTo(3));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void BoundariesCancelBarsTethersStatusesAndOldLandingCallbacks(string operation)
    {
        using var f=new Fixture();f.Advance(54);var old=f.Bodies;var native=old.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();var count=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true,wrathProfile:WrathProfile.PinnedFirstTrio),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<40;i++)f.Frame();Assert.That(old.All(a=>!a.IsActive),Is.True);Assert.That(native.All(a=>!a.IsCasting),Is.True);
        Assert.That(f.Game.World.Party.AllMembers().Any(a=>a.FindStatus(2833)!=null),Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(count).Any(p=>p.Effect.ActionId is 27530 or 27531 or 29346 or 27535),Is.False);
    }

    [Test]
    public void PacketArrivalAfterAllFirstAnchorsCannotReplayWarningsStatusesOrDamage()
    {
        using var f=new Fixture(.7f);f.Fake.BattleCharas.PacketSpawnFrames=(18,18);f.Advance(63);
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId is 27530 or 27531 or 29346 or 27535),Is.False);
        Assert.That(f.Snapshot.GetProperty("LightningAttempted").GetBoolean(),Is.True);Assert.That(f.Snapshot.GetProperty("LightningSubmitted").GetBoolean(),Is.False);
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Count(a=>a.GetProperty("UnreadyAtOriginalResolve").GetBoolean()),Is.EqualTo(4));
        Assert.That(f.Game.World.Party.AllMembers().Any(a=>a.FindStatus(2833)!=null),Is.False);
    }

    [Test]
    public void ActualControlSelectionRestartAndUnknownSelectionPreserveTheExplicitProfileWhileOldIdSelectsLegacy()
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);fake.BattleCharas.Player.ClassJob=28;
        var duty=new DsrControlDuty(game,()=>true,()=>true);ControlOutcome? outcome=null;void Frame()=>fake.Frame(.05f,game.Tick);
        duty.Enter(value=>outcome=value);Frame();duty.Start("P5Thordan:PinnedFirstTrio",19,value=>outcome=value);Frame();Assert.That(outcome?.Succeeded,Is.True);
        Assert.That(duty.CurrentPhaseId,Is.EqualTo("P5Thordan:PinnedFirstTrio"));Assert.That(((DsrScenario)game.ActiveScenario!).Encounter.WrathProfile,Is.EqualTo(WrathProfile.PinnedFirstTrio));
        duty.Start("P5Thordan:pinnedfirsttrio",20,value=>outcome=value);Assert.That(outcome?.Succeeded,Is.False);duty.Restart(21,value=>outcome=value);Frame();Assert.That(duty.CurrentPhaseId,Is.EqualTo("P5Thordan:PinnedFirstTrio"));
        duty.Jump("P5Thordan",22,value=>outcome=value);Frame();Assert.That(((DsrScenario)game.ActiveScenario!).Encounter.WrathProfile,Is.EqualTo(WrathProfile.LegacyPractice));duty.Restart(23,value=>outcome=value);Frame();Assert.That(duty.CurrentPhaseId,Is.EqualTo("P5Thordan"));
        Assert.That(DsrDuty.TryParsePreset("P5Thordan:PinnedFirstTrio",out _,out _),Is.False,"Old parser cannot silently discard the new profile");
        Assert.That(DsrDuty.FullDutyReady,Is.False);Assert.That(DsrDuty.Starts.Count(p=>p.Id=="P5Thordan"),Is.EqualTo(1));game.Leave();Frame();
    }

    [Test]
    public void LaterDeathGroupReusesItsOwnOriginalSourcesAndDoesNotGetClaimedByTheFirstDiveScene()
    {
        using var f=new Fixture();f.Advance(57);var initial=f.Packets.Single(p=>p.Effect.ActionId==27531);f.Advance(148);
        var dives=f.Packets.Where(p=>p.Effect.ActionId==27531).ToArray();Assert.That(dives,Has.Length.EqualTo(2));
        Assert.That(dives[0],Is.EqualTo(initial));Assert.That(dives[1].Effect.Position.Z,Is.EqualTo(70));
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().Count(),Is.EqualTo(4));
        Assert.That(f.Packets.Count(p=>p.Effect.ActionId==27540),Is.EqualTo(1));Assert.That(f.Packets.Count(p=>p.Effect.ActionId==27541),Is.EqualTo(1));
    }

    internal sealed record Prepared(Cue Cue,SimCharacter Source,uint[] HitIds,Dictionary<int,ushort[]> Statuses){internal int Releases;}
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<Prepared> Items=new();
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.Kind!="Resolve"||cue.At>60||cue.ActionId is not(27530 or 27531 or 29346))return;
            var snapshot=Enumerable.Range(0,8).ToDictionary(slot=>slot,slot=>Plugin.Game.World.Party.Get(slot)!.ActiveStatuses.Where(s=>s.StatusId is 2940 or 2941).Select(s=>s.StatusId).ToArray());
            var p=new Prepared(cue,context.Caster,context.Hits.Select(a=>a.EntityId).ToArray(),snapshot);Items.Add(p);context.RegisterExternalResponse(()=>{p.Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly Resolver Resolver=new();internal readonly DsrScenario Scenario;private readonly float dt;private readonly int before;
        internal SimEnemy[] Bodies=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&a.BNpcBaseId is 0x3166 or 0x315B or 0x3159 or 0x315A).ToArray();
        internal IReadOnlyList<(uint Source,ActionEffectData Effect)> Packets=>Fake.BattleCharas.ActionEffects.Skip(before).ToArray();
        internal JsonElement Snapshot{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P5FirstTrioSceneSnapshot));return d.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);Fake.BattleCharas.Player.ClassJob=28;
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P5Thordan,()=>true,Resolver,wrathProfile:WrathProfile.PinnedFirstTrio);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();Advance(46);before=Fake.BattleCharas.ActionEffects.Count;
        }
        internal void Frame(){foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}Fake.Frame(dt,Game.Tick);}
        internal void Advance(float time){var budget=(int)Math.Ceiling(Math.Max(0,time-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<time){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
