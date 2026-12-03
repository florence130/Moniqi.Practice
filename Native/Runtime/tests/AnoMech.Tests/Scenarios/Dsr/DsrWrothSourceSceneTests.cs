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

public sealed class DsrWrothSourceSceneTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void SixOriginalMeshlessSourcesArePreboundBeforeTheOriginalResolveAndEachReleasesOnce(float dt)
    {
        using var f=new Fixture(dt);f.Advance(102);var sources=f.Sources;
        Assert.That(sources,Has.Length.EqualTo(6));Assert.That(sources.All(s=>s.BNpcBaseId==0x233C&&s.Proxy is{Exists:true,IsModelReady:false}),Is.True);
        Assert.That(sources.All(s=>!s.SpawnConfig.Targetable&&s.SpawnConfig.EnemyList==EnemyListMode.Never&&s.SpawnConfig.Visibility==SpawnVisibility.InvisibleHelper),Is.True);
        f.Advance(107.2f);Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(6));Assert.That(f.Packets,Has.Length.EqualTo(6));
        Assert.That(f.Resolver.Quotes.All(q=>q.Bound&&q.Oid==0x233C),Is.True);
        Assert.That(f.Resolver.Quotes.Select(q=>q.Source).Distinct().Count(),Is.EqualTo(6));
        foreach(var packet in f.Packets)
        {
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(f.Resolver.Quotes.Single(q=>q.Source==packet.Source).Hits));
        }
        f.Advance(118);Assert.That(sources.All(s=>!s.IsActive),Is.True);Assert.That(f.Packets,Has.Length.EqualTo(6));
    }
    [Test]
    public void MovingRecipientsDuringPrepareCannotResnapshotAnyOfTheSixOriginalRuleHitsets()
    {
        using var f=new Fixture();f.Advance(106.5f);
        var e=f.Scenario.Encounter;DsrWrothSourceRulesTests.Place(e,true);
        foreach(var member in f.Game.World.Party.AllMembers())
        {var slot=f.Game.World.Party.AllMembers().ToArray().ToList().IndexOf(member);member.SetPosition(new Vector3(e.Party[slot].Position.X,0,e.Party[slot].Position.Y));}
        f.Resolver.OnQuote=(_,_)=>{foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(20,0,20));};
        f.Advance(107.2f);Assert.That(f.Packets,Has.Length.EqualTo(6));
        foreach(var q in f.Resolver.Quotes)Assert.That(f.Packets.Single(p=>p.Source==q.Source).Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(q.Hits));
        Assert.That(f.Resolver.Quotes.Sum(q=>q.Hits.Length),Is.GreaterThan(0));
    }
    [Test]
    public void StrictFailureCannotPauseAwayAnyOfTheSixFrozenOriginalReleases()
    {
        using var f=new Fixture();f.Advance(106.5f);foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(12,0,0));
        f.Protected=false;f.Game.GodMode=false;f.Advance(107.3f);
        Assert.That(f.Scenario.Encounter.Failed,Is.True);Assert.That(f.Packets,Has.Length.EqualTo(6));f.Frames(20);Assert.That(f.Packets,Has.Length.EqualTo(6));
    }
    [TestCase("dead")] [TestCase("unbound")] [TestCase("pending")]
    public void OneUnavailableOriginalSourceDoesNotSuppressOtherFiveOrGetAReplacementReplay(string reason)
    {
        using var f=new Fixture();f.Advance(104);var source=f.Sources[0];var id=source.EntityId;
        if(reason=="dead")source.ApplyDamage(source.Health,1);
        else if(reason=="unbound")source.Despawn();
        else source.Cast(new EnemyAction(28206){Cast=new(){CastSecondsOverride=100}},source);
        f.Advance(107.2f);Assert.That(f.Packets,Has.Length.EqualTo(5));Assert.That(f.Packets.Any(p=>p.Source==id),Is.False);
        Assert.That(f.Snapshot.GetProperty("Deliveries").GetArrayLength(),Is.EqualTo(6));
        if(reason=="pending")Assert.That(source.Proxy!.IsCasting,Is.True);
        f.Advance(118);Assert.That(f.Packets,Has.Length.EqualTo(5));Assert.That(source.IsActive,Is.False);
    }
    [Test]
    public void UncertainPreparedResponsesAreNotReplayedOrGivenVisualFallback()
    {
        using var f=new Fixture();f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(107.2f);
        Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(6));Assert.That(f.Packets,Is.Empty);f.Advance(110);
        Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(6));Assert.That(f.Packets,Is.Empty);
    }
    [Test]
    public void PartialUncertainSubmissionDoesNotReplayTheFirstOrPreventFiveIndependentSources()
    {
        using var f=new Fixture();f.Resolver.OnQuote=(_,_)=>f.Resolver.Response=f.Resolver.Quotes.Count==1?EnemyActionResponseDisposition.Uncertain:EnemyActionResponseDisposition.Fallback;
        f.Advance(107.2f);Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(6));Assert.That(f.Packets,Has.Length.EqualTo(5));
        var missing=f.Resolver.Quotes[0].Source;Assert.That(f.Packets.Any(p=>p.Source==missing),Is.False);
        f.Advance(110);Assert.That(f.Packets,Has.Length.EqualTo(5));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(6));
    }
    [Test]
    public void NotBoundAtTheOriginalCueIsRecordedOnceAndNeverPreparedOrReplayedWhenItBindsLater()
    {
        using var f=new Fixture(2,18);f.Advance(108);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
        var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(rows,Has.Length.EqualTo(6));
        Assert.That(rows.All(r=>r.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.True);
        f.Frames(30);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
        Assert.That(f.Snapshot.GetProperty("Sources").EnumerateArray().All(r=>!r.GetProperty("Active").GetBoolean()),Is.True);
    }
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase")]
    public void AllOriginalSourcesAreCleanedWithoutAStaleCueAcrossLifecycleBoundaries(string boundary)
    {
        using var f=new Fixture();f.Advance(100);var sources=f.Sources;Assert.That(sources,Has.Length.EqualTo(6));
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="phase"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Eyes);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P4Eyes:DsrStart.P6Dragons,()=>true,wrothProfile:WrothFlameProfile.PinnedWrothFlames),new LocalPartyProvider(),null,0,19));
        f.Frames(20);Assert.That(sources.All(s=>!s.IsActive),Is.True);Assert.That(f.Packets,Is.Empty);
    }
    [Test]
    public void ExplicitPresetIsSelectableAndRestartPreservesItWhileAllOldIdsStayLegacy()
    {
        using var f=new Fixture();var duty=new DsrControlDuty(f.Game,()=>true,()=>true);
        Assert.That(duty.Describe().phases.Any(p=>p.id=="P6Dragons:PinnedWrothFlames"&&p.available),Is.True);
        Assert.That(DsrDuty.TryParsePreset("P6Dragons:PinnedWrothFlames",out _,out _,out _,out _,out var profile),Is.True);
        Assert.That(profile,Is.EqualTo(WrothFlameProfile.PinnedWrothFlames));Assert.That(DsrDuty.TryParsePreset("P6Dragons:PinnedWrothFlames",out _,out _,out _,out _),Is.False);
        duty.Start("P6Dragons:PinnedWrothFlames",7,_=>{});f.Frames(3);Assert.That(duty.CurrentPhaseId,Is.EqualTo("P6Dragons:PinnedWrothFlames"));
        duty.Restart(19,_=>{});f.Frames(3);Assert.That(((DsrScenario)f.Game.ActiveScenario!).Encounter.WrothProfile,Is.EqualTo(WrothFlameProfile.PinnedWrothFlames));
        duty.Start("P6Dragons",7,_=>{});f.Frames(3);Assert.That(((DsrScenario)f.Game.ActiveScenario!).Encounter.WrothProfile,Is.EqualTo(WrothFlameProfile.LegacyPractice));
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,float Resolve,uint Source,uint Oid,bool Bound,Vector3 Position,uint[] Hits)> Quotes=[];
        internal Action<Cue,EnemyActionContext>? OnQuote;internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId is not(29739 or 29740))return;
            Quotes.Add((cue.ActionId,cue.AssociatedHazard!.Resolve,context.Caster.EntityId,((SimEnemy)context.Caster).BNpcBaseId,
                context.Caster.Proxy is{Exists:true},context.Caster.Position,context.Hits.Select(t=>t.EntityId).ToArray()));
            OnQuote?.Invoke(cue,context);context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();internal bool Protected=true;private readonly float dt;
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId is 29739 or 29740).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.WrothSourceSceneSnapshot));return doc.RootElement.Clone();}}
        internal SimEnemy[] Sources=>Snapshot.GetProperty("Sources").EnumerateArray().Where(t=>t.GetProperty("Active").GetBoolean()).Select(t=>Game.World.Children.OfType<SimEnemy>().Single(s=>s.IsActive&&s.EntityId==t.GetProperty("EntityId").GetUInt32())).ToArray();
        internal Fixture(float dt=.05f,int pending=12)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Fake.Frame(.05f,Game.Tick);Scenario=new(DsrStart.P6Dragons,()=>Protected,Resolver,wrothProfile:WrothFlameProfile.PinnedWrothFlames);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Advance(float t){var budget=10000;while(Scenario.Encounter.Time<t&&!Scenario.Encounter.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frames(int n){for(var i=0;i<n;i++)Frame();}
        internal void Frame(){Fake.Frame(dt,Game.Tick);}
        public void Dispose()=>Game.Dispose();
    }
}
