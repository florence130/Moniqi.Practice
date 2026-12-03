using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatMeleeBloodbathUtilityTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge bridge=null!;
    private SimPartyNpc owner=null!;private SimEnemy enemy=null!;private CombatActorToken source=null!,target=null!;
    private readonly List<CombatResolutionResult> receipts=[];
    private void Start(string job="MNK")
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())member.AiEnabled=false;
        owner=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();owner.SetPosition(Vector3.Zero);
        enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);enemy.SetPosition(Vector3.Zero);
        var jobId=CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId;
        var actor=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;actor.ClassJob=(byte)jobId;actor.MaxHealth=1000000;actor.Health=100000;
        var hostile=fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;hostile.MaxHealth=10000000;hostile.Health=10000000;
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(owner,out var s);source=s!;transport.TryBind(enemy,out var t);target=t!;
        engine=new();NpcCombatPresets.TryGet(jobId,out var p);var data=CombatJobNativeData.LoadEmbedded();
        bridge=new(engine.Dispatch,transport,id=>data.Action(id) is{} row?row with{Range=100,AttackType=1}:null,receipts.Add,
            "arms-bloodbath",job,source,p!.Profile,p.Action.Formula,new{procMode="Never"},data);
    }
    [TearDown]public void Stop(){bridge?.Dispose();engine?.Dispose();game?.Dispose();receipts.Clear();}
    private void Advance(double seconds)
    {
        while(seconds>1e-8)
        {
            var step=Math.Min(.05,seconds);fake.Frame((float)step,game.Tick);
            var actor=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;
            // FakeCharacter does not tick native status timers.
            foreach(var key in actor.Statuses.Keys.ToArray())
                actor.Statuses[key]=actor.Statuses[key] with{RemainingTime=Math.Max(0,actor.Statuses[key].RemainingTime-(float)step)};
            bridge.Advance(step);fake.Frame(0,game.World.Tick);seconds-=step;
        }
    }
    private void Buff(string key,string sequence)
    {Assert.That(bridge.Press(key,sequence,[source],true,true),Is.True,bridge.Failure);Assert.That(bridge.CompleteInput(sequence),Is.True);Advance(1.1);}
    private void Both(){Buff("BLOODBATH","bath");Buff("ARMS_LENGTH","arms");Assert.That(owner.HasConfirmedKnockbackImmunity,Is.True);}
    private void Hit(string key="BOOTSHINE")
    {
        var action=bridge.Actions().Single(a=>a.Key==key);if(!action.Ready&&action.LevelResolvedKey!=null)key=action.LevelResolvedKey;
        Assert.That(bridge.Press(key,"hit",[target],false,true),Is.True,bridge.Failure);
        Assert.That(bridge.CompleteInput("hit"),Is.True);Advance(1.5);Assert.That(bridge.Faulted,Is.False,bridge.Failure);
    }
    private void AssertOneRecovery()
    {
        Assert.That(bridge.AppliedHitRecoveries,Is.EqualTo(1),bridge.HitRecoveryReason);
        var parent=receipts.Single(r=>r.TargetEntityId==target.EntityId&&r.State=="applied");
        var child=receipts.Single(r=>r.ParentExecutionId==parent.ExecutionId);
        Assert.That(child.NominalAmount,Is.EqualTo(parent.AppliedDelta/4));Assert.That(child.AppliedDelta,Is.EqualTo(child.NominalAmount));
        Assert.That(child.GlobalSequence,Is.Zero);Assert.That(child.ParentGlobalSequence,Is.EqualTo(parent.GlobalSequence));
        bridge.Advance(0);Assert.That(bridge.AppliedHitRecoveries,Is.EqualTo(1));
    }
    [TestCase("MNK","BOOTSHINE")][TestCase("DRG","TRUE_THRUST")][TestCase("NIN","SPINNING_EDGE")]
    [TestCase("SAM","HAKAZE")][TestCase("RPR","SLICE")][TestCase("VPR","STEEL_FANGS")]
    public void ConfirmedUtilityPreservesExactlyOneParentDerivedQuarterRecovery(string job,string action)
    {Start(job);Both();Hit(action);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.True);AssertOneRecovery();}

    [TestCase((ushort)102)][TestCase((ushort)2622)][TestCase((ushort)65000)]
    public void ConfirmedUtilityDoesNotHideReceivedHealingOrUnknownStatus(ushort foreign)
    {
        Start();Both();owner.AddStatus(foreign,10,1,true,owner.GameObjectId);owner.Tick(0);Hit();
        Assert.That(bridge.AppliedHitRecoveries,Is.Zero);Assert.That(receipts.Any(r=>r.ParentExecutionId!=null),Is.False);
        Assert.That(bridge.HitRecoveryReason,Does.Contain(foreign.ToString()));
        Assert.That(receipts.Any(r=>r.TargetEntityId==target.EntityId&&r.AppliedDelta>0),Is.True);
    }
    [TestCase("logical")][TestCase("native")][TestCase("both")]
    public void UnconfirmedUtilityStatusCannotBecomeNeutralRecoveryContext(string mode)
    {
        Start();Buff("BLOODBATH","bath");
        if(mode is "logical" or "both")owner.AddStatus(1209,5,1,true,owner.GameObjectId);
        owner.Tick(0);
        if(mode is "native" or "both")owner.Proxy!.ReceiveStatusList([new(84,1,18,owner.EntityId),new(1209,1,5,owner.EntityId)],owner.Health,owner.Proxy.Mana,0);
        Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);Hit();Assert.That(bridge.AppliedHitRecoveries,Is.Zero);
        Assert.That(bridge.HitRecoveryReason,Does.Contain("1209"));
    }
    [TestCase("replace")][TestCase("refresh")][TestCase("native")]
    public void AlteredOriginalUtilityCannotAuthorizeAdditionalRecovery(string mode)
    {
        Start();Both();var status=owner.FindStatus(1209,owner.GameObjectId)!;
        if(mode=="replace"){owner.RemoveStatus(1209,owner.GameObjectId);owner.AddStatus(1209,5,1,true,owner.GameObjectId);}
        if(mode=="refresh")status.Reapply(5,1);
        owner.Tick(0);
        if(mode=="native")
        {var actor=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;var key=actor.Statuses.Keys.Single(k=>k.StatusId==1209);actor.Statuses[key]=actor.Statuses[key] with{SourceEntityId=123456};}
        Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);Hit();Assert.That(bridge.AppliedHitRecoveries,Is.Zero);
        Assert.That(bridge.HitRecoveryReason,Does.Contain("1209"));
    }
    [Test]public void ExpiredUtilityDoesNotRetireStillActiveBloodbath()
    {Start();Both();Advance(5.6);Assert.That(owner.FindStatus(1209,owner.GameObjectId),Is.Null);Hit();AssertOneRecovery();}
    [Test]public void RemovedUtilityDoesNotRetireStillActiveBloodbath()
    {Start();Both();owner.RemoveStatus(1209,owner.GameObjectId);owner.Tick(0);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);Hit();AssertOneRecovery();}
    [Test]public void ConfirmedUtilityCannotBroadenStrictOriginOrUnknownChannel()
    {
        Start("DRG");Both();
        Assert.That(transport.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,out var reason),Is.True,reason);
        Assert.That(transport.HasNeutralRecoveryContext(source,84,out _),Is.False);
        Assert.That(transport.HasNeutralRecoveryContext(source,0,CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,out _),Is.False);
        Assert.That(transport.HasNeutralRecoveryContext(source,84,(CombatDerivedRecoveryChannel)999,out _),Is.False);
        Assert.That(CombatDerivedRecoveryContexts.Embedded.Allows(CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,1209),Is.False);
        Assert.That(CombatMnkHitRecoveryContexts.Embedded.Allows(1209),Is.False);
    }
}
