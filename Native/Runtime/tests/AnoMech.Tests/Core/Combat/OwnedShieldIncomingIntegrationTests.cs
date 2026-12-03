using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;
namespace AnoMech.Tests;
public sealed class OwnedShieldIncomingIntegrationTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatShieldTransport
    {
        public bool FailConfirm;public byte? FailConfirmIndex;public bool ChangeHealthAfterConfirm;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken t,out CombatActorState? a,out string r)=>owned.TryRead(t,out a,out r);
        public uint Emit(CombatActorToken t,ActionEffectData a)=>owned.Emit(t,a);
        public uint ApplyDamage(CombatActorToken t,uint n,uint a)=>owned.ApplyDamage(t,n,a);
        public uint ApplyDamage(CombatActorToken s,CombatActorToken t,uint n,uint a,Guid id)=>owned.ApplyDamage(s,t,n,a,id);
        public uint ApplyHealing(CombatActorToken t,uint n)=>owned.ApplyHealing(t,n);
        public void Confirm(CombatActorToken t,uint s,byte i,uint h)
        {
            if(FailConfirm||FailConfirmIndex==i)throw new InvalidOperationException("injected post-emit confirmation fault");
            owned.Confirm(t,s,i,h);if(ChangeHealthAfterConfirm)owned.ApplyDamage(t,1,100);
        }
        public bool TryPrepareShield(CombatActorToken t,uint n,uint d,out CombatOwnedShieldPlan? p,out string r)=>owned.TryPrepareShield(t,n,d,out p,out r);
        public bool ShieldPlanCurrent(CombatOwnedShieldPlan p,out string r)=>owned.ShieldPlanCurrent(p,out r);
        public bool ConsumeShield(Guid id,CombatOwnedShieldPlan p,out string r)=>owned.ConsumeShield(id,p,out r);
        public void ConfirmShieldConsumption(Guid id,CombatOwnedShieldPlan p)=>owned.ConfirmShieldConsumption(id,p);
        public void MarkShieldUncertain(Guid id,CombatOwnedShieldPlan p)=>owned.MarkShieldUncertain(id,p);
    }
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;
    private CombatResolutionService service=null!;private CombatActorToken enemy=null!;
    private readonly List<(SimPartyNpc Actor,CombatActorToken Token)> targets=new();
    private readonly List<CombatConfirmedShieldBreak> breaks=new();
    [SetUp]public void Setup()
    {
        targets.Clear();breaks.Clear();fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);fake.BattleCharas.Player.ClassJob=25;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(1f/60,game.Tick);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);service=new(new CombatActionCatalog([]),transport);
        owned.ShieldBroken+=breaks.Add;
        Assert.That(owned.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile),out var boss),Is.True);enemy=boss!;
        for(int i=0;i<2;i++){var actor=(SimPartyNpc)game.World.Party.Get(i)!;Assert.That(owned.TryBind(actor,out var token),Is.True);targets.Add((actor,token!));}
    }
    [TearDown]public void Stop(){owned.ClearExactShields();game.Dispose();}
    private CombatResolutionRequest Request(int index,uint shield,Guid id)
    {
        var token=targets[index].Token;
        Assert.That(owned.RegisterExactShield(token,token,1457,shield,30,"synthetic exact HP integration fixture",out var why),Is.True,why);
        var input=IncomingDamageCalculatorTests.Fixture(token.EntityId,token.GameObjectId) with {ShieldAmount=shield,ShieldSource="Explicit registered exact HP integration fixture"};
        return new(id,enemy,token,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"synthetic presentation"),new(false,100,"synthetic geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
    }
    private int Abilities()=>fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ability");
    [TestCase(500u,false)] [TestCase(2000u,false)] [TestCase(2000u,true)]
    public void SingleIncomingConsumesExactShieldBeforeHpAndProtectionConsumesNeither(uint shield,bool protect)
    {
        game.GodMode=protect;var request=Request(0,shield,Guid.NewGuid());var before=targets[0].Actor.Health;var count=Abilities();
        var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);
        var absorbed=protect?0u:Math.Min(shield,1377u);var damage=protect?0u:1377u-absorbed;
        Assert.That(result.ShieldAbsorbed,Is.EqualTo(absorbed));Assert.That(targets[0].Actor.Health,Is.EqualTo(before-damage));
        Assert.That(service.Resolve(request),Is.EqualTo(result));Assert.That(Abilities(),Is.EqualTo(count+1));
        Assert.That(owned.TryPrepareShield(targets[0].Token,shield-absorbed,1,out _,out var reason),Is.True,reason);
        Assert.That(breaks,Has.Count.EqualTo(!protect&&shield<=1377?1:0));
        if(breaks.Count>0)
        {
            Assert.That(breaks[0].ExecutionId,Is.EqualTo(request.ExecutionId));
            Assert.That(breaks[0].Absorbed,Is.EqualTo(shield));
            Assert.That(breaks[0].OriginalBarrierExecution,Is.Not.EqualTo(Guid.Empty));
        }
    }
    [Test]public void TwoTargetBatchQuotesRemainIndependentAndHudChangeRejectsAllBeforeEmission()
    {
        var id=Guid.NewGuid();var requests=new[]{Request(0,500,id),Request(1,2000,id)};
        var batch=service.PrepareIncomingBatch(new(id,enemy,100,requests[0].Delivery,requests),out var prepared);Assert.That(batch,Is.Not.Null,prepared.Reason);
        var before=targets.Select(t=>t.Actor.Health).ToArray();var count=Abilities();fake.BattleCharas.ActorAt(targets[1].Actor.Proxy!.Slot)!.ShieldPercent=99;
        var refused=service.ApplyIncomingBatch(batch!);Assert.That(refused.ResponseEmissionStarted,Is.False);Assert.That(Abilities(),Is.EqualTo(count));
        Assert.That(targets.Select(t=>t.Actor.Health),Is.EqualTo(before));
        targets[1].Actor.RefreshExactShieldDisplay(owned);
        var applied=service.ApplyIncomingBatch(batch!);Assert.That(applied.State,Is.EqualTo("applied"),applied.Reason);
        Assert.That(applied.Targets.Select(t=>t.Result.ShieldAbsorbed),Is.EqualTo(new uint[]{500,1377}));Assert.That(Abilities(),Is.EqualTo(count+1));
    }
    [Test]public void PostEmitFailureBlocksShieldAndNeverReplaysResponseOrHp()
    {
        var request=Request(0,2000,Guid.NewGuid());transport.FailConfirm=true;var count=Abilities();
        var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("partial"));Assert.That(result.ResponseEmissionStarted,Is.True);
        var hp=targets[0].Actor.Health;Assert.That(service.Resolve(request),Is.EqualTo(result));Assert.That(Abilities(),Is.EqualTo(count+1));Assert.That(targets[0].Actor.Health,Is.EqualTo(hp));
        Assert.That(owned.TryPrepareShield(targets[0].Token,623,100,out _,out _),Is.False);
        Assert.That(breaks,Is.Empty);
    }
    [TestCase(false)] [TestCase(true)]
    public void DepletedShieldDoesNotNotifyWhenNativeConfirmationOrFinalHpReadbackFails(bool changeHealth)
    {
        var request=Request(0,500,Guid.NewGuid());
        transport.FailConfirm=!changeHealth;transport.ChangeHealthAfterConfirm=changeHealth;
        var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("partial"));
        Assert.That(result.ResponseEmissionStarted,Is.True);Assert.That(breaks,Is.Empty);
        Assert.That(service.Resolve(request),Is.EqualTo(result));Assert.That(breaks,Is.Empty);
    }
    [TestCase(false)] [TestCase(true)]
    public void BatchBreakNotificationsArePerRecipientAndRequireEachIndexedConfirmation(bool failSecond)
    {
        var id=Guid.NewGuid();var requests=new[]{Request(0,500,id),Request(1,500,id)};
        if(failSecond)transport.FailConfirmIndex=1;
        var request=new CombatIncomingBatchRequest(id,enemy,100,requests[0].Delivery,requests);
        var result=service.ResolveIncomingBatch(request);
        Assert.That(result.State,Is.EqualTo(failSecond?"partial":"applied"));
        Assert.That(breaks.Select(b=>b.Target),Is.EqualTo(targets.Take(failSecond?1:2).Select(t=>t.Token)));
        Assert.That(breaks.Select(b=>b.ReceiptId).Distinct().Count(),Is.EqualTo(breaks.Count));
        Assert.That(breaks.All(b=>b.ExecutionId==id&&b.Absorbed==500),Is.True);
        Assert.That(service.ResolveIncomingBatch(request),Is.EqualTo(result));
        Assert.That(breaks,Has.Count.EqualTo(failSecond?1:2));
    }
}
