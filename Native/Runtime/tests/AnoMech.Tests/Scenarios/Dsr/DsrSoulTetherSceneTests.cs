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

public sealed class DsrSoulTetherSceneTests
{
    [TestCase(.05f)] [TestCase(.7f)]
    public void OrdinaryTankMovementPhysicallyEntersTheBeamAtNormalSpeedWithoutForcedRetarget(float dt)
    {
        using var f=new Fixture(dt);f.Advance(83.8f);f.Arrange();f.Advance(84.4f);f.Position(0,new(-6,9));f.Frame();
        var tank=f.Game.World.Party.Get(0)!;Assert.That(f.Scenario.Encounter.SoulTethers[0].Locked,Is.False);
        var previous=tank.Position;tank.MoveTo(new Vector3(0,0,9));
        for(var i=0;i<40&&!f.Scenario.Encounter.SoulTethers[0].Locked;i++)
        {f.Frame();Assert.That(Vector3.Distance(previous,tank.Position),Is.LessThanOrEqualTo(6*dt+.001f));previous=tank.Position;}
        Assert.That(f.Scenario.Encounter.SoulTethers[0].Target,Is.Zero);Assert.That(f.Lines.Single(t=>ReferenceEquals(t.A,f.Boss)).B,Is.SameAs(tank));
    }

