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
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrSanctityCometSceneTests
{
    [Test]
    public void AnUnrelatedPhaseCannotHaveItsSameNumberedCueClaimedByThisScene()
    {
        using var f=new Fixture();var scene=new DsrSanctityCometScene();var encounter=new DsrEncounter(19);encounter.SelectPhase(Phase.P3Nidhogg);
        Assert.That(scene.TryPrepare(new Cue{Kind="Resolve",ActionId=25577,AssociatedHazard=new Hazard{ActionId=25577}},
            encounter,f.Game.World,new EnemyAction(25577),[]),Is.False);
    }
    [TestCase(.05f,1)] [TestCase(.05f,3)] [TestCase(.7f,1)] [TestCase(.7f,3)]
    public void SixteenOriginalCometsReleaseOnceAfterActualPacketAndModelArrival(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(148);
        var cues=f.Scenario.Encounter.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==25577).ToArray();
        Assert.That(cues,Has.Length.EqualTo(16));Assert.That(f.Comets,Has.Length.EqualTo(16),JsonSerializer.Serialize(f.Scenario.SanctityCometSceneSnapshot));
        Assert.That(f.Resolver.Preparations,Has.Count.EqualTo(16));
        var rows=f.Rows;Assert.That(rows,Has.Length.EqualTo(16));
        foreach(var c in cues)
        {
            var prepared=f.Resolver.Preparations.Single(p=>ReferenceEquals(p.Cue,c));
            Assert.That(prepared.Hits.Select(h=>h.EntityId),Is.EquivalentTo(c.ResolvedHitSlots!.Select(i=>f.Game.World.Party.Get(i)!.EntityId)));
            var actor=f.Comets.Single(a=>a.Position.X==c.Position.X&&a.Position.Z==c.Position.Y&&prepared.Source==a);
            var packet=f.Fake.BattleCharas.ActionEffects.Single(e=>e.Source==actor.EntityId&&e.Effect.ActionId==25577);
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(prepared.Hits.Select(h=>h.EntityId)));
            Assert.That(packet.Effect.Position.X,Is.EqualTo(c.Position.X+100).Within(.001));
            Assert.That(packet.Effect.Position.Z,Is.EqualTo(c.Position.Y+100).Within(.001));
        }
        Assert.That(rows.Select(r=>r["actor"]).Distinct().Count(),Is.EqualTo(16));
        Assert.That(f.Resolver.Preparations.All(p=>p.Releases==1),Is.True);
        f.Advance(153);Assert.That(f.Comets,Is.Empty);
    }

    [Test]
    public void OriginalCuePreparesOnceAndWaitingForModelsDoesNotResampleHitsOrStatuses()
    {
        using var f=new Fixture();f.ModelsReady=false;f.Advance(134);
        var first=f.Resolver.Preparations.First();var frozenHits=first.Hits.Select(h=>h.EntityId).ToArray();
        Assert.That(f.Rows,Is.Empty);Assert.That(first.Releases,Is.Zero);
        foreach(var hit in first.Hits){hit.SetPosition(new Vector3(35,0,35));hit.AddStatus(1191,20);}
        f.Advance(136);Assert.That(first.Releases,Is.Zero);
        f.ModelsReady=true;f.Frame();f.Frame();
        Assert.That(first.Releases,Is.EqualTo(1));Assert.That(first.StatusesAtRelease,Is.True);
        Assert.That(f.Resolver.Preparations.Count(p=>ReferenceEquals(p.Cue,first.Cue)),Is.EqualTo(1));
        var packet=f.Fake.BattleCharas.ActionEffects.Single(e=>e.Source==first.Source.EntityId&&e.Effect.ActionId==25577);
        Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(frozenHits));
        var snapshot=f.SnapshotActors.Single(a=>a.GetProperty("EntityId").GetUInt32()==first.Source.EntityId);
        Assert.That(snapshot.GetProperty("NativePresentationDelay").GetSingle(),Is.GreaterThan(2));
    }

    [TestCase("source")] [TestCase("source-death")] [TestCase("recipient")] [TestCase("generation")]
    public void ReplacedSourceDeadOriginalRecipientAndChangedGenerationDiscardNeverEmittedResponse(string change)
    {
        using var f=new Fixture();f.ModelsReady=false;f.Advance(134);var first=f.Resolver.Preparations.First();var original=first.Source;
        if(change=="source")
        {
            original.Despawn();f.Game.World.SpawnEnemy(new(0x312F,Placement:new(new Vector3(30,0,30),0)));
        }
        else if(change=="source-death")original.ApplyDamage(original.Health,7,"owned original comet dies");
        else if(change=="recipient")((ISimPartyMember)first.Hits[0]).OnKilled(false);
        else f.Game.World.SetDamageContext("replacement-generation");
        f.ModelsReady=true;f.Frame();f.Frame();
        Assert.That(first.Releases,Is.Zero);
        Assert.That(f.Rows.Any(r=>r["actor"]==first.SourceId.ToString("X8")),Is.False);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void RunBoundaryDiscardsPendingPresentationWithoutLatePrepareOrRelease(string op)
    {
        using var f=new Fixture();f.ModelsReady=false;f.Advance(134);var old=f.Comets;var prepared=f.Resolver.Preparations.ToArray();
        if(op=="leave")f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(op=="jump"?DsrStart.P3Nidhogg:DsrStart.P2Thordan,()=>true,f.Resolver),new LocalPartyProvider(),null,0,19));
        f.ModelsReady=true;for(var i=0;i<10;i++)f.Frame();
        Assert.That(old.All(a=>!a.IsActive),Is.True);Assert.That(prepared.All(p=>p.Releases==0),Is.True);Assert.That(f.Rows,Is.Empty);
    }

    [TestCase(false)] [TestCase(true)]
    public void UnknownExternalSendIsNotRetriedWithDefaultPresentation(bool throws)
    {
        using var f=new Fixture();f.Resolver.Unknown=true;f.Resolver.Throws=throws;f.Advance(148);
        Assert.That(f.Resolver.Preparations,Has.Count.EqualTo(16));
        Assert.That(f.Resolver.Preparations.All(p=>p.Releases==1),Is.True);Assert.That(f.Rows,Is.Empty);
    }

    [Test]
    public void AnOriginalUnboundSourceIsNotPreparedAgainWhenItsModelArrives()
    {
        using var f=new Fixture(.7f,3);f.Resolver.RejectUnbound=true;f.Advance(148);
        Assert.That(f.Resolver.Preparations,Has.Count.EqualTo(16));Assert.That(f.Resolver.Rejected,Is.GreaterThan(0));
        Assert.That(f.Rows,Has.Length.EqualTo(16));Assert.That(f.Resolver.Preparations.Count(p=>p.Releases==0),Is.EqualTo(f.Resolver.Rejected));
    }

    [Test]
    public void TheAlreadyPreparedOwnerReleasesExactlyOnceWithoutDefaultSecondEmission()
    {
        using var f=new Fixture();f.Resolver.Owned=true;f.Advance(148);
        Assert.That(f.Rows,Has.Length.EqualTo(16));Assert.That(f.Resolver.Preparations.All(p=>p.Releases==1),Is.True);
    }

    internal sealed class Preparation(Cue cue,EnemyActionContext context)
    {
        internal Cue Cue=cue;internal SimCharacter Source=context.Caster;internal uint SourceId=context.Caster.EntityId;
        internal SimCharacter[] Hits=context.Hits.ToArray();internal int Releases;internal bool StatusesAtRelease;
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal List<Preparation> Preparations=[];internal bool Unknown,Throws,RejectUnbound,Owned;internal int Rejected;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=25577)return;
            Assert.That(context.Outcomes.All(o=>o.VisualHit&&o.Damage==null),Is.True);
            var p=new Preparation(cue,context);Preparations.Add(p);
            if(RejectUnbound&&context.Caster.Proxy is not{Exists:true}){Rejected++;return;}
            context.RegisterExternalResponse(()=>
            {
                p.Releases++;p.SourceId=p.Source.EntityId;p.StatusesAtRelease=p.Hits.All(h=>h.ActiveStatuses.Any(s=>s.StatusId==1191));
                if(Throws)throw new InvalidOperationException("Unknown original send outcome");
                if(Unknown)return EnemyActionResponseDisposition.Uncertain;
                if(!Owned)return EnemyActionResponseDisposition.Fallback;
                context.Caster.Casting.NativeActionEffect(25577,.6f,25577,0,ActionType.Action,0,position:context.Caster.Position,
                    animationTargetId:context.Caster.GameObjectId,targets:p.Hits.Select(h=>new ActionEffectTarget(h.GameObjectId,[ActionEffectEntry.ActionMarker(25577)])).ToArray());
                return EnemyActionResponseDisposition.Owned;
            });
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly Resolver Resolver=new();internal readonly DsrScenario Scenario;private readonly float dt;
        internal bool ModelsReady=true;
        internal SimEnemy[] Comets=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.BNpcBaseId==0x312F&&a.IsActive).ToArray();
        internal Dictionary<string,string>[] Rows=>Fake.Timeline.Rows.Where(r=>r["kind"]=="ability"&&r["id"]=="25577").ToArray();
        internal JsonElement[] SnapshotActors{get{using var d=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.SanctityCometSceneSnapshot));return d.RootElement.GetProperty("Actors").EnumerateArray().Select(a=>a.Clone()).ToArray();}}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P2Thordan,()=>true,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n)n.IsModelReady=a.BNpcBaseId!=0x233C&&(a.BNpcBaseId!=0x312F||ModelsReady);
            Fake.Frame(dt,Game.Tick);
        }
        internal void Advance(float t){var budget=(int)Math.Ceiling(Math.Max(0,t-Scenario.Encounter.Time)/dt)+100;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        public void Dispose()=>Game.Dispose();
    }
}
