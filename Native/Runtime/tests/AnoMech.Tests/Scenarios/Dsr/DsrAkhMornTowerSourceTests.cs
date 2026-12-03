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

public sealed class DsrAkhMornTowerSourceTests
{
    [TestCase(90.5f,5)] [TestCase(170.5f,6)] [TestCase(251.1f,7)]
    public void EveryExistingTowerFollowupReusesItsOwnOriginalBoundFirstHelperAndSelfTarget(float through,int count)
    {
        using var f=new Fixture();f.Advance(through);
        var first=f.Resolver.Quotes.Where(q=>q.Action is >=29452 and <=29454).OrderBy(q=>q.Resolve).ToArray();
        var group=first.TakeLast(3).ToArray();Assert.That(group,Has.Length.EqualTo(3));Assert.That(group.All(q=>q.Bound&&q.Oid==0x233C),Is.True);
        var follow=f.Resolver.Quotes.Where(q=>q.Resolve>group[0].Resolve&&q.Resolve<group[0].Resolve+10&&q.Action is 28054 or 28055).ToArray();
        Assert.That(follow,Has.Length.EqualTo(3*(count-1)));Assert.That(follow.All(q=>q.Bound),Is.True,"Original later tower sources must already be bound at their real resolution, not allocated at it.");
        foreach(var quote in follow)
        {
            var owner=group.Single(g=>Vector3.Distance(g.Position,quote.Position)<.001f);Assert.That(quote.Source,Is.EqualTo(owner.Source));
            Assert.That(quote.Oid,Is.EqualTo(0x233C));
        }
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId is 28054 or 28055),Is.EqualTo(3*(count==5?4:count==6?9:15)),"No duplicate followup packet across the three waves.");
        var effects=f.Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId is 28054 or 28055&&follow.Any(q=>q.Source==p.Source)).ToArray();
        foreach(var source in group.Select(g=>g.Source))
        {
            var own=effects.Where(e=>e.Source==source).TakeLast(count-1).ToArray();Assert.That(own,Has.Length.EqualTo(count-1));
            Assert.That(own.All(e=>e.Effect.AnimationTarget!.Value.ObjectId==source),Is.True);
        }
    }
    [TestCase(.05f)] [TestCase(.7f)]
    public void FineAndCoarseFramesRetainThreeMeshlessOwnersThroughTheEntireFirstWaveAndThenRetire(float dt)
    {
        using var f=new Fixture(dt,1);f.Advance(83);var sources=f.Sources.ToArray();Assert.That(sources,Has.Length.EqualTo(3));
        Assert.That(sources.All(s=>s.Proxy is{Exists:true,IsModelReady:false}),Is.True,"Invisible native helpers have binding readiness, not character-model draw readiness.");
        f.Advance(90.5f);Assert.That(f.FollowupPackets,Has.Length.EqualTo(12));Assert.That(f.Resolver.Quotes.Count(q=>q.Action is 28054 or 28055),Is.EqualTo(12));
        Assert.That(sources.All(a=>a.IsActive),Is.True);f.Advance(92);Assert.That(sources.All(a=>!a.IsActive),Is.True);
        Assert.That(f.FollowupPackets,Has.Length.EqualTo(12));
    }
    [Test]
    public void OriginalCueFreezesAllThreeActualHitsetsBeforeIncomingPreparationMovesTheParty()
    {
        using var f=new Fixture();f.Advance(85);var first=f.Resolver.Quotes.Where(q=>q.Action is >=29452 and <=29454).ToArray();
        for(var slot=0;slot<8;slot++)f.Game.World.Party.Get(slot)!.SetPosition(first[slot<3?0:slot<6?1:2].Position);
        f.Resolver.OnQuote=(cue,_)=>{if(cue.ActionId is 28054 or 28055)foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(-25,0,-25));};
        f.Advance(86.5f);var quotes=f.Resolver.Quotes.Where(q=>q.Action is 28054 or 28055).ToArray();Assert.That(quotes,Has.Length.EqualTo(3));
        Assert.That(quotes.Sum(q=>q.Hits.Length),Is.GreaterThan(0));
        foreach(var q in quotes)Assert.That(f.FollowupPackets.Single(p=>p.Source==q.Source).Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(q.Hits));
        Assert.That(f.Game.World.Party.AllMembers().All(p=>p.Position.X< -20),Is.True);
    }
    [Test]
    public void StrictTowerFailureSubmitsAllThreeOriginalSelfActionsBeforePauseWithoutLateReplay()
    {
        using var f=new Fixture();f.Advance(86.2f);foreach(var p in f.Game.World.Party.AllMembers())p.SetPosition(new Vector3(0,0,0));
        f.Protected=false;f.Game.GodMode=false;f.Advance(86.6f);Assert.That(f.Scenario.Encounter.Failed,Is.True);
        Assert.That(f.FollowupPackets,Has.Length.EqualTo(3));Assert.That(f.Resolver.Quotes.Count(q=>q.Action is 28054 or 28055),Is.EqualTo(3));
        f.Frames(20);Assert.That(f.FollowupPackets,Has.Length.EqualTo(3));
    }
    [Test]
    public void OriginalHelperDeathDoesNotChangeExistingRulesOrCreateReplacementSourceOrFallback()
    {
        using var f=new Fixture();f.Advance(85);var source=f.Sources[0];var id=source.EntityId;source.ApplyDamage(source.Health,1);
        f.Advance(90.5f);Assert.That(f.FollowupPackets,Has.Length.EqualTo(8));Assert.That(f.FollowupPackets.Any(p=>p.Source==id),Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.Kind=="Resolve"&&c.ActionId is 28054 or 28055),Is.EqualTo(12));
        var attempts=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(attempts.Count(a=>a.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.EqualTo(4));
        f.Advance(93);Assert.That(f.FollowupPackets,Has.Length.EqualTo(8));
    }
    [TestCase(18,3)] [TestCase(19,0)]
    public void LateBindingDoesNotReplayMissedEarlierFollowupsAndOnlyAllowsStillFutureOriginalCues(int pending,int allowed)
    {
        using var f=new Fixture(.7f,1);f.Advance(76);f.Fake.BattleCharas.PacketSpawnFrames=(pending,pending);f.Advance(90.5f);
        Assert.That(f.FollowupPackets,Has.Length.EqualTo(allowed));Assert.That(f.Resolver.Quotes.Count(q=>q.Action is 28054 or 28055),Is.EqualTo(allowed));
        var attempts=f.Snapshot.GetProperty("Deliveries").EnumerateArray().ToArray();Assert.That(attempts,Has.Length.EqualTo(12));
        Assert.That(attempts.Count(a=>a.GetProperty("UnreadyAtOriginalCue").GetBoolean()),Is.EqualTo(12-allowed));
        f.Advance(94);Assert.That(f.FollowupPackets,Has.Length.EqualTo(allowed));
        Assert.That(f.Resolver.Quotes.Count(q=>q.Action is 28054 or 28055),Is.EqualTo(allowed));
    }
    [Test]
    public void UncertainNativeOwnerCannotFallbackOrReplayAnyOfTheOriginalFollowupCues()
    {
        using var f=new Fixture();f.Advance(85);f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(90.5f);
        Assert.That(f.FollowupPackets,Is.Empty);Assert.That(f.Resolver.Quotes.Count(q=>q.Action is 28054 or 28055),Is.EqualTo(12));
        f.Advance(93);Assert.That(f.Resolver.Quotes.Count(q=>q.Action is 28054 or 28055),Is.EqualTo(12));Assert.That(f.FollowupPackets,Is.Empty);
    }
    [Test]
    public void PendingOriginalHandlerRejectsWithoutCancellingItOrSubmittingThroughAnotherSource()
    {
        using var f=new Fixture();f.Advance(85);var source=f.Sources[0];source.Cast(new EnemyAction(28051){Cast=new(){CastSecondsOverride=100}},source);
        f.Advance(90.5f);Assert.That(f.FollowupPackets,Has.Length.EqualTo(8));Assert.That(source.Proxy!.IsCasting,Is.True);
        Assert.That(f.Snapshot.GetProperty("Deliveries").EnumerateArray().Count(a=>a.GetProperty("HandlerRejected").GetBoolean()),Is.EqualTo(4));
        f.Advance(93);Assert.That(source.IsActive,Is.False);Assert.That(f.FollowupPackets,Has.Length.EqualTo(8));
    }
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase")]
    public void OriginalHelperReservationsAndNativeBarsAreClearedAtEveryRunOrPhaseBoundary(string boundary)
    {
        using var f=new Fixture();f.Advance(83);var sources=f.Sources.ToArray();Assert.That(sources.All(s=>s.Proxy!.IsCasting),Is.True);
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="phase"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Eyes);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P4Eyes:DsrStart.P7DragonKing,()=>true),new LocalPartyProvider(),null,0,19));
        f.Frames(20);Assert.That(sources.All(s=>!s.IsActive),Is.True);Assert.That(f.FollowupPackets,Is.Empty);
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(int Action,float Resolve,uint Source,uint Oid,bool Bound,Vector3 Position,uint[] Hits)> Quotes=[];
        internal Action<Cue,EnemyActionContext>? OnQuote;internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId is not(29452 or 29453 or 29454 or 28054 or 28055))return;
            Quotes.Add((cue.ActionId,cue.AssociatedHazard!.Resolve,context.Caster.EntityId,((SimEnemy)context.Caster).BNpcBaseId,
                context.Caster.Proxy is{Exists:true},context.Caster.Position,context.Hits.Select(t=>t.EntityId).ToArray()));
            OnQuote?.Invoke(cue,context);context.RegisterExternalResponse(()=>Response);
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();internal bool Protected=true;private readonly float dt;
        internal (uint Source,ActionEffectData Effect)[] FollowupPackets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId is 28054 or 28055).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.AkhMornTowerSceneSnapshot));return doc.RootElement.Clone();}}
        internal SimEnemy[] Sources=>Snapshot.GetProperty("Towers").EnumerateArray().Where(t=>t.GetProperty("Active").GetBoolean()).Select(t=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.EntityId==t.GetProperty("EntityId").GetUInt32())).ToArray();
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
