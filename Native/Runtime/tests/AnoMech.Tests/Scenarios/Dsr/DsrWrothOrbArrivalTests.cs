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

public sealed class DsrWrothOrbArrivalTests
{
    [TestCase(.05f,1)] [TestCase(.7f,3)]
    public void ThreeWavesAreAlreadyVisibleDuringEarlyAkhMornBeforeTheirOriginalFiveSecondBars(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(84.9f);
        Assert.That(f.Orbs,Has.Length.EqualTo(3),"The first actual33B6 bodies must exist at original source-relative84.09, not wait until91.4.");
        Assert.That(f.Scenario.Encounter.Hazards.Any(h=>h.ActionId==26409),Is.False,"Early bodies cannot advance existing cross rules or hazards.");
        Assert.That(f.Orbs.All(a=>!a.Targetable&&!a.InEnemyList),Is.True);
        if(dt<.1f)
        {
            Assert.That(f.Orbs.All(a=>a.Proxy is{Exists:true,IsModelReady:true}),Is.True);
            var transport=new OwnedWorldCombatTransport(f.Game.World,Guid.NewGuid(),()=>0,()=>true,()=>true);
            foreach(var orb in f.Orbs)
            {Assert.That(transport.TryBind(orb,out var token),Is.True);Assert.That(transport.TryRead(token!,out var state,out _),Is.True);Assert.That(state!.Targetable,Is.False);}
        }
        Assert.That(f.Packets,Is.Empty);Assert.That(f.Scenario.Encounter.Actors.Any(a=>a.OID==0x33B6),Is.False);
        f.Advance(87);Assert.That(f.Orbs,Has.Length.EqualTo(6));f.Advance(90.6f);Assert.That(f.Orbs,Has.Length.EqualTo(9));
        Assert.That(f.Packets,Is.Empty);
    }

