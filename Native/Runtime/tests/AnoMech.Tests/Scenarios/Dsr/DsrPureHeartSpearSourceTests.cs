using System.Numerics;
using System.Text.Json;
using System.Reflection;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPureHeartSpearSourceTests
{
    [Test]
    public void DevelopmentPureHeartIncludesTheSevenOriginalSpearShockwaveReleases()
    {
        using var f=new Fixture();f.Advance(23);Assert.That(f.Packets,Has.Length.EqualTo(7));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(7));
    }
    [TestCase(.05f,12)] [TestCase(.7f,1)]
    public void TheSameOriginalSpearIsPreboundAndOwnsExactlySevenSelfReleasesWithoutWaitingForADrawModel(float dt,int pending)
    {
        using var f=new Fixture(dt,pending);f.Advance(14.1f);var source=f.Source;
        while(source.Proxy is not{Exists:true}&&f.Scenario.Encounter.Time<15.2f)f.Frame();
        var id=source.EntityId;
        Assert.That(source.Proxy is{Exists:true},Is.True);Assert.That(source.BNpcBaseId,Is.EqualTo(0x2E22));
        Assert.That(source.Proxy!.IsModelReady,Is.False);
        Assert.That(source.SpawnConfig.Targetable,Is.False);Assert.That(source.SpawnConfig.EnemyList,Is.EqualTo(EnemyListMode.Never));
        Assert.That(source.Position.X,Is.EqualTo(3));Assert.That(source.Position.Z,Is.Zero);
        Assert.That(f.Packets,Is.Empty);f.Advance(23);
        Assert.That(f.Packets,Has.Length.EqualTo(7));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(7));
        Assert.That(f.Resolver.Quotes.All(q=>q.Source==id&&q.Oid==0x2E22&&q.Bound),Is.True);
        foreach(var packet in f.Packets)Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(id));
        Assert.That(f.Resolver.Quotes.Select(q=>q.Resolve),Is.EqualTo(Enumerable.Range(0,7).Select(i=>f.Scenario.Encounter.PureHeartSpear!.FirstPulse+i*1.07f)));
        f.Advance(40);Assert.That(source.IsActive,Is.True);f.Frames(60);Assert.That(source.IsActive,Is.False);Assert.That(f.Packets,Has.Length.EqualTo(7));
    }
    [Test]
    public void CurrentClientCircleGeometryExcludesFarAndDeadPartyMembersAndFreezesEachPreparedHitset()
    {
        using var f=new Fixture();f.Advance(15.1f);
        var far=f.Game.World.Party.Get(0)!;var dead=f.Game.World.Party.Get(1)!;far.SetPosition(new Vector3(100,0,0));dead.Proxy!.ReceiveEffectResult(1,0,0);
        var excluded=new[]{far.EntityId,dead.EntityId};f.Advance(15.5f);var quote=f.Resolver.Quotes.Single();
        Assert.That(quote.Hits.Intersect(excluded),Is.Empty);Assert.That(quote.Hits.Length,Is.GreaterThan(0));
        Assert.That(f.Packets.Single().Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(quote.Hits));
        Assert.That(f.Snapshot.GetProperty("Radius").GetSingle(),Is.EqualTo(40));
    }
    [Test]
    public void PrepareMovingEveryoneCannotResnapshotTheCurrentActionAndEachLaterPulseUsesItsOwnOriginalFrame()
    {
        using var f=new Fixture();f.Advance(15.1f);
        f.Resolver.OnQuote=(_,_)=>{foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(100,0,0));};
        f.Advance(23);Assert.That(f.Packets,Has.Length.EqualTo(7));
        var first=f.Resolver.Quotes[0];Assert.That(first.Hits.Length,Is.GreaterThan(0));Assert.That(f.Resolver.Quotes[1].Hits,Is.Empty);
        for(var i=0;i<7;i++)Assert.That(f.Packets[i].Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(f.Resolver.Quotes[i].Hits));
    }
    [Test]
    public void MultipleOriginalPulsesCrossedInOneCoarseFrameDoNotReplayOrResnapshotAfterTheFirstPrepare()
    {
        using var f=new Fixture(2.5f,1);
        f.Resolver.OnQuote=(_,_)=>{foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(100,0,0));};
        f.Advance(23);Assert.That(f.Packets,Has.Length.EqualTo(7));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(7));
        Assert.That(f.Resolver.Quotes[0].Hits.Length,Is.GreaterThan(0));Assert.That(f.Resolver.Quotes[1].Hits,Is.EqualTo(f.Resolver.Quotes[0].Hits));
        for(var i=0;i<7;i++)Assert.That(f.Packets[i].Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(f.Resolver.Quotes[i].Hits));
        f.Frames(2);Assert.That(f.Packets,Has.Length.EqualTo(7));
    }
    [TestCase("dead")] [TestCase("unbound")] [TestCase("pending")]
    public void OriginalSourceFailureDoesNotCreateAFallbackOrReplayLater(string reason)
    {
        using var f=new Fixture();f.Advance(14.9f);var source=f.Source;
        if(reason=="dead")source.ApplyDamage(source.Health,1);else if(reason=="unbound")source.Despawn();
        else source.Cast(new EnemyAction(28206){Cast=new(){CastSecondsOverride=100}},source);
        f.Advance(23);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
        Assert.That(f.Snapshot.GetProperty("Deliveries").GetArrayLength(),Is.EqualTo(7));
        if(reason=="pending")Assert.That(source.Proxy!.IsCasting,Is.True);
        f.Advance(26);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
    }
    [Test]
    public void ASourceStillUnboundAtAllSevenOriginalCuesCannotBePreparedAfterItsDelayedBirthCompletes()
    {
        using var f=new Fixture(.7f,18);f.Advance(23);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
        var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(rows,Has.Length.EqualTo(7));
        Assert.That(rows.All(r=>r.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.True);
        f.Advance(34);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
    }
    [Test]
    public void PartialUncertainSubmissionDoesNotReplayTheFirstPulseOrBlockTheOtherSix()
    {
        using var f=new Fixture();f.Resolver.OnQuote=(_,_)=>f.Resolver.Response=f.Resolver.Quotes.Count==1?EnemyActionResponseDisposition.Uncertain:EnemyActionResponseDisposition.Fallback;
        f.Advance(23);Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(7));Assert.That(f.Packets,Has.Length.EqualTo(6));
        f.Advance(26);Assert.That(f.Packets,Has.Length.EqualTo(6));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(7));
    }
    [Test]
    public void UnsupportedCurrentSheetGeometryRecordsSevenMissesInsteadOfSendingAllPartyHits()
    {
        using var f=new Fixture();f.Advance(14.9f);var original=Natives.Data;
        var proxy=DispatchProxy.Create<IGameData,GeometryProxy>();((GeometryProxy)(object)proxy).Inner=original;Natives.Data=proxy;
        try
        {
            f.Advance(23);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
            var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(rows,Has.Length.EqualTo(7));
            Assert.That(rows.All(r=>r.GetProperty("GeometryUnavailable").GetBoolean()),Is.True);
            Assert.That(f.Scenario.Encounter.Cues.Where(c=>c.ActionId==25315).All(c=>c.ResolvedHitSlots.Length==0),Is.True);
        }
        finally{Natives.Data=original;}
    }
    public class GeometryProxy:DispatchProxy
    {
        internal IGameData Inner=null!;
        protected override object? Invoke(MethodInfo? targetMethod,object?[]? args)
        {
            if(targetMethod!.Name==nameof(IGameData.Action)&&args is[uint id]&&id==25315)
                return Inner.Action(25315)! with{CastType=CastType.Rectangle};
            return targetMethod.Invoke(Inner,args);
        }
    }
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase")] [TestCase("legacyroute")]
    public void EveryBoundaryCleansTheOwnedSourceAndAnyLiveBarBeforeNativeTermination(string boundary)
    {
        using var f=new Fixture();f.Advance(14.9f);var source=f.Source;var proxy=source.Proxy!;
        source.Cast(new EnemyAction(28206){Cast=new(){CastSecondsOverride=100}},source);Assert.That(proxy.IsCasting,Is.True);
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="phase"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Eyes);f.Scenario.Encounter.SetPaused(false);}
        else if(boundary=="legacyroute"){var duty=new DsrControlDuty(f.Game,()=>true,()=>true);duty.Jump("P1PureHeart",19,_=>{});}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P4Eyes:DsrStart.P1PureHeart,()=>true,profileSet:DsrProfileSet.PinnedDevelopment),new LocalPartyProvider(),null,0,19));
        f.Frames(10);Assert.That(source.IsActive,Is.False);Assert.That(proxy.IsCasting,Is.False);Assert.That(f.Packets,Is.Empty);
        if(boundary=="legacyroute")
        {
            var current=(DsrScenario)f.Game.ActiveScenario!;Assert.That(current.Encounter.SourcePureHeart,Is.False);
            while(current.Encounter.Time<23)f.Frame();Assert.That(f.Packets,Is.Empty);
        }
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,float Resolve,uint Source,uint Oid,bool Bound,Vector3 Position,uint[] Hits)> Quotes=[];
        internal Action<Cue,EnemyActionContext>? OnQuote;internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId is not(25315))return;
            Quotes.Add((cue.ActionId,cue.ReleaseAt,context.Caster.EntityId,((SimEnemy)context.Caster).BNpcBaseId,
                context.Caster.Proxy is{Exists:true},context.Caster.Position,context.Hits.Select(t=>t.EntityId).ToArray()));
            OnQuote?.Invoke(cue,context);context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();internal bool Protected=true;private readonly float dt;
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==25315).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.PureHeartSpearSceneSnapshot));return doc.RootElement.Clone();}}
        internal SimEnemy Source=>Game.World.Children.OfType<SimEnemy>().Single(s=>s.IsActive&&s.BNpcBaseId==0x2E22);
        internal Fixture(float dt=.05f,int pending=12)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Fake.Frame(.05f,Game.Tick);Scenario=new(DsrStart.P1PureHeart,()=>Protected,Resolver,profileSet:DsrProfileSet.PinnedDevelopment);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Advance(float t){var budget=10000;while(Scenario.Encounter.Time<t&&Scenario.Encounter.Phase==AnoMech.Scenarios.Dsr.Rules.Phase.P1PureHeart&&!Scenario.Encounter.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frames(int n){for(var i=0;i<n;i++)Frame();}
        internal void Frame(){Fake.Frame(dt,Game.Tick);}
        public void Dispose()=>Game.Dispose();
    }
}

