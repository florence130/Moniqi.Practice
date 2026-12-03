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

public sealed class DsrMornAfahTowerSourceTests
{
    [Test]
    public void BothFinaleFollowupsUseTheExactOriginalThreeBoundHelpersAtTheirExistingIndependentWindows()
    {
        using var f=new Fixture();f.Advance(280.5f);var first=f.Resolver.Quotes.Where(q=>q.Action is >=29455 and <=29457).ToArray();
        Assert.That(first,Has.Length.EqualTo(3));Assert.That(first.All(q=>q.Bound&&q.Oid==0x233C),Is.True);
        var follow=f.Resolver.Quotes.Where(q=>q.Action==28208).ToArray();Assert.That(follow,Has.Length.EqualTo(6));
        Assert.That(follow.All(q=>q.Bound),Is.True,"Every original276.7/279.9cue must use an already-bound first-tower helper.");
        Assert.That(follow.Select(q=>q.Resolve),Is.EquivalentTo(new[]{276.7f,276.7f,276.7f,279.9f,279.9f,279.9f}));
        foreach(var q in follow)
        {var owner=first.Single(g=>Vector3.Distance(g.Position,q.Position)<.001f);Assert.That(q.Source,Is.EqualTo(owner.Source));Assert.That(q.Oid,Is.EqualTo(0x233C));}
        Assert.That(f.Packets,Has.Length.EqualTo(6));foreach(var q in first)
        {
            var packets=f.Packets.Where(p=>p.Source==q.Source).ToArray();Assert.That(packets,Has.Length.EqualTo(2));
            Assert.That(packets.All(p=>p.Effect.AnimationTarget!.Value.ObjectId==q.Source),Is.True);
        }
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId is >=29455 and <=29457),Is.EqualTo(3),"First original releases must not be replayed.");
    }
    [Test]
    public void FirstThreeHelpersRemainBoundPastTheOld275SecondRetirementBeforeEitherFollowup()
    {
        using var f=new Fixture();f.Advance(274);var originals=f.Sources;Assert.That(originals,Has.Length.EqualTo(3));f.Advance(276.2f);
        Assert.That(originals.All(s=>s.IsActive&&s.Proxy is{Exists:true}),Is.True);f.Advance(280.5f);
        Assert.That(originals.All(s=>s.IsActive),Is.True);f.Advance(282);Assert.That(originals.All(s=>!s.IsActive),Is.True);
    }
    [TestCase(.05f)] [TestCase(.7f)]
    public void MeshlessFirstSourcesKeepTheirExistingBarsAndOwnExactlySixFollowupReleases(float dt)
    {
        using var f=new Fixture(dt,1);f.Advance(270);var sources=f.Sources;Assert.That(sources,Has.Length.EqualTo(3));
        Assert.That(sources.All(s=>s.Proxy is{Exists:true,IsModelReady:false,IsCasting:true}),Is.True);
        Assert.That(sources.Select(s=>s.Casting.ActionId),Is.EquivalentTo(new uint[]{29455,29456,29457}));
        f.Advance(280.5f);Assert.That(f.Packets,Has.Length.EqualTo(6));Assert.That(f.Resolver.Quotes.Count(q=>q.Action==28208),Is.EqualTo(6));
        var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(rows.All(r=>r.GetProperty("Submitted").GetBoolean()),Is.True);
        Assert.That(sources.All(s=>s.IsActive),Is.True);f.Advance(282.5f);Assert.That(sources.All(s=>!s.IsActive),Is.True);
    }
    [Test]
    public void PrepareCallbackMovingAllRecipientsCannotResampleTheOtherOriginalFollowupHitsets()
    {
        using var f=new Fixture();f.Advance(276.4f);var sources=f.Sources;
        for(var slot=0;slot<8;slot++)f.Game.World.Party.Get(slot)!.SetPosition(sources[slot<3?0:slot<6?1:2].Position);
        f.Resolver.OnQuote=(cue,_)=>{if(cue.ActionId==28208)foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(-25,0,-25));};
        f.Advance(276.9f);var quotes=f.Resolver.Quotes.Where(q=>q.Action==28208).ToArray();Assert.That(quotes,Has.Length.EqualTo(3));
        Assert.That(quotes.Sum(q=>q.Hits.Length),Is.GreaterThan(0));foreach(var q in quotes)
            Assert.That(f.Packets.Single(p=>p.Source==q.Source).Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(q.Hits));
        Assert.That(f.Game.World.Party.AllMembers().All(p=>p.Position.X< -20),Is.True);
    }
    [Test]
    public void StrictFailureCannotPauseAwayTheThreeOriginalFinaleSourcesOrReplayThemLater()
    {
        using var f=new Fixture();f.Advance(276.4f);foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(0,0,0));
        f.Protected=false;f.Game.GodMode=false;f.Advance(277);Assert.That(f.Scenario.Encounter.Failed,Is.True);Assert.That(f.Packets,Has.Length.EqualTo(3));
        Assert.That(f.Resolver.Quotes.Count(q=>q.Action==28208),Is.EqualTo(3));f.Frames(20);Assert.That(f.Packets,Has.Length.EqualTo(3));
    }
    [Test]
    public void DeadOriginalHelperSuppressesOnlyItsOwnNativeFollowupsWithoutChangingRuleHitsOrMakingReplacement()
    {
        using var f=new Fixture();f.Advance(274);var source=f.Sources[0];var id=source.EntityId;source.ApplyDamage(source.Health,1);f.Advance(280.5f);
        Assert.That(f.Packets,Has.Length.EqualTo(4));Assert.That(f.Packets.Any(p=>p.Source==id),Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId==28208),Is.EqualTo(6));
        Assert.That(f.Snapshot.GetProperty("Deliveries").EnumerateArray().Count(r=>r.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.EqualTo(2));
        f.Advance(283);Assert.That(f.Packets,Has.Length.EqualTo(4));
    }
    [Test]
    public void PendingNeverBoundFirstSourcesRecordOriginalMissesAndRetireWithoutLatePresentation()
    {
        using var f=new Fixture(1.1f,1);f.Advance(261);f.Fake.BattleCharas.PacketSpawnFrames=(18,18);f.Advance(280.5f);
        Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==28208),Is.Zero);
        var attempts=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(attempts,Has.Length.EqualTo(6));
        Assert.That(attempts.All(r=>r.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.True);
        f.Advance(284);Assert.That(f.Packets,Is.Empty);Assert.That(f.Snapshot.GetProperty("Towers").EnumerateArray().All(t=>!t.GetProperty("Active").GetBoolean()),Is.True);
    }
    [Test]
    public void UncertainExternalOwnerDoesNotFallBackOrReplayEitherExistingWindow()
    {
        using var f=new Fixture();f.Advance(274);f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(280.5f);
        Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==28208),Is.EqualTo(6));
        f.Advance(283);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==28208),Is.EqualTo(6));
    }
    [Test]
    public void AForeignPendingHandlerCannotBeCancelledOrReplacedToForceTheFinalePacketThrough()
    {
        using var f=new Fixture();f.Advance(274);var source=f.Sources[0];source.Cast(new EnemyAction(28206){Cast=new(){CastSecondsOverride=100}},source);
        f.Advance(280.5f);Assert.That(f.Packets,Has.Length.EqualTo(4));Assert.That(source.Proxy!.IsCasting,Is.True);
        Assert.That(f.Snapshot.GetProperty("Deliveries").EnumerateArray().Count(r=>r.GetProperty("HandlerRejected").GetBoolean()),Is.EqualTo(2));
        f.Advance(283);Assert.That(source.IsActive,Is.False);Assert.That(f.Packets,Has.Length.EqualTo(4));
    }
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase")]
    public void OriginalFinaleHelpersAndLiveBarsAreCleanedAcrossAllBoundaries(string boundary)
    {
        using var f=new Fixture();f.Advance(270);var sources=f.Sources;Assert.That(sources.All(s=>s.Proxy!.IsCasting),Is.True);
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="phase"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Eyes);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P4Eyes:DsrStart.P7DragonKing,()=>true),new LocalPartyProvider(),null,0,19));
        f.Frames(20);Assert.That(sources.All(s=>!s.IsActive),Is.True);Assert.That(f.Packets,Is.Empty);
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,float Resolve,uint Source,uint Oid,bool Bound,Vector3 Position,uint[] Hits)> Quotes=[];
        internal Action<Cue,EnemyActionContext>? OnQuote;internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId is not(29455 or 29456 or 29457 or 28208))return;
            Quotes.Add((cue.ActionId,cue.AssociatedHazard!.Resolve,context.Caster.EntityId,((SimEnemy)context.Caster).BNpcBaseId,
                context.Caster.Proxy is{Exists:true},context.Caster.Position,context.Hits.Select(t=>t.EntityId).ToArray()));
            OnQuote?.Invoke(cue,context);context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();internal bool Protected=true;private readonly float dt;
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==28208).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.MornAfahTowerSceneSnapshot));return doc.RootElement.Clone();}}
        internal SimEnemy[] Sources=>Snapshot.GetProperty("Towers").EnumerateArray().Where(t=>t.GetProperty("Active").GetBoolean()).Select(t=>Game.World.Children.OfType<SimEnemy>().Single(s=>s.IsActive&&s.EntityId==t.GetProperty("EntityId").GetUInt32())).ToArray();
        internal Fixture(float dt=.05f,int pending=12)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Fake.Frame(.05f,Game.Tick);Scenario=new(DsrStart.P7DragonKing,()=>Protected,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Advance(float t){var budget=10000;while(Scenario.Encounter.Time<t&&!Scenario.Encounter.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frames(int n){for(var i=0;i<n;i++)Frame();}
        internal void Frame(){Fake.Frame(dt,Game.Tick);}
        public void Dispose()=>Game.Dispose();
    }
}
