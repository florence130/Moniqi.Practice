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

public sealed class DsrPlanarPrisonSourceTests
{
    [TestCase(.05f,12)] [TestCase(.7f,1)]
    public void OriginalGrinnauxSelfCaptureAndZephirinBarThenActualHeroTargetUseTheirOwnPersistentActors(float dt,int pending)
    {
        using var f=new Fixture(dt,pending);f.Advance(4.5f);var grinnaux=f.Actor(0x313A);var zephirin=f.Actor(0x3130);
        Assert.That(grinnaux.Position,Is.EqualTo(new Vector3(-11,0,0)));Assert.That(zephirin.Position,Is.EqualTo(new Vector3(22,0,0)));
        Assert.That(zephirin.Casting.ActionId,Is.EqualTo(25314));Assert.That(zephirin.Casting.Total,Is.EqualTo(9.7f));
        var capture=f.Packets(25313).Single();Assert.That(capture.Source,Is.EqualTo(grinnaux.EntityId));
        Assert.That(capture.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(grinnaux.EntityId));
        f.Advance(14.1f);var hero=f.Actor(0x333D);var spear=f.Packets(25314).Single();
        Assert.That(spear.Source,Is.EqualTo(zephirin.EntityId));Assert.That(spear.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(hero.EntityId));
        Assert.That(spear.Effect.Targets!.Select(t=>t.Id.ObjectId),Does.Contain(hero.EntityId));
        Assert.That(hero.Targetable,Is.False);Assert.That(hero.SpawnConfig.IsHostile,Is.False);
        Assert.That(f.Scenario.FriendlyCombatActors.Contains(hero),Is.False);Assert.That(f.E.RescueSucceeded,Is.False);
        f.Advance(29);Assert.That(hero.IsActive,Is.False);Assert.That(f.Packets(25314),Has.Length.EqualTo(1));
        Assert.That(f.Packets(25367),Is.Empty);Assert.That(f.Packets(26971),Is.Empty);
    }
    [Test]
    public void CoarseFrameCrossingHeroBirthAndSpearReleaseRecordsTheUnboundTargetWithoutAnEarlyBodyOrLateReplay()
    {
        using var f=new Fixture(2.5f,1);f.Advance(16);var hero=f.Actor(0x333D);
        Assert.That(f.Packets(25313),Has.Length.EqualTo(1));Assert.That(f.Packets(25314),Is.Empty);
        var row=f.Snapshot.GetProperty("Deliveries").EnumerateArray().Single(r=>r.GetProperty("Kind").GetString()=="PrisonSpearRelease");
        Assert.That(row.GetProperty("UnreadyAtOriginalCue").GetBoolean(),Is.True);
        f.Advance(23);Assert.That(hero.Proxy is{Exists:true},Is.True);Assert.That(f.Packets(25314),Is.Empty);
        Assert.That(f.Packets(25315),Has.Length.EqualTo(7));
    }
    [Test]
    public void NativeStunAndCarryAreRealControlsAndProtectionUsesTheExistingCoreIgnoreSemantics()
    {
        foreach(bool protection in new[]{false,true})
        {
            using var f=new Fixture(protection:protection);var before=f.Member(0).Position;
            f.Advance(4.2f);Assert.That(f.Member(0).MovementLocked,Is.EqualTo(!protection));
            f.Advance(5.3f);
            if(protection)Assert.That(f.Member(0).Position,Is.EqualTo(before));
            else Assert.That(Vector3.Distance(f.Member(0).Position,new Vector3(-11,0,1)),Is.LessThan(.05));
        }
    }
    [Test]
    public void OriginalPrisonStateIsOwnedByActualGrinnauxAndReleasedWithoutRemovingAForeignSameIdToken()
    {
        using var f=new Fixture();f.Advance(4.5f);var captor=f.Actor(0x313A);var member=f.Member(0);
        var token=member.ActiveStatuses.Single(t=>t.StatusId==2662);
        Assert.That(token.SourceObject.ObjectId,Is.EqualTo(captor.EntityId));
        var foreign=member.AddStatus(2662,60)!;f.Advance(36.7f);
        Assert.That(token.IsActive,Is.False);Assert.That(foreign.IsActive,Is.True);
        Assert.That(f.E.RescueSucceeded,Is.False);
    }
    [Test]
    public void OriginalEventObjectUsesItsSourceEnableDisableAndRetireWindow()
    {
        using var f=new Fixture();f.Advance(4.5f);var circle=f.Game.World.Children.OfType<SimEventObject>().Single(o=>o.EObjRowId==0x1EB681);
        Assert.That(circle.Position,Is.EqualTo(new Vector3(-11,0,0)));f.Advance(7);
        Assert.That(f.Snapshot.GetProperty("Circle").GetProperty("State1Requested").GetBoolean(),Is.True);
        f.Advance(39);Assert.That(f.Snapshot.GetProperty("Circle").GetProperty("State0Requested").GetBoolean(),Is.True);
        f.Advance(39.5f);Assert.That(circle.IsActive,Is.False);
    }
    [TestCase("leave")] [TestCase("restart")] [TestCase("jump")] [TestCase("phase")]
    public void ExplicitCleanupCancelsOriginalNativeBarAndOwnedStatusesBeforeDespawnWithoutTriggeringRescue(string boundary)
    {
        using var f=new Fixture();f.Advance(5);var source=f.Actor(0x3130);var proxy=source.Proxy!;
        var circle=f.Game.World.Children.OfType<SimEventObject>().Single(o=>o.EObjRowId==0x1EB681);
        var tokens=f.Game.World.Party.AllMembers().SelectMany(m=>m.ActiveStatuses).Where(t=>t.StatusId==2662).ToArray();Assert.That(proxy.IsCasting,Is.True);
        if(boundary=="leave")f.Game.Leave();
        else if(boundary=="phase"){f.E.SelectPhase(Phase.P4Rescue);f.E.SetPaused(false);f.Frame();}
        else f.Game.StartScenario(new(new DsrScenario(boundary=="jump"?DsrStart.P4Eyes:DsrStart.P1PureHeart,()=>true,profileSet:DsrProfileSet.PinnedDevelopment),new LocalPartyProvider(),null,0,19));
        for(int i=0;i<5;i++)f.Frame();
        Assert.That(source.IsActive,Is.False);Assert.That(proxy.IsCasting,Is.False);Assert.That(circle.IsActive,Is.False);Assert.That(tokens.All(t=>!t.IsActive),Is.True);
        Assert.That(f.Packets(25314),Is.Empty);Assert.That(f.Packets(25367),Is.Empty);
    }
    [Test]
    public void MissingHeroAtOriginalSpearReleaseCannotUseAPartyMemberOrReplayAfterward()
    {
        using var f=new Fixture();f.Advance(13.3f);var hero=f.Actor(0x333D);hero.Despawn();f.Advance(16);
        Assert.That(f.Packets(25314),Is.Empty);Assert.That(f.Packets(25315).Length,Is.GreaterThan(0));
        f.Advance(23);Assert.That(f.Packets(25314),Is.Empty);
    }
    [Test]
    public void UncertainCaptureIsNotReplayedAndIndependentSourcePrisonStatusIsNotAnAcknowledgement()
    {
        using var f=new Fixture();f.Resolver.Response=EnemyActionResponseDisposition.Uncertain;f.Advance(5);
        Assert.That(f.Packets(25313),Is.Empty);Assert.That(f.Member(0).ActiveStatuses.Any(t=>t.StatusId==2662),Is.True);
        f.Advance(14);Assert.That(f.Resolver.Quotes.Count(a=>a==25313),Is.EqualTo(1));Assert.That(f.Packets(25313),Is.Empty);
    }
    private sealed class Resolver:IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<int> Quotes=[];internal EnemyActionResponseDisposition Response=EnemyActionResponseDisposition.Fallback;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario s,Cue cue,EnemyActionContext context)
        {if(cue.Kind is not("PrisonCapture" or "PrisonSpearRelease"))return;Quotes.Add(cue.ActionId);context.RegisterExternalResponse(()=>Response);}
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game;internal readonly DsrScenario Scenario;internal readonly Resolver Resolver=new();private readonly float dt;
        internal DsrEncounter E=>Scenario.Encounter;internal SimEnemy Actor(uint oid)=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==oid&&a.IsActive);
        internal SimCharacter Member(int slot)=>Game.World.Party.Get(slot)!;
        internal (uint Source,ActionEffectData Effect)[] Packets(uint id)=>Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId==id).ToArray();
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.PlanarPrisonSceneSnapshot));return doc.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int pending=12,bool protection=true)
        {
            this.dt=dt;Game=new(){GodMode=protection};Fake.BattleCharas.Player.ClassJob=28;Fake.BattleCharas.PacketSpawnFrames=(pending,pending);
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Fake.Frame(.05f,Game.Tick);Scenario=new(DsrStart.P1PureHeart,()=>protection,Resolver,profileSet:DsrProfileSet.PinnedDevelopment);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal void Advance(float t){var budget=10000;while(E.Time<t&&E.Phase==Phase.P1PureHeart&&!E.Paused){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frame()=>Fake.Frame(dt,Game.Tick);
        public void Dispose()=>Game.Dispose();
    }
}
