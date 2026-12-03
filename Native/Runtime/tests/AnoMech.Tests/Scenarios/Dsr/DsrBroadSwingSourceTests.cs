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
public sealed class DsrBroadSwingSourceTests
{
    [TestCase(.05f,12)] [TestCase(.7f,1)] [TestCase(2.5f,1)]
    public void TwoOriginalThreeSecondSelfBarsAndSixPreboundMeshlessSlashesUseIndependentFrozenOwnersOnce(float dt,int pending)
    {
        using var f=new Fixture(dt,pending);f.Prepare();f.Advance(176);
        Assert.That(f.Boss.Casting.ActionId,Is.AnyOf(25536u,25537u));Assert.That(f.Boss.Casting.Total,Is.EqualTo(3));
        Assert.That(Natives.Data.Action(25538)!.CastType,Is.EqualTo(CastType.Cone));Assert.That(Natives.Data.Action(25538)!.EffectRange,Is.EqualTo(40));
        Assert.That(f.Helpers,Has.Length.EqualTo(3));Assert.That(f.Helpers.All(h=>!h.Targetable),Is.True);
        f.Advance(190);var quotes=f.Resolver.Quotes.Where(q=>q.Action==25538).ToArray();Assert.That(quotes,Has.Length.EqualTo(6));
        Assert.That(quotes.All(q=>q.Bound&&q.Oid==0x233C),Is.True);Assert.That(quotes.Select(q=>q.Source).Distinct().Count(),Is.EqualTo(6));
        Assert.That(f.Slashes,Has.Length.EqualTo(6));Assert.That(f.Helpers.All(h=>h.Proxy is{Exists:true,IsModelReady:false}),Is.True);
        foreach(var packet in f.Slashes)
        {
            var q=quotes.Single(q=>q.Source==packet.Source);Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(q.Hits));
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
            var face=f.Snapshot.GetProperty("Sources").EnumerateArray().Single(r=>r.GetProperty("EntityId").GetUInt32()==packet.Source).GetProperty("Facing").GetSingle();
            Assert.That(MathF.Sin(packet.Effect.Rotation),Is.EqualTo(MathF.Sin(face)).Within(.001));Assert.That(MathF.Cos(packet.Effect.Rotation),Is.EqualTo(MathF.Cos(face)).Within(.001));
        }
        var body=f.Packets.Where(p=>p.Effect.ActionId is 25536 or 25537).ToArray();Assert.That(body,Has.Length.EqualTo(2));
        Assert.That(body.All(p=>p.Source==f.Boss.EntityId&&p.Effect.AnimationTarget!.Value.ObjectId==f.Boss.EntityId),Is.True);
        f.Advance(190.8f);Assert.That(f.Slashes,Has.Length.EqualTo(6));
    }
    [Test]
    public void AdjacentSlashesIndependentlyFreezeRealPositionsAndAnIncomingCallbackCannotResampleThePreparedHits()
    {
        using var f=new Fixture();f.Prepare();f.Advance(175);var plan=f.E.SourceBroadSwings.Single();
        for(int i=0;i<3;i++)
        {
            foreach(var m in f.Game.World.Party.AllMembers())m.SetPosition(new Vector3(100,0,100));
            var p=plan.Origin+Vec2.Direction(plan.Slashes[i].Facing)*10;f.Game.World.Party.Get(i)!.SetPosition(new Vector3(p.X,0,p.Y));
            f.Resolver.OnQuote=()=>{foreach(var m in f.Game.World.Party.AllMembers())m.SetPosition(new Vector3(100,0,100));};
            f.Advance(plan.Slashes[i].Resolve+.1f);
        }
        var rows=f.Resolver.Quotes.Where(q=>q.Action==25538).ToArray();Assert.That(rows,Has.Length.EqualTo(3));
        Assert.That(rows.Select(q=>q.Hits.Single()),Is.EqualTo(Enumerable.Range(0,3).Select(i=>f.Game.World.Party.Get(i)!.EntityId)));
        Assert.That(f.Slashes.Select(p=>p.Effect.Targets!.Single().Id.ObjectId),Is.EqualTo(rows.Select(q=>q.Hits.Single())));
    }
    [Test]
    public void OneDeadSlashCannotBorrowAnotherSourceOrReplayWhileTheOtherTwoStillResolve()
    {
        using var f=new Fixture();f.Prepare();f.Advance(175);var dead=f.Helpers.First();var id=dead.EntityId;dead.ApplyDamage(dead.Health,1);f.Advance(181);
        Assert.That(f.Slashes,Has.Length.EqualTo(2));Assert.That(f.Slashes.Any(p=>p.Source==id),Is.False);
        f.Advance(181.5f);Assert.That(f.Slashes,Has.Length.EqualTo(2));
    }
    [Test]
    public void PendingHelpersAtAllThreeOriginalCuesStayMissedAfterBindingRatherThanBeingReplayed()
    {
        using var f=new Fixture();f.Prepare();f.Fake.BattleCharas.PacketSpawnFrames=(200,200);f.Advance(181);Assert.That(f.Slashes,Is.Empty);
        var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().Where(r=>r.GetProperty("ActionId").GetInt32()==25538).ToArray();
        Assert.That(rows,Has.Length.EqualTo(3));Assert.That(rows.All(r=>r.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.True);
        f.Advance(182.5f);Assert.That(f.Slashes,Is.Empty);
    }
    [Test]
    public void BodyMeshReadinessAndMeshlessHelperBindingAreDifferentContractsWithoutScreenVisibilityGate()
    {
        using var f=new Fixture();f.Prepare(false);f.Advance(181);
        Assert.That(f.Packets.Any(p=>p.Effect.ActionId is 25536 or 25537),Is.False);Assert.That(f.Slashes,Has.Length.EqualTo(3));
        var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();
        Assert.That(rows.Where(r=>r.GetProperty("ActionId").GetInt32()==25538).All(r=>!r.GetProperty("HelperModelReady").GetBoolean()),Is.True);
        f.Fake.BattleCharas.Find(f.Boss.EntityId)!.IsModelReady=true;f.Advance(182);Assert.That(f.Packets.Any(p=>p.Effect.ActionId is 25536 or 25537),Is.False);
    }
    [Test]
    public void UncertainResponseIsNotAcknowledgedOrReplayed()
    {
        using var f=new Fixture();f.Prepare();f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(181);
        Assert.That(f.Slashes,Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==25538),Is.EqualTo(3));f.Advance(182);Assert.That(f.Slashes,Is.Empty);
    }
    [TestCase("leave")] [TestCase("restart")] [TestCase("jump")] [TestCase("phase")]
    public void LifecycleBoundariesCancelTheOriginalBodyBarAndAllReservedHelpersWithoutLateRelease(string boundary)
    {
        using var f=new Fixture();f.Prepare();f.Advance(175);var body=f.Boss;var proxy=body.Proxy!;var helpers=f.Helpers;
        Assert.That(proxy.IsCasting,Is.True);Assert.That(helpers,Has.Length.EqualTo(3));
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="phase"){f.E.SelectPhase(Phase.P3Nidhogg);f.E.SetPaused(false);f.Frame();}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P3Nidhogg:DsrStart.P2Thordan,()=>true,profileSet:DsrProfileSet.PinnedDevelopment),new LocalPartyProvider(),null,0,19));
        f.Frame();Assert.That(proxy.IsCasting,Is.False);Assert.That(helpers.All(h=>!h.IsActive),Is.True);Assert.That(f.Slashes,Is.Empty);
    }
    [Test]
    public void DeadOriginalBossCancelsItsNativeBarAndCannotLetTheReservedHelpersKeepReleasing()
    {
        using var f=new Fixture();f.Prepare();f.Advance(175);var boss=f.Boss;var proxy=boss.Proxy!;
        boss.ApplyDamage(boss.Health,1);f.Frame();Assert.That(proxy.IsCasting,Is.False);f.Advance(181);
        Assert.That(f.Slashes,Is.Empty);Assert.That(f.Resolver.Quotes.Where(q=>q.Action==25538),Is.Empty);
    }
    [Test]
    public void PartialUncertainDeliveryDoesNotReplayTheFirstOrSuppressTheOtherTwoIndependentSlashes()
    {
        using var f=new Fixture();f.Prepare();f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;
        f.Resolver.OnQuote=()=>{if(f.Resolver.Quotes.Count>1)f.Resolver.Response=EnemyActionResponseDisposition.Fallback;};
        f.Advance(181);Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(3));Assert.That(f.Slashes,Has.Length.EqualTo(2));
        f.Advance(182);Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(3));Assert.That(f.Slashes,Has.Length.EqualTo(2));
    }
    [Test]
    public void StrictFirstSlashFailureStillSubmitsItsFrozenNativeActionBeforeTheExistingPauseAndDoesNotReplay()
    {
        using var f=new Fixture();f.Prepare();f.Advance(177.8f);var h=f.E.SourceBroadSwings.Single().Slashes[0];
        var point=h.Origin+Vec2.Direction(h.Facing)*8;f.Game.World.Party.Get(0)!.SetPosition(new Vector3(point.X,0,point.Y));
        f.Protected=false;f.Advance(178.1f);Assert.That(f.E.Failed,Is.True);Assert.That(f.E.Paused,Is.True);
        Assert.That(f.Slashes,Has.Length.EqualTo(1));Assert.That(f.Resolver.Quotes.Count(q=>q.Action==25538),Is.EqualTo(1));
        f.Frame();Assert.That(f.Slashes,Has.Length.EqualTo(1));
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,uint Source,uint Oid,bool Bound,uint[] Hits)> Quotes=[];
        internal Action? OnQuote;internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=25538)return;
            Quotes.Add((cue.ActionId,context.Caster.EntityId,((SimEnemy)context.Caster).BNpcBaseId,context.Caster.Proxy is{Exists:true},context.Hits.Select(h=>h.EntityId).ToArray()));
            OnQuote?.Invoke();context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly Resolver Resolver=new();internal readonly DsrScenario Scenario;internal bool Protected=true;private readonly float dt;
        internal DsrEncounter E=>Scenario.Encounter;internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(s=>s.IsActive&&s.BNpcBaseId==0x313C);
        internal SimEnemy[] Helpers=>Game.World.Children.OfType<SimEnemy>().Where(s=>s.IsActive&&s.BNpcBaseId==0x233C&&Snapshot.GetProperty("Sources").EnumerateArray().Any(row=>row.GetProperty("EntityId").GetUInt32()!=0&&row.GetProperty("EntityId").GetUInt32()==s.EntityId)).ToArray();
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.ToArray();internal (uint Source,ActionEffectData Effect)[] Slashes=>Packets.Where(p=>p.Effect.ActionId==25538).ToArray();
        internal JsonElement Snapshot{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.BroadSwingSceneSnapshot));return d.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int pending=12)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Fake.Frame(.05f,Game.Tick);
            Scenario=new(DsrStart.P2Thordan,()=>Protected,Resolver,profileSet:DsrProfileSet.PinnedDevelopment);Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Prepare(bool modelReady=true){Advance(170);Fake.BattleCharas.Find(Boss.EntityId)!.IsModelReady=modelReady;Advance(173.8f);}
        internal void Advance(float at){int budget=10000;while(E.Time<at&&!E.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frame()=>Fake.Frame(dt,Game.Tick);
        public void Dispose()=>Game.Dispose();
    }
}
