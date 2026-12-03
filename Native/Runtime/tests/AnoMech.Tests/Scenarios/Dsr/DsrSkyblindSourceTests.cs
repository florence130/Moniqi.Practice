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

public sealed class DsrSkyblindSourceTests
{
    [TestCase(.05f,12)] [TestCase(.7f,1)] [TestCase(2.5f,1)]
    public void TrueOwnedFiveSecondTokenExpiresBeforeTheMovingGroundSnapshotBarAndSingleOriginalRelease(float dt,int pending)
    {
        using var f=new Fixture(dt,pending);f.Advance(20);var marks=f.E.SourceSkyblindMarks.Where(m=>m.AppliedAt<20).ToArray();
        Assert.That(marks,Has.Length.EqualTo(2));
        Assert.That(f.E.Cues.Where(c=>c.Kind=="Resolve"&&c.ActionId==25369).All(c=>c.SourceActorOID==0x233C&&!c.MissingSourceActor),Is.True);
        foreach(var m in marks)
        {
            var token=f.Member(m.Slot).ActiveStatuses.Single(s=>s.StatusId==2661);
            Assert.That(token.SourceObject.ObjectId,Is.Not.Zero);Assert.That(token.RemainingTime,Is.InRange(0,5));
            Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(s=>s.EntityId==token.SourceObject.ObjectId&&s.BNpcBaseId==0x233C&&s.Proxy is{Exists:true}),Is.True);
            Assert.That(m.Puddle,Is.Null);
        }
        f.Member(0).SetPosition(new Vector3(-13,0,8));f.Member(1).SetPosition(new Vector3(-13,0,-8));
        f.Advance(25.5f);
        foreach(var m in marks)
        {
            Assert.That(m.Puddle,Is.Not.Null);Assert.That(m.Puddle!.Origin,Is.EqualTo(new Vec2(-13,m.Slot==0?8:-8)));
        }
        f.Advance(28);Assert.That(f.Packets(25370),Has.Length.EqualTo(2));
        Assert.That(f.Resolver.Quotes.Count(q=>q.Action==25370),Is.EqualTo(2));
        Assert.That(f.Snapshot.GetProperty("Marks").EnumerateArray().Where(r=>r.GetProperty("AppliedAt").GetSingle()<20).All(r=>r.GetProperty("BarSubmitted").GetBoolean()),Is.True);
        foreach(var row in f.Snapshot.GetProperty("Marks").EnumerateArray().Where(r=>r.GetProperty("AppliedAt").GetSingle()<20))
        {
            var at=row.GetProperty("BarSubmittedAt").GetSingle();var drop=row.GetProperty("DropAt").GetSingle();
            Assert.That(row.GetProperty("BarSubmissionDelay").GetSingle(),Is.EqualTo(at-drop).Within(.0001));
            Assert.That(at,Is.GreaterThanOrEqualTo(drop));
        }
        f.Advance(29);Assert.That(f.Packets(25370),Has.Length.EqualTo(2));
    }
    [TestCase("removed")] [TestCase("dead")] [TestCase("refresh")]
    public void RemovedDeadOrRevisedExactStatusCannotTriggerAnExpiryPuddle(string reason)
    {
        using var f=new Fixture();f.Advance(20);var marks=f.E.SourceSkyblindMarks.ToArray();
        foreach(var m in marks)
        {
            var member=f.Member(m.Slot);var token=member.ActiveStatuses.Single(s=>s.StatusId==2661);
            if(reason=="removed")token.Despawn();
            else if(reason=="dead")member.Proxy!.ReceiveEffectResult(1,0,0);
            else token.Reapply(30,0);
        }
        f.Advance(28);Assert.That(marks.All(m=>m.Cancelled&&m.Puddle==null),Is.True);Assert.That(f.Packets(25370),Is.Empty);
    }
    [Test]
    public void DuplicateRemoveAndForeignSameIdStatusCannotAdoptTheOriginalExactToken()
    {
        using var f=new Fixture();f.Advance(20);var mark=f.E.SourceSkyblindMarks[0];var member=f.Member(mark.Slot);
        var token=member.ActiveStatuses.Single(s=>s.StatusId==2661);token.Despawn();token.Despawn();
        var replacement=member.AddStatus(2661,30)!;f.Advance(28);
        Assert.That(mark.Cancelled,Is.True);Assert.That(mark.Puddle,Is.Null);Assert.That(replacement.IsActive,Is.True);
    }
    [Test]
    public void ARevisedOwnedTokenIsCancelledAndCleanedRatherThanLeavingAGhostStatusOnADirectPhaseChange()
    {
        using var f=new Fixture();f.Advance(20);var mark=f.E.SourceSkyblindMarks[0];var token=f.Member(mark.Slot).ActiveStatuses.Single(s=>s.StatusId==2661);
        token.Reapply(30,0);f.Frame();Assert.That(mark.Cancelled,Is.True);Assert.That(token.IsActive,Is.False);
        f.E.SelectPhase(Phase.P4Eyes);f.E.SetPaused(false);f.Frame();Assert.That(token.IsActive,Is.False);
    }
    [Test]
    public void DeathAfterTheGroundWasPlacedDoesNotEraseTheExistingPuddleOrChangeItsFrozenPosition()
    {
        using var f=new Fixture();f.Advance(25.5f);var mark=f.E.SourceSkyblindMarks.First(m=>m.AppliedAt<20);var h=mark.Puddle!;
        var point=h.Origin;f.Member(mark.Slot).Proxy!.ReceiveEffectResult(1,0,0);
        f.Advance(28);Assert.That(mark.Cancelled,Is.False);Assert.That(h.Resolved,Is.True);Assert.That(h.Origin,Is.EqualTo(point));
        Assert.That(f.Packets(25370),Has.Length.EqualTo(2));
    }
    [TestCase("leave")] [TestCase("jump")] [TestCase("restart")] [TestCase("directphase")]
    public void ExplicitBoundariesCleanExactStatusesHelpersAndLiveNativeBarsWithoutLossTriggeredDrops(string boundary)
    {
        using var f=new Fixture();f.Advance(25.5f);var old=f.Game.World.Children.OfType<SimEnemy>().Where(s=>s.BNpcBaseId==0x233C).ToArray();
        var tokens=f.Game.World.Party.AllMembers().SelectMany(m=>m.ActiveStatuses).Where(s=>s.StatusId==2661).ToArray();
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="directphase"){f.E.SelectPhase(Phase.P4Eyes);f.E.SetPaused(false);f.Frame();}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P4Eyes:DsrStart.P1PureHeart,()=>true,profileSet:DsrProfileSet.PinnedDevelopment),new LocalPartyProvider(),null,0,19));
        for(int i=0;i<5;i++)f.Frame();
        Assert.That(old.All(s=>!s.IsActive),Is.True,string.Join(",",old.Where(s=>s.IsActive).Select(s=>s.EntityId)));Assert.That(tokens.All(t=>!t.IsActive),Is.True);
        Assert.That(old.All(s=>s.Proxy is not{IsCasting:true}),Is.True);Assert.That(f.Packets(25370),Is.Empty);
    }
    [Test]
    public void UnboundOriginalWingDoesNotApplyAStatusOrGenerateALaterFallback()
    {
        using var f=new Fixture();f.Advance(19.1f);
        foreach(var source in f.Game.World.Children.OfType<SimEnemy>().Where(s=>s.BNpcBaseId==0x233C).ToArray())source.Despawn();
        f.Advance(28);
        Assert.That(f.E.SourceSkyblindMarks.Count(m=>m.AppliedAt<20),Is.EqualTo(2));
        Assert.That(f.Game.World.Party.AllMembers().SelectMany(p=>p.ActiveStatuses).Any(s=>s.StatusId==2661),Is.False);
        Assert.That(f.E.SourceSkyblindMarks.Where(m=>m.AppliedAt<20).All(m=>m.Cancelled),Is.True);
        Assert.That(f.Packets(25370),Is.Empty);
    }
    [Test]
    public void OneDeadOriginalWingCannotBorrowTheOtherOwnerButTheOtherIndependentHitStillCompletes()
    {
        using var f=new Fixture();f.Advance(19.1f);var helper=f.Game.World.Children.OfType<SimEnemy>().First(s=>s.IsActive&&s.BNpcBaseId==0x233C);
        helper.ApplyDamage(helper.Health,1);f.Advance(20);
        Assert.That(f.Packets(25369),Has.Length.EqualTo(1));Assert.That(f.E.SourceSkyblindMarks.Count(m=>m.AppliedAt<20&&m.Cancelled),Is.EqualTo(1));
        Assert.That(f.Game.World.Party.AllMembers().SelectMany(m=>m.ActiveStatuses).Count(s=>s.StatusId==2661),Is.EqualTo(1));
        f.Advance(28);Assert.That(f.Packets(25370),Has.Length.EqualTo(1));
    }
    [Test]
    public void UncertainNativeResponseAndIndependentOriginalHitStatusAreNotMisreportedAsOneAcknowledgement()
    {
        using var f=new Fixture();f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(20);
        Assert.That(f.Packets(25369),Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==25369),Is.EqualTo(2));
        Assert.That(f.Member(0).ActiveStatuses.Any(s=>s.StatusId==2661),Is.True);
        f.Advance(28);Assert.That(f.Packets(25370),Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==25370),Is.EqualTo(2));
        f.Advance(29);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==25370),Is.EqualTo(2));
    }
    [Test]
    public void AllFourPairsKeepTheLastTwoGroundHitsInTheOriginalPhaseUntilTheSourceMapHandoff()
    {
        using var f=new Fixture();
        for(int wave=1;wave<4;wave++)
        {
            f.Advance(20+5*(wave-1));
            foreach(var member in f.Game.World.Party.AllMembers())member.SetPosition(new Vector3(30,0,30));
            f.Member(wave*2).SetPosition(new Vector3(-9,0,4));f.Member(wave*2+1).SetPosition(new Vector3(-9,0,-4));
        }
        f.Advance(41.7f);var tail=f.E.SourceSkyblindMarks.Where(m=>m.AppliedAt>34).ToArray();
        Assert.That(f.E.Phase,Is.EqualTo(Phase.P1PureHeart));Assert.That(tail,Has.Length.EqualTo(2));
        Assert.That(tail.All(m=>m.Puddle is{Resolved:false}),Is.True);
        f.Advance(42.6f);Assert.That(tail.All(m=>m.Puddle is{Resolved:true}),Is.True);
        Assert.That(f.Packets(25369),Has.Length.EqualTo(8));Assert.That(f.Packets(25370),Has.Length.EqualTo(8));
        Assert.That(f.Resolver.Quotes.Where(q=>q.Action==25370).Select(q=>q.Owner).Distinct().Count(),Is.EqualTo(8));
        f.Advance(43);Assert.That(f.E.Phase,Is.EqualTo(Phase.P2Thordan));
        Assert.That(f.Game.World.Party.AllMembers().SelectMany(m=>m.ActiveStatuses).Any(s=>s.StatusId==2661),Is.False);
    }
    [Test]
    public void SameFrameTwoGroundHitsFreezeBeforeAnIncomingPrepareMovesEveryone()
    {
        using var f=new Fixture();f.Advance(25.5f);
        f.Resolver.OnQuote=(cue,_)=>{if(cue.ActionId==25370)foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(100,0,100));};
        f.Advance(28);var q=f.Resolver.Quotes.Where(q=>q.Action==25370).ToArray();Assert.That(q,Has.Length.EqualTo(2));
        Assert.That(q.All(r=>r.Hits.Length>0),Is.True);
        Assert.That(f.Packets(25370).Select(p=>p.Effect.Targets!.Select(t=>t.Id.ObjectId).ToArray()),Is.EqualTo(q.Select(r=>r.Hits)));
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,uint Source,uint[] Hits,SimCharacter Owner)> Quotes=[];
        internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        internal Action<Cue,EnemyActionContext>? OnQuote;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId is not(25369 or 25370))return;
            Quotes.Add((cue.ActionId,context.Caster.EntityId,context.Hits.Select(h=>h.EntityId).ToArray(),context.Caster));OnQuote?.Invoke(cue,context);context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();private readonly float dt;
        internal DsrEncounter E=>Scenario.Encounter;
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.SkyblindSceneSnapshot));return doc.RootElement.Clone();}}
        internal (uint Source,ActionEffectData Effect)[] Packets(uint action)=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==action).ToArray();
        internal SimCharacter Member(int slot)=>Game.World.Party.Get(slot)!;
        internal Fixture(float dt=.05f,int pending=12)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Fake.Frame(.05f,Game.Tick);Scenario=new(DsrStart.P1PureHeart,()=>true,Resolver,profileSet:DsrProfileSet.PinnedDevelopment);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
            foreach(var member in Game.World.Party.AllMembers())member.SetPosition(new Vector3(30,0,30));
            Member(0).SetPosition(new Vector3(-9,0,4));Member(1).SetPosition(new Vector3(-9,0,-4));
        }
        internal void Advance(float t){var budget=10000;while(E.Time<t&&E.Phase==Phase.P1PureHeart&&!E.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frame()=>Fake.Frame(dt,Game.Tick);
        public void Dispose()=>Game.Dispose();
    }
}