    [TestCase(.05f,1)] [TestCase(.7f,3)]
    public void NineOriginalBodiesOwnExactlyTheirOriginalBarsAndSingleCrossEffectsThenRetire(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(90.6f);var owners=f.Orbs;
        Assert.That(owners,Has.Length.EqualTo(9));
        f.Advance(93);Assert.That(f.Orbs.Count(a=>a.Proxy is{IsCasting:true,CastActionId:26409}),Is.EqualTo(3));
        var ids=owners.Select(a=>a.EntityId).ToArray();Assert.That(ids.All(id=>id!=0),Is.True);
        f.Advance(104);Assert.That(f.Packets,Has.Length.EqualTo(9));Assert.That(f.Packets.Select(p=>p.Source).Distinct().Count(),Is.EqualTo(9));
        Assert.That(f.Packets.Select(p=>p.Source),Is.EquivalentTo(ids));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(9));
        Assert.That(f.Resolver.Releases,Is.EqualTo(9));
        foreach(var quote in f.Resolver.Quotes)
        {
            var packet=f.Packets.Single(p=>p.Source==quote.Source);
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(quote.Targets));
            Assert.That(packet.Effect.Position.X,Is.EqualTo(quote.Position.X+100).Within(.001));
            Assert.That(packet.Effect.Position.Z,Is.EqualTo(quote.Position.Z+100).Within(.001));
        }
        Assert.That(owners.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==26409).GroupBy(c=>c.AssociatedHazard.Resolve).Select(g=>(g.Key,g.Count())),
            Is.EquivalentTo(new[]{(96.4f,3),(98.4f,3),(101.4f,3)}));
        Assert.That(f.Snapshot.GetProperty("Actors").EnumerateArray().All(o=>o.GetProperty("ReadyObserved").GetBoolean()&&o.GetProperty("CastSubmitted").GetBoolean()),Is.True);
    }

    [Test]
    public void OriginalOrbDeathCancelsItsPendingNativeCastAndCannotAllocateReplacement()
    {
        using var f=new Fixture();f.Advance(93);var row=f.Snapshot.GetProperty("Actors").EnumerateArray().First(r=>Math.Abs(r.GetProperty("Resolve").GetSingle()-96.4f)<.01f);
        var id=row.GetProperty("EntityId").GetUInt32();var actor=f.Orbs.Single(a=>a.EntityId==id);var native=f.Fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;
        Assert.That(native.IsCasting,Is.True);actor.ApplyDamage(actor.Health,9);f.Frame();Assert.That(native.IsCasting,Is.False);
        f.Advance(104);Assert.That(f.Packets,Has.Length.EqualTo(8));Assert.That(f.Packets.Any(p=>p.Source==id),Is.False);Assert.That(f.Resolver.Quotes.Any(q=>q.Source==id),Is.False);
    }

    [Test]
    public void ModelStreamingMustBeReadyBeforeOriginalCastAndMissedFirstWaveCannotReplay()
    {
        using var f=new Fixture();f.LoadModels=false;f.Advance(95);
        Assert.That(f.Orbs,Has.Length.EqualTo(9));Assert.That(f.Orbs.Any(a=>a.Proxy!.IsCasting),Is.False);Assert.That(f.Resolver.Quotes,Is.Empty);
        f.Advance(97);Assert.That(f.Packets,Is.Empty);Assert.That(f.Snapshot.GetProperty("Actors").EnumerateArray().Count(r=>r.GetProperty("MissedOriginalResolve").GetBoolean()),Is.EqualTo(3));
        f.LoadModels=true;f.Advance(104);Assert.That(f.Packets,Has.Length.EqualTo(6));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(6));
    }

    [Test]
    public void PendingFirstArrivalAfterOriginalDeadlinesNeverUsesFreshFallbackOrLateReplay()
    {
        using var f=new Fixture(.7f);f.Advance(83);f.Fake.BattleCharas.PacketSpawnFrames=(18,18);f.Advance(104);
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==26409),Is.EqualTo(9));
        Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
        Assert.That(f.Snapshot.GetProperty("Actors").EnumerateArray().All(r=>r.GetProperty("MissedOriginalResolve").GetBoolean()),Is.True);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase-state")]
    public void WarningsAndPendingNativeSourceActionsAreOwnedByOneRunAndOnePhase(string operation)
    {
        using var f=new Fixture();f.Advance(93);var owners=f.Orbs;var natives=owners.Select(a=>f.Fake.BattleCharas.ActorAt(a.Proxy!.Slot)!).ToArray();
        Assert.That(natives.Count(n=>n.IsCasting),Is.EqualTo(3));var before=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();
        else if(operation=="phase-state"){f.Scenario.Encounter.SelectPhase(Phase.P7DragonKing);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P7DragonKing:DsrStart.P6Dragons,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<90;i++)f.Frame();Assert.That(owners.All(a=>!a.IsActive),Is.True);Assert.That(natives.All(n=>!n.IsCasting),Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(before).Any(p=>p.Effect.ActionId==26409),Is.False);
    }

    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(uint Source,Vector3 Position,uint[] Targets)> Quotes=[];internal int Releases;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=26409)return;Quotes.Add((context.Caster.EntityId,context.Caster.Position,context.Hits.Select(a=>a.EntityId).ToArray()));
            context.RegisterExternalResponse(()=>{Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        private readonly float dt;internal bool LoadModels=true;internal readonly Resolver Resolver=new();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P6WrothOrbsSnapshot));return doc.RootElement.Clone();}}
        internal SimEnemy[] Orbs=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&a.BNpcBaseId==0x33B6).ToArray();
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==26409).ToArray();
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P6Dragons,()=>true,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Advance(float t){var budget=4000;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n)
            {n.IsModelReady=a.BNpcBaseId!=0x233C&&(a.BNpcBaseId!=0x33B6||LoadModels);n.HoldCastUntilResponse=true;}
            Fake.Frame(dt,Game.Tick);
        }
        public void Dispose()=>Game.Dispose();
    }
}
