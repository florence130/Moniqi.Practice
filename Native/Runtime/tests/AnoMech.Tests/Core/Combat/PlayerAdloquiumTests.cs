using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class PlayerAdloquiumTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport native=null!;
    private CombatAdloquiumService service=null!;private CombatActionCatalog catalog=null!;
    private CombatActorToken source=null!,recipient=null!;private SimPartyNpc target=null!;
    private long generation;
    private sealed class Forward(OwnedWorldCombatTransport native):ICombatResolutionTransport
    {
        public bool FailConfirm;public Action? AfterEmit;
        public bool IsFrameworkThread=>native.IsFrameworkThread;public bool Ready=>native.Ready;
        public bool TryRead(CombatActorToken t,out CombatActorState? actor,out string reason)=>native.TryRead(t,out actor,out reason);
        public uint Emit(CombatActorToken t,ActionEffectData effect){var seq=native.Emit(t,effect);AfterEmit?.Invoke();return seq;}
        public uint ApplyDamage(CombatActorToken t,uint amount,uint action)=>native.ApplyDamage(t,amount,action);
        public uint ApplyHealing(CombatActorToken t,uint amount)=>native.ApplyHealing(t,amount);
        public void Confirm(CombatActorToken t,uint sequence,byte index,uint hp)
        {if(FailConfirm)throw new InvalidOperationException("Injected confirmation uncertainty");native.Confirm(t,sequence,index,hp);}
    }
    [SetUp]public void Setup()
    {
        generation=1;fake=FakeGame.Install();game=new();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);fake.BattleCharas.Player.ClassJob=28;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(1f/60,game.Tick);
        native=new(game.World,Guid.NewGuid(),()=>generation,()=>true,()=>true);
        Assert.That(native.TryBind(game.Player!,out var from),Is.True);source=from!;
        target=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(p=>p.ClassJob==21);
        Assert.That(native.TryBind(target,out var to),Is.True);recipient=to!;
        using var stream=typeof(CombatActionCatalog).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json")!;
        using var reader=new StreamReader(stream);catalog=CombatActionCatalog.FromJson(reader.ReadToEnd());service=new(catalog,native);
    }
    [TearDown]public void Stop(){native.ClearExactShields();game.Dispose();}
    private CombatResolutionRequest Request(ushort sequence=1)
    {
        NpcCombatPresets.TryGet(28,out var preset);
        return new(Guid.NewGuid(),source,recipient,185,preset!.Profile,new Dictionary<uint,int>{[68]=28,[72]=90},
            CombatResolutionFormula.Level90DirectHealing,new(true,"Reviewed synthetic ordinary SCH90 context"),
            new(185,0,0,0,0,"Installed Adlo action; synthetic sequence"),new(true,30,"Installed range"),
            SourceSequence:sequence,ExclusiveResponseOwnership:true);
    }
    private CombatAdloquiumPlan Plan(CombatResolutionRequest? request=null)
    {var plan=service.Prepare(request??Request(),out var result);Assert.That(plan,Is.Not.Null,result.Healing.Reason);return plan!;}
    private int Abilities()=>fake.Timeline.Rows.Count(r=>r["kind"]=="ability");
    [TestCase(false)] [TestCase(true)] public void ActualPlayerSequenceHealsAndRegistersBarrierOnceIncludingOverheal(bool injured)
    {
        if(injured)fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.Health-=10000;
        var before=target.Health;var count=Abilities();var plan=Plan();Assert.That(target.FindStatus(297),Is.Null);
        Assert.That(service.IsCurrent(plan,out var reason),Is.True,reason);
        var result=service.Apply(plan);Assert.That(result.Applied,Is.True,result.Healing.Reason+"; "+result.Barrier?.Reason);
        Assert.That(result.Healing.NominalAmount,Is.EqualTo(6401));Assert.That(result.Healing.AppliedDelta,Is.EqualTo(injured?6401:0));
        Assert.That(target.Health,Is.EqualTo(before+(injured?6401:0)));Assert.That(Abilities(),Is.EqualTo(count+1));
        Assert.That(target.FindStatus(297,game.Player!.GameObjectId),Is.Not.Null);
        Assert.That(native.TryPrepareShield(recipient,11521,100,out _,out reason),Is.True,reason);
        Assert.That(service.Apply(plan),Is.EqualTo(result));Assert.That(Abilities(),Is.EqualTo(count+1));
        Assert.That(service.Prepare(plan.Request,out var repeated),Is.Null);Assert.That(repeated,Is.EqualTo(result));
    }
    [Test] public void PendingSequenceCannotBeReboundToAnotherTargetOrAmount()
    {
        var request=Request();var plan=Plan(request);
        Assert.That(service.Prepare(request with {ExecutionId=Guid.NewGuid()},out _),Is.SameAs(plan));
        Assert.That(service.Prepare(request with {Profile=request.Profile! with {MainStat=request.Profile!.MainStat+1}},out var changed),Is.Null);
        Assert.That(changed.Healing.State,Is.EqualTo("conflict"));Assert.That(Abilities(),Is.Zero);
    }
    [TestCase("job")] [TestCase("level")] [TestCase("critical")] [TestCase("unowned-response")] [TestCase("zero-sequence")]
    public void UnsupportedContextsCannotAdmitThePrimaryHealingAlone(string change)
    {
        var request=Request();
        request=change switch{
            "job"=>request with {GlobalNumbers=new Dictionary<uint,int>{[68]=24,[72]=90}},
            "level"=>request with {GlobalNumbers=new Dictionary<uint,int>{[68]=28,[72]=80}},
            "critical"=>request with {Modifiers=request.Modifiers! with {Critical=true}},
            "unowned-response"=>request with {ExclusiveResponseOwnership=false},
            _=>request with {SourceSequence=0}};
        Assert.That(service.Prepare(request,out _),Is.Null);Assert.That(native.CaptureExactShields(),Is.Empty);Assert.That(Abilities(),Is.Zero);
    }
    [Test]public void ExistingBarrierRefusesBeforeAnyHealAndPreservesItsAmount()
    {
        var first=service.Apply(Plan());var before=target.Health;var count=Abilities();
        Assert.That(service.Prepare(Request(2),out var second),Is.Null);Assert.That(second.Healing.State,Is.EqualTo("unsupported"));
        Assert.That(target.Health,Is.EqualTo(before));Assert.That(Abilities(),Is.EqualTo(count));
        Assert.That(native.TryPrepareShield(recipient,11521,100,out _,out _),Is.True);
    }
    [Test] public void ChangedNativeHpOrGenerationInvalidatesBothEffectsBeforeEmission()
    {
        var plan=Plan();fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.Health--;
        Assert.That(service.IsCurrent(plan,out _),Is.False);Assert.That(service.Apply(plan).Healing.State,Is.EqualTo("stale"));
        Assert.That(Abilities(),Is.Zero);Assert.That(native.CaptureExactShields(),Is.Empty);
        var next=Plan(Request(2));generation++;Assert.That(service.Apply(next).Healing.ResponseEmissionStarted,Is.False);
    }
    [Test] public void PartialConfirmedHealingNeverRegistersBarrierAndNeverReplays()
    {
        var forward=new Forward(native){FailConfirm=true};service=new(catalog,native,forward);
        var plan=Plan();var result=service.Apply(plan);Assert.That(result.Healing.State,Is.EqualTo("partial"));
        Assert.That(result.Barrier?.State,Is.EqualTo("uncertain"));Assert.That(native.CaptureExactShields(),Is.Empty);
        var count=Abilities();forward.FailConfirm=false;Assert.That(service.Apply(plan),Is.EqualTo(result));Assert.That(Abilities(),Is.EqualTo(count));
        Assert.That(native.TryPrepareShield(recipient,0,100,out _,out _),Is.False);
    }
    [Test]public void ShieldAppearingAfterEmissionBlocksDeliveryWithoutRepeatingHealing()
    {
        var forward=new Forward(native){AfterEmit=()=>target.AddStatus(2609,30,sourceObject:game.Player!.GameObjectId)};
        service=new(catalog,native,forward);var result=service.Apply(Plan());
        Assert.That(result.Healing.State,Is.EqualTo("applied"));Assert.That(result.Barrier?.State,Is.EqualTo("uncertain"));
        Assert.That(target.FindStatus(297,game.Player!.GameObjectId),Is.Null);Assert.That(target.FindStatus(2609,game.Player.GameObjectId),Is.Not.Null);
    }
    [Test]public void DescriptionMutationCannotUseThePrivatePrimaryResolver()
    {
        catalog.TryGet(185,out var action);Assert.That(CombatAdloquiumService.ReviewedDefinition(action),Is.True);
        var effect=action!.Effects[0];var changed=action with {Effects=[effect with {Source=effect.Source with {RawExpression=effect.Source.RawExpression+"unreviewed"}}]};
        Assert.That(CombatAdloquiumService.ReviewedDefinition(changed),Is.False);
        Assert.Throws<ArgumentException>(()=>new CombatAdloquiumService(new CombatActionCatalog([changed]),native));
        var ordinary=new CombatResolutionService(catalog,native);
        Assert.That(ordinary.Prepare(Request(),out var blocked),Is.Null);Assert.That(blocked.Reason,Does.Contain("unreviewed"));
    }
    [Test]public void CallerCannotMutateTheAdmittedPrimaryCatalogAfterConstruction()
    {
        catalog.TryGet(185,out var action);action!.Effects[0]=action.Effects[0] with {PotencyExpression="9999"};
        Assert.That(service.Apply(Plan()).Healing.NominalAmount,Is.EqualTo(6401));
    }
}
