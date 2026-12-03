using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP5HolyChainPresentationTests
{
    [TestCase(false,.05f)] [TestCase(true,.05f)] [TestCase(false,.7f)] [TestCase(true,.7f)]
    public void BothActualUnbrokenEndpointsReceiveTheOriginalSelfActionBeforeStrictFailurePauses(bool protection,float dt)
    {
        using var f=new Fixture(dt);f.ArrangePairs();var members=f.Game.World.Party.AllMembers().ToArray();
        var health=members.ToDictionary(a=>a.EntityId,a=>a.Health);var before=f.Fake.BattleCharas.ActionEffects.Count;
        f.Protected=protection;f.Game.GodMode=protection;f.CrossDeadline();
        var cues=f.Scenario.Encounter.Cues.Where(c=>c.ActionId==25312).ToArray();
        Assert.That(cues,Has.Length.EqualTo(8),"All living endpoints must be frozen before the existing first failure kills its rule owner.");
        var packets=f.Fake.BattleCharas.ActionEffects.Skip(before).Where(p=>p.Effect.ActionId==25312).ToArray();
        Assert.That(packets,Has.Length.EqualTo(8),"Actual native ActionEffects must already exist on the original failure frame, without ticking a delayed release.");
        foreach(var cue in cues)
        {
            var target=f.Game.World.Party.Get(cue.TargetSlot)!;
            var packet=packets.Single(p=>p.Effect.Targets!.Single().Id.ObjectId==target.EntityId);
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
            Assert.That(packet.Effect.Targets!.Single().Effects!.Any(e=>e.Type==3||e.Type==4),Is.False,"No uncalibrated HP amount or fabricated healing.");
            Assert.That(packet.Effect.Position.X,Is.EqualTo(cue.Position.X+100).Within(.001));
            Assert.That(packet.Effect.Position.Z,Is.EqualTo(cue.Position.Y+100).Within(.001));
            Assert.That(f.Game.World.Children.OfType<SimEnemy>().Single(a=>a.EntityId==packet.Source).BNpcBaseId,Is.EqualTo(0x233C));
        }
        Assert.That(f.Scenario.Encounter.Failures.Count(f=>f.At>=137.7f&&f.Reason.Contains("天火连线未拉断")),Is.EqualTo(4));
        Assert.That(f.Scenario.Encounter.Paused,Is.EqualTo(!protection));
        Assert.That(f.Scenario.Encounter.Party.All(p=>p.Pair<0),Is.True);
        Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(8));Assert.That(f.Resolver.Releases,Is.EqualTo(8));
        foreach(var quote in f.Resolver.Quotes)Assert.That(quote.Targets,Is.EqualTo(new[]{f.Game.World.Party.Get(quote.Cue.TargetSlot)!.EntityId}));
        Assert.That(members.Any(a=>a.HasStatus(3166)),Is.False,"The native penalty multiplier/duration remains uncalibrated.");
        if(protection)foreach(var member in members)Assert.That(member.Health,Is.EqualTo(health[member.EntityId]));
        var count=f.Fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId==25312);
        for(var i=0;i<15;i++)f.Frame();Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId==25312),Is.EqualTo(count));
    }

    [TestCase(.05f)] [TestCase(.7f)]
    public void AlreadyBrokenPairNeverReconnectsOrReceivesFailureActionWhenReturningInside(float dt)
    {
        using var f=new Fixture(dt);f.ArrangePairs();var first=f.Scenario.Encounter.Party.First(p=>p.Pair>p.Slot);var other=first.Pair;
        f.Game.World.Party.Get(first.Slot)!.SetPosition(new Vector3(-16,0,0));f.Game.World.Party.Get(other)!.SetPosition(new Vector3(16,0,0));f.Frame();
        Assert.That(first.Pair,Is.EqualTo(-1));f.Game.World.Party.Get(first.Slot)!.SetPosition(Vector3.Zero);f.Game.World.Party.Get(other)!.SetPosition(Vector3.Zero);
        f.CrossDeadline();var cues=f.Scenario.Encounter.Cues.Where(c=>c.ActionId==25312).ToArray();Assert.That(cues,Has.Length.EqualTo(6));
        Assert.That(cues.Any(c=>c.TargetSlot==first.Slot||c.TargetSlot==other),Is.False);Assert.That(f.Packets,Has.Length.EqualTo(6));
    }

    [Test]
    public void DeadEndpointIsExcludedWithoutLosingItsLivingPartnerOrInventingReplacement()
    {
        using var f=new Fixture();f.ArrangePairs();var first=f.Scenario.Encounter.Party.First(p=>p.Pair>p.Slot);var partner=first.Pair;
        f.Game.GodMode=false;f.Game.World.Party.Get(first.Slot)!.ApplyDamage(uint.MaxValue,9);f.Game.GodMode=true;
        Assert.That(f.Game.World.Party.Get(first.Slot)!.Health,Is.Zero);f.Frame();f.CrossDeadline();
        var cues=f.Scenario.Encounter.Cues.Where(c=>c.ActionId==25312).ToArray();Assert.That(cues,Has.Length.EqualTo(7));
        Assert.That(cues.Any(c=>c.TargetSlot==first.Slot),Is.False);Assert.That(cues.Any(c=>c.TargetSlot==partner),Is.True);Assert.That(f.Packets,Has.Length.EqualTo(7));
    }

    [Test]
    public void DeadOriginalCarrierHasExplicitMissAndCannotFallBackToFreshHelper()
    {
        using var f=new Fixture();f.ArrangePairs();var dead=f.ChainCarriers[0];var slot=f.Snapshot.GetProperty("HolyChainCarriers").EnumerateArray().Single(r=>r.GetProperty("EntityId").GetUInt32()==dead.EntityId).GetProperty("Slot").GetInt32();
        dead.ApplyDamage(dead.Health,9);f.CrossDeadline();Assert.That(f.Packets,Has.Length.EqualTo(7));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(7));
        var row=f.Snapshot.GetProperty("HolyChainAttempts").EnumerateArray().Single(r=>r.GetProperty("TargetSlot").GetInt32()==slot);
        Assert.That(row.GetProperty("Submitted").GetBoolean(),Is.False);Assert.That(row.GetProperty("UnreadyAtOriginalFailure").GetBoolean(),Is.True);
        f.Advance(141);Assert.That(f.Packets,Has.Length.EqualTo(7));
    }

    [Test]
    public void PendingFirstArrivalIsRejectedOnceRatherThanReplayedAfterOriginalFailure()
    {
        using var f=new Fixture(.7f,18);f.ArrangePairs();f.CrossDeadline();
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.ActionId==25312),Is.EqualTo(8));Assert.That(f.Packets,Is.Empty);
        Assert.That(f.Snapshot.GetProperty("HolyChainAttempts").EnumerateArray().All(r=>r.GetProperty("UnreadyAtOriginalFailure").GetBoolean()),Is.True);
        f.Advance(145);Assert.That(f.ChainCarriers.All(a=>a.Proxy is{Exists:true}),Is.True);Assert.That(f.Packets,Is.Empty);Assert.That(f.Resolver.Quotes,Is.Empty);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("retire")]
    public void SourceOwnersAndPendingFailureDoNotSurviveTheirOriginalLifecycle(string operation)
    {
        using var f=new Fixture();f.ArrangePairs();var owners=f.ChainCarriers;Assert.That(owners,Has.Length.EqualTo(8));Assert.That(owners.All(a=>a.Proxy is{Exists:true}),Is.True);
        if(operation=="retire"){f.Advance(148);Assert.That(owners.All(a=>!a.IsActive),Is.True);return;}
        var before=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P6Dragons:DsrStart.P5Thordan,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<50;i++)f.Frame();Assert.That(owners.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(before).Any(p=>p.Effect.ActionId==25312),Is.False);
    }

    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(Cue Cue,uint[] Targets)> Quotes=[];internal int Releases;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=25312)return;Quotes.Add((cue,context.Hits.Select(h=>h.EntityId).ToArray()));
            context.RegisterExternalResponse(()=>{Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();private readonly float dt;internal bool Protected=true;
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==25312).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P5FinaleSceneSnapshot));return doc.RootElement.Clone();}}
        internal SimEnemy[] ChainCarriers{get{var ids=Snapshot.GetProperty("HolyChainCarriers").EnumerateArray().Select(a=>a.GetProperty("EntityId").GetUInt32()).ToHashSet();return Game.World.Children.OfType<SimEnemy>().Where(a=>ids.Contains(a.EntityId)).ToArray();}}
        internal Fixture(float dt=.05f,int carrierFrames=1)
        {
            this.dt=dt;
            Fake.BattleCharas.Player.ClassJob=28;
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P5Thordan,()=>Protected,Resolver);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();Advance(127);
            Fake.BattleCharas.PacketSpawnFrames=(carrierFrames,carrierFrames);Advance(dt<.1f?136.8f:135f);
        }
        internal void ArrangePairs()
        {
            var pairs=Scenario.Encounter.Party.Where(p=>p.Pair>p.Slot).ToArray();Assert.That(pairs,Has.Length.EqualTo(4));
            for(var i=0;i<pairs.Length;i++)foreach(var (slot,offset) in new[]{(pairs[i].Slot,-1),(pairs[i].Pair,1)})
            {var angle=i*MathF.PI/2+offset*MathF.PI/8;Game.World.Party.Get(slot)!.SetPosition(new Vector3(17*MathF.Sin(angle),0,17*MathF.Cos(angle)));}
            foreach(var p in Scenario.Encounter.Party)p.Doom=false;
            Frame();
        }
        internal void CrossDeadline(){while(Scenario.Encounter.Time<137.7f&&!Scenario.Encounter.Paused)Frame();}
        internal void Advance(float t){while(Scenario.Encounter.Time<t)Frame();}
        internal void Frame()
        {
            foreach(var actor in Game.World.Children.OfType<SimEnemy>())if(actor.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} native)
            {native.IsModelReady=actor.BNpcBaseId!=0x233C;native.HoldCastUntilResponse=true;}
            Fake.Frame(dt,Game.Tick);
        }
        public void Dispose()=>Game.Dispose();
    }
}
