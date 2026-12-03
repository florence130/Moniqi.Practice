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

public sealed class DsrCounterGeirskogulSceneTests
{
    [TestCase(.05f,1)] [TestCase(.7f,3)]
    public void ThreeOriginalCounterTowerDrakesCoexistWithQuietSourceAndOwnTheirBarsSelfReleaseAndFrozenHits(float dt,int pending)
    {
        using var f=new Fixture(dt,pending);f.Advance(83);var originals=f.Drakes.ToArray();Assert.That(originals,Has.Length.EqualTo(4));
        var ids=originals.Select(a=>a.EntityId).ToArray();f.Advance(86);f.CenterParty();f.Advance(87.6f);
        var lines=f.Scenario.Encounter.CounterGeirskoguls.ToArray();var sources=lines.Select(l=>f.Source(l.Tower)).ToArray();
        Assert.That(f.Drakes,Has.Length.EqualTo(4));Assert.That(sources.Select(a=>a.EntityId).All(ids.Contains),Is.True);
        Assert.That(sources.All(a=>a.Casting.ActionId==26378&&Math.Abs(a.Casting.Total-4.2f)<.001),Is.True);
        Assert.That(f.Fake.Timeline.Rows.Skip(f.TimelineBaseline).Count(r=>r["kind"]=="cast"&&r["id"]=="26378"&&sources.Select(a=>a.EntityId.ToString("X8")).Contains(r["actor"])),Is.EqualTo(3));
        var expected=lines.Select(l=>(l.Tower,Slots:f.Scenario.Encounter.Party.Where(p=>l.Hazard!.Contains(p.Position)).Select(p=>p.Slot).ToArray())).ToArray();
        f.Advance(91.6f);Assert.That(f.Packets,Has.Length.EqualTo(3));Assert.That(f.Resolver.Quotes.Where(q=>q.Action==26378).Count(),Is.EqualTo(3));
        foreach(var quote in f.Resolver.Quotes.Where(q=>q.Action==26378))
        {
            var packet=f.Packets.Single(p=>p.Source==quote.Source);var tower=lines.Single(l=>f.Source(l.Tower).EntityId==quote.Source).Tower;
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(quote.Source));
            Assert.That(packet.Effect.Rotation,Is.EqualTo(lines.Single(l=>l.Tower==tower).Hazard!.Facing).Within(.001));
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(quote.Targets));
            Assert.That(quote.Targets,Is.EquivalentTo(expected.Single(e=>e.Tower==tower).Slots.Select(s=>f.Game.World.Party.Get(s)!.EntityId)));
            Assert.That(quote.At,Is.LessThanOrEqualTo(91.24f+dt+.05f));
        }
        Assert.That(f.Resolver.Quotes.Where(q=>q.Action==26396).Count(),Is.EqualTo(2));
        Assert.That(f.Snapshot.GetProperty("Deliveries").EnumerateArray().All(r=>r.GetProperty("Submitted").GetBoolean()),Is.True);
        f.Advance(95);Assert.That(f.Drakes,Is.Empty);Assert.That(f.Packets,Has.Length.EqualTo(3));
    }
    [Test]
    public void StrictLineFailureStillSubmitsAllThreeOriginalActionsBeforePausingAndNeverReplays()
    {
        using var f=new Fixture(.01f);f.Advance(86);f.CenterParty();f.Advance(91.21f);f.Protected=false;f.Game.GodMode=false;
        f.Advance(91.3f);Assert.That(f.Scenario.Encounter.Failed,Is.True);Assert.That(f.Packets,Has.Length.EqualTo(3));
        Assert.That(f.Packets.All(p=>p.Effect.Targets!.Count==8),Is.True);
        f.Frames(20);Assert.That(f.Packets,Has.Length.EqualTo(3));
    }
    [Test]
    public void ActualSourceDeathDuringBarCancelsOnlyThatLineAndDoesNotReplayOrCreateFallback()
    {
        using var f=new Fixture();f.Advance(87);var source=f.Source(f.Scenario.Encounter.CounterGeirskoguls[0].Tower);var id=source.EntityId;
        source.ApplyDamage(source.Health,1);f.Frame();f.Advance(92);
        Assert.That(f.Scenario.Encounter.CounterGeirskoguls[0].Cancelled,Is.True);Assert.That(f.Packets,Has.Length.EqualTo(2));Assert.That(f.Packets.Any(p=>p.Source==id),Is.False);
        f.Advance(95);Assert.That(f.Packets,Has.Length.EqualTo(2));
    }
    [Test]
    public void PendingOriginalDrakesAtResolveAreExplicitMissesAndNeverLateReplayed()
    {
        using var f=new Fixture(.7f);f.Advance(77);f.Fake.BattleCharas.PacketSpawnFrames=(18,18);f.Advance(91.6f);
        Assert.That(f.Packets,Is.Empty);var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();
        Assert.That(rows,Has.Length.EqualTo(3));Assert.That(rows.All(r=>r.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.True);
        f.Advance(95);Assert.That(f.Packets,Is.Empty);
    }
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase")]
    public void OriginalBorrowedSourcesAndPendingBarsAreCleanedWithoutLeakingAcrossBoundaries(string operation)
    {
        using var f=new Fixture();f.Advance(87);var sources=f.Drakes.ToArray();Assert.That(sources,Has.Length.EqualTo(4));
        if(operation=="leave")f.Game.Leave();
        else if(operation=="phase"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Eyes);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P4Eyes:DsrStart.P3Nidhogg,()=>true,soulProfile:SoulTetherProfile.PinnedSoulTether),new LocalPartyProvider(),null,0,19));
        f.Frames(20);Assert.That(sources.All(a=>!a.IsActive),Is.True);Assert.That(f.Packets,Is.Empty);
    }
    [Test]
    public void CoarseFrameSoulPreparationCannotResnapshotLineHitsAfterMovingTheActualParty()
    {
        using var f=new Fixture(.7f);f.Advance(86);f.CenterParty();f.Advance(90.4f);
        f.Resolver.OnQuote=(cue,_)=>{if(cue.ActionId==26396)foreach(var member in f.Game.World.Party.AllMembers())member.SetPosition(new Vector3(-25,0,-25));};
        f.Advance(91.8f);Assert.That(f.Packets,Has.Length.EqualTo(3));
        Assert.That(f.Resolver.Quotes.Where(q=>q.Action==26378).All(q=>q.Targets.Length==8),Is.True);
        Assert.That(f.Packets.All(p=>p.Effect.Targets!.Count==8),Is.True);
        Assert.That(f.Game.World.Party.AllMembers().All(p=>p.Position.X==-25),Is.True);
    }
    [Test]
    public void ActualOriginalBodyPoseIsObservedBeforeCastAndItsNativeFacingMatchesTheRuleRectangle()
    {
        using var f=new Fixture();f.Advance(85);var line=f.Scenario.Encounter.CounterGeirskoguls[0];var source=f.Source(line.Tower);
        var pose=source.Position+new Vector3(.3f,0,.2f);source.SetPosition(pose);f.CenterParty();f.Advance(87);
        Assert.That(line.Hazard!.Origin,Is.EqualTo(new Vec2(pose.X,pose.Z)));Assert.That(source.Casting.Rotation,Is.EqualTo(line.Hazard.Facing).Within(.001));
        Assert.That(source.Casting.TargetId!.Value.ObjectId,Is.EqualTo(source.EntityId));
        f.Advance(92);Assert.That(f.Packets.Single(p=>p.Source==source.EntityId).Effect.Rotation,Is.EqualTo(line.Hazard.Facing).Within(.001));
    }
    [Test]
    public void PendingHandlerOnOneOriginalBodyRejectsOnlyThatLineWithoutCancellingItOrCreatingAReplacement()
    {
        using var f=new Fixture();f.Advance(87);var source=f.Source(f.Scenario.Encounter.CounterGeirskoguls[0].Tower);
        source.Cast(new EnemyAction(26388){Cast=new(){CastSecondsOverride=100}},source);f.Advance(92);
        Assert.That(f.Packets,Has.Length.EqualTo(2));var rows=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();
        Assert.That(rows.Count(r=>r.GetProperty("HandlerRejected").GetBoolean()),Is.EqualTo(1));
        Assert.That(source.Casting.ActionId,Is.EqualTo(26388));Assert.That(source.Proxy!.IsCasting,Is.True);f.Advance(95);Assert.That(f.Packets,Has.Length.EqualTo(2));
    }
    [Test]
    public void UncertainNativeOwnerPreventsFallbackAndPresentationAttemptsAreNotReplayed()
    {
        using var f=new Fixture();f.Advance(86);f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(92);
        Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action==26378),Is.EqualTo(3));
        Assert.That(f.Snapshot.GetProperty("Deliveries").GetArrayLength(),Is.EqualTo(3));f.Advance(95);Assert.That(f.Packets,Is.Empty);
        Assert.That(f.Resolver.Quotes.Count(q=>q.Action==26378),Is.EqualTo(3));
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,float At,uint Source,uint[] Targets)> Quotes=[];
        internal Action<Cue,EnemyActionContext>? OnQuote;internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId is not(26378 or 26396)||cue.ActionId==26378&&(cue.AssociatedHazard==null||!scenario.Encounter.IsCounterGeirskogul(cue.AssociatedHazard)))return;
            Quotes.Add((cue.ActionId,scenario.Encounter.Time,context.Caster.EntityId,context.Hits.Select(t=>t.EntityId).ToArray()));
            OnQuote?.Invoke(cue,context);context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();internal bool Protected=true;private readonly float dt;private int packetBaseline;internal int TimelineBaseline;
        internal SimEnemy[] Drakes=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&a.BNpcBaseId==0x313E).ToArray();
        internal SimEnemy Source(int tower)
        {var l=Scenario.Encounter.CounterGeirskoguls.Single(l=>l.Tower==tower);return Drakes.Single(a=>Vector3.Distance(a.Position,new(l.Origin.X,0,l.Origin.Y))<.01f);}
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Skip(packetBaseline).Where(p=>p.Effect.ActionId==26378).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.CounterGeirskogulSceneSnapshot));return doc.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int pending=1)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P3Nidhogg,()=>Protected,Resolver,soulProfile:SoulTetherProfile.PinnedSoulTether);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void CenterParty(){foreach(var member in Game.World.Party.AllMembers())member.SetPosition(new Vector3(0,0,0));Frame();}
        internal void Advance(float t){var budget=10000;while(Scenario.Encounter.Time<t&&!Scenario.Encounter.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frames(int n){for(var i=0;i<n;i++)Frame();}
        internal void Frame(){if(Scenario?.Encounter is{} encounter&&encounter.Time<86){packetBaseline=Fake.BattleCharas.ActionEffects.Count;TimelineBaseline=Fake.Timeline.Rows.Count;}foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}Fake.Frame(dt,Game.Tick);}
        public void Dispose()=>Game.Dispose();
    }
}