    [TestCase(.05f,1)] [TestCase(.7f,3)]
    public void TwoOriginalSourcesUpdateNativeTetherRecipientsAndOwnExactlyTheirActualFinalHitsets(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(83.8f);f.Arrange();f.Advance(84.4f);
        var quiet=f.Quiet;var boss=f.Boss;var identities=new[]{boss.EntityId,quiet.EntityId};
        Assert.That(f.Lines,Has.Length.EqualTo(2));Assert.That(f.Lines.Select(t=>t.A),Is.EquivalentTo(new[]{boss,quiet}));
        Assert.That(f.Lines.Select(t=>t.B),Is.EquivalentTo(f.Scenario.Encounter.SoulPlan!.InitialTargets.Select(f.Game.World.Party.Get)));
        f.TakeBoth();Assert.That(f.Lines.Select(t=>t.B),Is.EquivalentTo(new[]{f.Game.World.Party.Get(0),f.Game.World.Party.Get(1)}));
        f.Advance(87);
        Assert.That(quiet.Proxy!.GetTetherId(0),Is.EqualTo(84));Assert.That(quiet.Targetable,Is.False);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Count(a=>a.IsActive&&a.BNpcBaseId==0x313E),Is.EqualTo(4),"The quiet original and three line-casting counter-tower drakes coexist; no replacement source is spawned.");
        f.PlaceFinalTanks();f.Advance(91.5f);
        Assert.That(f.Packets,Has.Length.EqualTo(2));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(2));Assert.That(f.Resolver.Releases,Is.EqualTo(2));
        foreach(var quote in f.Resolver.Quotes)
        {
            var packet=f.Packets.Single(p=>p.Source==quote.Source);var index=Array.IndexOf(identities,quote.Source);Assert.That(index,Is.GreaterThanOrEqualTo(0));
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(f.Game.World.Party.Get(index)!.EntityId));
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(quote.Targets));
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(new[]{f.Game.World.Party.Get(index)!.EntityId}));
        }
        Assert.That(f.Lines,Is.Empty);Assert.That(quiet.IsActive,Is.True);f.Advance(95);Assert.That(quiet.IsActive,Is.False);
    }

    [Test]
    public void StrictFailureCannotPauseAwayEitherInstantOriginalActionOrItsPreFailureHitSnapshot()
    {
        using var f=new Fixture();f.Advance(83.8f);f.Arrange();f.Advance(90.9f);var selected=f.Scenario.Encounter.SoulPlan!.InitialTargets;
        foreach(var slot in selected)f.Position(slot,new(0,18));f.Frame();f.Protected=false;f.Game.GodMode=false;
        f.CrossDeadline();Assert.That(f.Scenario.Encounter.Failed,Is.True);Assert.That(f.Scenario.Encounter.Paused,Is.True);
        Assert.That(f.Packets,Has.Length.EqualTo(2));Assert.That(f.Resolver.Quotes,Has.Count.EqualTo(2));Assert.That(f.Resolver.Releases,Is.EqualTo(2));
        var ids=selected.Select(slot=>f.Game.World.Party.Get(slot)!.EntityId).ToArray();
        foreach(var packet in f.Packets)Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(ids));
        Assert.That(f.Resolver.Quotes.All(q=>q.At<91.25f),Is.True);f.Frames(20);Assert.That(f.Packets,Has.Length.EqualTo(2));
    }

    [Test]
    public void ActualQuietSourceDeathCancelsItsBeamAndCannotCreateADifferentDrakeRelease()
    {
        using var f=new Fixture();f.Advance(83.8f);f.Arrange();f.Advance(85);var quiet=f.Quiet;var id=quiet.EntityId;
        quiet.ApplyDamage(quiet.Health,9);f.Frame();Assert.That(f.Lines,Has.Length.EqualTo(1));
        f.Advance(92);Assert.That(f.Scenario.Encounter.SoulTethers[1].Cancelled,Is.True);Assert.That(f.Packets,Has.Length.EqualTo(1));
        Assert.That(f.Packets.Any(p=>p.Source==id),Is.False);Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.ActionId==26396),Is.EqualTo(1));
    }

    [Test]
    public void ActualHolderDeathCancelsOnlyThatSourceAndNeverRetargetsToANewNonTank()
    {
        using var f=new Fixture();f.Advance(83.8f);f.Arrange();f.Advance(85);var target=f.Scenario.Encounter.SoulTethers[0].Target;
        var member=f.Game.World.Party.Get(target)!;f.Game.GodMode=false;member.ApplyDamage(member.Health,9);f.Game.GodMode=true;f.Frame();
        Assert.That(f.Lines,Has.Length.EqualTo(1));f.Advance(92);Assert.That(f.Packets,Has.Length.EqualTo(1));Assert.That(f.Packets[0].Source,Is.EqualTo(f.Quiet.EntityId));
    }

    [Test]
    public void PendingOriginalQuietDrakeAtResolveDoesNotSpawnFallbackOrReplayWhenItLaterBinds()
    {
        using var f=new Fixture(.7f);f.Advance(77);f.Fake.BattleCharas.PacketSpawnFrames=(18,18);f.Advance(83.8f);f.Arrange();f.Advance(91.6f);
        Assert.That(f.Packets,Has.Length.EqualTo(1));Assert.That(f.Packets[0].Source,Is.EqualTo(f.Boss.EntityId));
        var miss=f.Snapshot.GetProperty("Deliveries").EnumerateArray().Single(r=>r.GetProperty("Index").GetInt32()==1);
        Assert.That(miss.GetProperty("UnreadyAtOriginalCue").GetBoolean(),Is.True);f.Advance(93);Assert.That(f.Packets,Has.Length.EqualTo(1));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(a=>a.BNpcBaseId==0x313E&&a.IsActive),Is.True);
        f.Advance(95);Assert.That(f.Packets,Has.Length.EqualTo(1));Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(a=>a.BNpcBaseId==0x313E&&a.IsActive),Is.False);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase-state")]
    public void OwnedSourcesAndTethersCannotLeakAcrossRunOrPhaseBoundaries(string operation)
    {
        using var f=new Fixture();f.Advance(83.8f);f.Arrange();f.Advance(85);var quiet=f.Quiet;var lines=f.Lines;Assert.That(lines,Has.Length.EqualTo(2));
        if(operation=="leave")f.Game.Leave();
        else if(operation=="phase-state"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P4Eyes);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(operation=="jump"?DsrStart.P4Eyes:DsrStart.P3Nidhogg,()=>true,soulProfile:SoulTetherProfile.PinnedSoulTether),new LocalPartyProvider(),null,0,19));
        f.Frames(30);Assert.That(lines.All(t=>!t.IsActive),Is.True);Assert.That(quiet.IsActive,Is.False);Assert.That(f.Packets,Is.Empty);
    }

    [Test]
    public void ExplicitPresetIsActuallySelectableAndRestartPreservesItsProfileWhileLegacyAliasesStayLegacy()
    {
        using var f=new Fixture();var duty=new DsrControlDuty(f.Game,()=>true,()=>true);
        Assert.That(duty.Describe().phases.Any(p=>p.id=="P3Nidhogg:PinnedSoulTether"&&p.available),Is.True);
        Assert.That(DsrDuty.TryParsePreset("P3Nidhogg:PinnedSoulTether",out _,out _,out _,out var profile),Is.True);
        Assert.That(profile,Is.EqualTo(SoulTetherProfile.PinnedSoulTether));Assert.That(DsrDuty.TryParsePreset("P3Nidhogg:PinnedSoulTether",out _,out _,out _),Is.False);
        duty.Start("P3Nidhogg:PinnedSoulTether",7,_=>{});f.Frames(3);Assert.That(duty.CurrentPhaseId,Is.EqualTo("P3Nidhogg:PinnedSoulTether"));
        duty.Restart(19,_=>{});f.Frames(3);Assert.That(((DsrScenario)f.Game.ActiveScenario!).Encounter.SoulProfile,Is.EqualTo(SoulTetherProfile.PinnedSoulTether));
        duty.Jump("P3Nidhogg",19,_=>{});f.Frames(3);Assert.That(((DsrScenario)f.Game.ActiveScenario!).Encounter.SoulProfile,Is.EqualTo(SoulTetherProfile.LegacyPractice));
    }

    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(float At,uint Source,uint[] Targets)> Quotes=[];internal int Releases;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=26396)return;Quotes.Add((scenario.Encounter.Time,context.Caster.EntityId,context.Hits.Select(t=>t.EntityId).ToArray()));
            context.RegisterExternalResponse(()=>{Releases++;return EnemyActionResponseDisposition.Fallback;});
        }
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver=new();internal bool Protected=true;private readonly float dt;
        internal SimEnemy Boss=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.BNpcBaseId==0x313D);
        internal SimEnemy Quiet
        {get{var at=Scenario.Encounter.SoulPlan!.QuietOrigin;return Game.World.Children.OfType<SimEnemy>().Single(a=>a.IsActive&&a.BNpcBaseId==0x313E&&Vector3.Distance(a.Position,new(at.X,0,at.Y))<.01f);}}
        internal SimTether[] Lines=>Game.World.Children.OfType<SimTether>().Where(t=>t.IsActive&&t.TetherId==84).ToArray();
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==26396).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.SoulTetherSceneSnapshot));return doc.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P3Nidhogg,()=>Protected,Resolver,soulProfile:SoulTetherProfile.PinnedSoulTether);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Arrange(){DsrSoulTetherRulesTests.Arrange(Scenario.Encounter);foreach(var p in Scenario.Encounter.Party)Position(p.Slot,p.Position);Frame();}
        internal void TakeBoth()
        {
            Position(0,new(0,10));Frames(2);var state=Scenario.Encounter.SoulTethers[1];var at=Scenario.Encounter.SoulPlan!.QuietOrigin;
            Position(1,(Scenario.Encounter.Party[state.Target].Position+at)/2);Frames(2);
        }
        internal void PlaceFinalTanks()
        {
            var initial=Scenario.Encounter.SoulPlan!.InitialTargets;Position(initial[0],new(-20,0));Position(initial[1],new(-20,-10));
            Position(0,new(0,18));Position(1,new(18,0));Scenario.Encounter.Mitigate(0);Scenario.Encounter.Mitigate(1);Frame();
        }
        internal void Position(int slot,Vec2 p)=>Game.World.Party.Get(slot)!.SetPosition(new Vector3(p.X,0,p.Y));
        internal void Advance(float t){var budget=10000;while(Scenario.Encounter.Time<t&&!Scenario.Encounter.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void CrossDeadline(){while(Scenario.Encounter.Time<91.2f&&!Scenario.Encounter.Paused)Frame();}
        internal void Frames(int n){for(var i=0;i<n;i++)Frame();}
        internal void Frame()
        {foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n){n.IsModelReady=a.BNpcBaseId!=0x233C;n.HoldCastUntilResponse=true;}Fake.Frame(dt,Game.Tick);}
        public void Dispose()=>Game.Dispose();
    }
}
