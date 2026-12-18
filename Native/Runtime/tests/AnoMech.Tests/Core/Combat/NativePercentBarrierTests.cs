using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class NativePercentBarrierTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport transport=null!;
    private SimPartyNpc caster=null!,target=null!;private CombatActorToken source=null!,recipient=null!;
    private long generation;
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();generation=1;
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=25;game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(1f/60,game.Tick);
        caster=(SimPartyNpc)game.World.Party.Get(0)!;target=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=32;
        transport=new(game.World,Guid.NewGuid(),()=>generation,()=>true,()=>true);
        Assert.That(transport.TryBind(caster,out var from),Is.True);source=from!;
        Assert.That(transport.TryBind(target,out var to),Is.True);recipient=to!;
    }
    [TearDown]public void End(){transport.ClearExactShields();game.Dispose();}
    private CombatNativePercentBarrierPlan Prepare(uint job=32,uint action=7393,double duration=7,CombatActorToken? to=null)
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=(byte)job;
        var plan=transport.PreparePercentBarrier(source,to??source,job,action,90,duration,out var reason);
        Assert.That(plan,Is.Not.Null,reason);return plan!;
    }
    private CombatResolutionResult Receipt(CombatNativePercentBarrierPlan plan,uint action=7393,CombatActorToken? to=null)
    {
        var token=to??source;Assert.That(transport.TryRead(token,out var state,out _),Is.True);
        return new(plan.Execution,"applied","Explicit synthetic confirmed status release",HealthBefore:state!.Health,HealthAfter:state.Health,
            GlobalSequence:23,ResponseEmissionStarted:true,ActionId:action,SourceEntityId:source.EntityId,TargetEntityId:token.EntityId);
    }
    [TestCase(true)] [TestCase(false)]public void StemTheTideAndBlackestNightKeepIndependentBalances(bool warriorFirst)
    {
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob=21;
        void GrantWarriorShield()=>Assert.That(transport.RegisterWarriorBarrier(recipient,source,4000,20,out var why),Is.True,why);
        if(warriorFirst)GrantWarriorShield();
        var plan=Prepare();Assert.That(transport.CommitPercentBarrier(plan,Receipt(plan)).State,Is.EqualTo("registered"));
        if(!warriorFirst)GrantWarriorShield();
        Assert.That(transport.TryPrepareShield(source,plan.Amount+4000,4000,out var hit,out var reason),Is.True,reason);
        var breaks=new List<CombatConfirmedShieldBreak>();transport.ShieldBroken+=breaks.Add;
        var execution=Guid.NewGuid();Assert.That(transport.ConsumeShield(execution,hit!,out reason),Is.True,reason);
        transport.ConfirmShieldConsumption(execution,hit!);
        Assert.That(breaks.Single().StatusId,Is.EqualTo(2680));Assert.That(transport.ExactShieldHp(source),Is.EqualTo(plan.Amount));
        Assert.That(transport.HasConfirmedShield(source,source,1178,0),Is.True);
    }
    [TestCase(32u,7393u,1178,25,7)] [TestCase(30u,2241u,488,20,20)]
    [TestCase(25u,157u,168,30,20)] [TestCase(42u,34685u,3686,20,10)]
    [TestCase(39u,24404u,2597,10,5)]
    [TestCase(27u,25799u,2702,20,30)]
    public void FourSourceShieldsShareConfirmedExactHpRegistration(uint job,uint action,int status,int percent,int duration)
    {
        var native=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;native.MaxHealth=100003;native.Health=100003;
        var plan=Prepare(job,action,duration);Assert.That(caster.ActiveStatuses,Is.Empty);
        var expected=100003u*(uint)percent/100;Assert.That(plan.Amount,Is.EqualTo(expected));
        var receipt=Receipt(plan,action);var committed=transport.CommitPercentBarrier(plan,receipt);
        Assert.That(committed.State,Is.EqualTo("registered"),committed.Reason);
        Assert.That(caster.FindStatus((ushort)status,caster.GameObjectId),Is.Not.Null);
        Assert.That(transport.CommitPercentBarrier(plan,receipt),Is.EqualTo(committed));
        Assert.That(transport.TryPrepareShield(source,expected,expected,out var hit,out var reason),Is.True,reason);
        var breaks=new List<CombatConfirmedShieldBreak>();transport.ShieldBroken+=breaks.Add;
        var id=Guid.NewGuid();Assert.That(transport.ConsumeShield(id,hit!,out reason),Is.True,reason);
        Assert.That(breaks,Is.Empty);transport.ConfirmShieldConsumption(id,hit!);
        Assert.That(breaks.Single().OriginalBarrierExecution,Is.EqualTo(plan.Execution));
        Assert.That(breaks.Single().StatusId,Is.EqualTo(status));
    }
    [TestCase(false)]
    [TestCase(true)]
    public void Party100BlackestNightAndDivineVeilKeepTheirOwnBalances(bool veilFirst)
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { BarrierOrderProfile = CombatBarrierOrderProfile.Party100V1 };
        Assert.That(transport.TryBind(caster, out var drk), Is.True);
        Assert.That(transport.TryBind(target, out var pld), Is.True);
        source = drk!;
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob = 19;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.MaxHealth = 200000;
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.MaxHealth = 240000;
        void Veil() => Assert.That(transport.DeployDivineVeil100(pld!, 50, Guid.NewGuid()), Is.True);
        if (veilFirst) Veil();
        var plan = transport.PreparePercentBarrier(source, source, 32, 7393, 100, 7, out var reason);
        Assert.That(plan, Is.Not.Null, reason);
        Assert.That(transport.CommitPercentBarrier(plan!, Receipt(plan!)).State, Is.EqualTo("registered"));
        if (!veilFirst) Veil();
        Assert.That(caster.ConfirmedShieldHp, Is.EqualTo(74000));
        var broken = new List<CombatConfirmedShieldBreak>();
        transport.ShieldBroken += broken.Add;
        void Hit(uint amount)
        {
            var hit = transport.PrepareEncounterShieldAbsorption(caster, amount);
            Assert.That(hit, Is.Not.Null);
            var execution = Guid.NewGuid();
            Assert.That(hit!.HealthDamage, Is.Zero);
            Assert.That(hit.Commit(execution), Is.True);
            hit.Confirm(execution);
        }
        Hit(49000);
        Assert.That(broken, Is.Empty);
        Assert.That(caster.ConfirmedShieldHp, Is.EqualTo(25000));
        Hit(2000);
        Assert.That(broken.Single().OriginalBarrierExecution, Is.EqualTo(plan!.Execution));
        Assert.That(caster.FindStatus(1178, caster.GameObjectId), Is.Null);
        Assert.That(caster.FindStatus(1362, target.GameObjectId), Is.Not.Null);
        Assert.That(caster.ConfirmedShieldHp, Is.EqualTo(23000));
    }

    [Test]public void BlackestNightUsesRecipientsMaximumRatherThanCasters()
    {
        var native=fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;native.MaxHealth=200007;native.Health=200007;
        var plan=Prepare(to:recipient);Assert.That(plan.Amount,Is.EqualTo(50001));
        Assert.That(transport.CommitPercentBarrier(plan,Receipt(plan,to:recipient)).State,Is.EqualTo("registered"));
        Assert.That(target.FindStatus(1178,caster.GameObjectId),Is.Not.Null);
    }
    [TestCase(30u,2241u,20)] [TestCase(25u,157u,20)] [TestCase(42u,34685u,10)]
    [TestCase(27u,25799u,30)]
    public void SelfShieldCannotBeAssignedToAnotherPartyMember(uint job,uint action,int duration)
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=(byte)job;
        Assert.That(transport.PreparePercentBarrier(source,recipient,job,action,90,duration,out _),Is.Null);
    }
    [Test]public void ExistingUnknownShieldAndExistingExactShieldArePreserved()
    {
        caster.AddStatus(1178,7,sourceObject:caster.GameObjectId);
        Assert.That(transport.PreparePercentBarrier(source,source,32,7393,90,7,out _),Is.Null);
        caster.RemoveStatus(1178,caster.GameObjectId);
        Assert.That(transport.RegisterExactShield(source,source,1457,500,30,"Explicit unrelated shield fixture",out var reason),Is.True,reason);
        Assert.That(transport.PreparePercentBarrier(source,source,32,7393,90,7,out _),Is.Null);
        Assert.That(transport.TryPrepareShield(source,500,1,out _,out reason),Is.True,reason);
    }
    [Test]public void UnrelatedReceiptCannotCommitButMatchingReceiptCan()
    {
        var plan=Prepare();var receipt=Receipt(plan);
        Assert.That(transport.CommitPercentBarrier(plan,receipt with{ExecutionId=Guid.NewGuid()}).State,Is.EqualTo("rejected"));
        Assert.That(transport.CommitPercentBarrier(plan,receipt with{TargetEntityId=recipient.EntityId}).State,Is.EqualTo("rejected"));
        Assert.That(transport.CommitPercentBarrier(plan,receipt).State,Is.EqualTo("registered"));
    }
    [TestCase("maximum")] [TestCase("hp")] [TestCase("job")] [TestCase("partial")] [TestCase("expired")]
    public void IssuedReleaseWithChangedNativeContextStopsWithoutRegisteringOrReplaying(string change)
    {
        var plan=Prepare();var receipt=Receipt(plan);var native=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;
        if(change=="maximum")native.MaxHealth++;
        if(change=="hp")native.Health--;
        if(change=="job")native.ClassJob=30;
        if(change=="partial")receipt=receipt with{State="partial"};
        if(change=="expired")game.Events.Advance(8);
        var stopped=transport.CommitPercentBarrier(plan,receipt);Assert.That(stopped.State,Is.EqualTo("uncertain"));
        Assert.That(transport.CommitPercentBarrier(plan,receipt),Is.EqualTo(stopped));
        Assert.That(caster.FindStatus(1178,caster.GameObjectId),Is.Null);
    }
    [Test]public void PreviousGenerationPlanCannotRegister()
    {
        var plan=Prepare();var receipt=Receipt(plan);generation++;
        Assert.That(transport.CommitPercentBarrier(plan,receipt).State,Is.EqualTo("rejected"));
        Assert.That(caster.FindStatus(1178,caster.GameObjectId),Is.Null);
    }
    private CombatNativeBarrierConversionPlan Conversion()
    {
        var coat=Prepare(42,34685,10);Assert.That(transport.CommitPercentBarrier(coat,Receipt(coat,34685)).State,Is.EqualTo("registered"));
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.Position=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Position;
        var conversion=transport.PreparePercentBarrierConversion(source,[source,recipient],42,34686,90,10,out var reason);
        Assert.That(conversion,Is.Not.Null,reason);return conversion!;
    }
    private CombatResolutionResult[] ConversionReceipts(CombatNativeBarrierConversionPlan plan)=>plan.Barriers.Select(barrier=>
    {
        transport.TryRead(barrier.Target,out var actor,out _);
        return new CombatResolutionResult(barrier.Execution,"applied","Explicit fake confirmed conversion receipt",HealthBefore:actor!.Health,HealthAfter:actor.Health,
            GlobalSequence:28,ResponseEmissionStarted:true,ActionId:34686,SourceEntityId:source.EntityId,TargetEntityId:barrier.Target.EntityId);
    }).ToArray();
    [Test]public void GrassaCannotRegisterAsAnIndependentFirstShield()
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=42;
        Assert.That(transport.PreparePercentBarrier(source,source,42,34686,90,10,out _),Is.Null);
        Assert.That(transport.PreparePercentBarrierConversion(source,[source],42,34686,90,10,out _),Is.Null);
        caster.AddStatus(3686,10,sourceObject:caster.GameObjectId);
        Assert.That(transport.PreparePercentBarrierConversion(source,[source],42,34686,90,10,out _),Is.Null,"A native icon without exact registration cannot establish conversion ownership");
    }
    [TestCase("maximum")][TestCase("health")][TestCase("dead")][TestCase("partial")][TestCase("expired")][TestCase("missing")][TestCase("job")]
    public void GrassaChangedBatchContextPreservesCoatAndBlocksReplay(string change)
    {
        var plan=Conversion();var receipts=ConversionReceipts(plan);var actor=fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;
        if(change=="maximum")actor.MaxHealth++;
        if(change=="health")actor.Health--;
        if(change=="dead")actor.Health=0;
        if(change=="partial")receipts[1]=receipts[1] with{State="partial"};
        if(change=="expired")game.Events.Advance(11);
        if(change=="missing")receipts=receipts.Take(1).ToArray();
        if(change=="job")fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=30;
        var result=transport.CommitPercentBarrierConversion(plan,receipts);Assert.That(result.State,Is.EqualTo("uncertain"));
        Assert.That(transport.CommitPercentBarrierConversion(plan,receipts),Is.EqualTo(result));
        if(change!="expired")Assert.That(caster.FindStatus(3686,caster.GameObjectId),Is.Not.Null);
        Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Null);Assert.That(target.FindStatus(3687,caster.GameObjectId),Is.Null);
    }
    [Test]public void ConfirmedGrassaBatchRetiresCoatWithoutPublishingAShieldBreak()
    {
        var feedback=new List<CombatConfirmedShieldBreak>();transport.ShieldBroken+=feedback.Add;
        var plan=Conversion();var receipts=ConversionReceipts(plan);
        var result=transport.CommitPercentBarrierConversion(plan,receipts);Assert.That(result.State,Is.EqualTo("registered"),result.Reason);
        Assert.That(transport.CommitPercentBarrierConversion(plan,receipts),Is.EqualTo(result));Assert.That(feedback,Is.Empty);
        Assert.That(caster.FindStatus(3686,caster.GameObjectId),Is.Null);Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Not.Null);
        Assert.That(target.FindStatus(3687,caster.GameObjectId),Is.Not.Null);
    }
    [Test]public void GrassaPreviousGenerationCannotRetireItsOldSourceShield()
    {
        var plan=Conversion();var receipts=ConversionReceipts(plan);generation++;
        Assert.That(transport.CommitPercentBarrierConversion(plan,receipts).State,Is.EqualTo("rejected"));
        Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Null);
    }
    [TestCase(0)] [TestCase(8)]
    public void InvalidDurationCannotPrepare(int seconds)=>Assert.That(transport.PreparePercentBarrier(source,source,32,7393,90,seconds,out _),Is.Null);
    [Test]public void GenericSourceMirrorCannotPublishAnUnregisteredPercentShield()
    {
        var data=new CombatJobNativeData(JsonSerializer.Serialize(new{gameVersion="2026.10.06.0000.0000",sourceCommit="a880ff8721bc1f159bbadb1b8276b428f72a6fd7",actions=Array.Empty<object>(),
            jobs=new[]{new{job="DRK",statuses=new[]{new{key="BLACKEST_NIGHT",id=1178},new{key="RAMPART",id=1191}}}}}));
        var state=JsonSerializer.SerializeToElement(new{resources=new[]{new{key="BLACKEST_NIGHT",value=1,remaining=7,enabled=true},new{key="RAMPART",value=1,remaining=20,enabled=true}},debuffs=Array.Empty<object>()});
        transport.SynchronizeJobState(source,"DRK",state,data,new Dictionary<int,CombatActorToken>(),new Dictionary<string,IReadOnlyList<CombatActorToken>>());
        Assert.That(caster.FindStatus(1178,caster.GameObjectId),Is.Null);Assert.That(caster.FindStatus(1191,caster.GameObjectId),Is.Not.Null);
    }
}
