using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatDsrHealerSupportTests
{
    private sealed class FailConfirmation(OwnedWorldCombatTransport inner):ICombatDsrHealerSupportTransport,ICombatJobStateTransport
    {
        public bool IsFrameworkThread=>inner.IsFrameworkThread;public bool Ready=>inner.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>inner.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData action)=>inner.Emit(source,action);
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>inner.ApplyDamage(target,amount,action);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>inner.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)=>throw new InvalidOperationException("Injected Benison native acknowledgement failure.");
        public bool AddPeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)=>inner.AddPeriodicStatus(source,target,status,duration);
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source,CombatActorToken target,ushort status)=>inner.PeriodicStatusState(source,target,status);
        public void RemovePeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status)=>inner.RemovePeriodicStatus(source,target,status);
        public void PresentPeriodicTick(CombatActorToken target,uint amount,bool healing)=>inner.PresentPeriodicTick(target,amount,healing);
        public double LayeredWorldTime=>inner.LayeredWorldTime;
        public CombatLayeredRecipientModifiers ReadLayeredModifiers(CombatActorToken target)=>inner.ReadLayeredModifiers(target);
        public CombatNativeLayeredBarrierPlan? PrepareLayeredBarrier(CombatActorToken source,CombatActorToken target,string job,uint action,int level,uint amount,int stacks,double remaining,Guid execution,CombatConfirmedShieldBreak? renewal,out string reason)
            =>inner.PrepareLayeredBarrier(source,target,job,action,level,amount,stacks,remaining,execution,renewal,out reason);
        public CombatLayeredBarrierCommit CommitLayeredBarrier(CombatNativeLayeredBarrierPlan plan,CombatResolutionResult? release)=>inner.CommitLayeredBarrier(plan,release);
        public bool LayeredBarrierCurrent(CombatActorToken source,CombatActorToken target,Guid execution,ushort status)=>inner.LayeredBarrierCurrent(source,target,execution,status);
        public bool LayeredCounterCurrent(CombatActorToken source,CombatActorToken target,ushort counter,int stacks)=>inner.LayeredCounterCurrent(source,target,counter,stacks);
        public void RetireLayeredBarrier(CombatActorToken source,CombatActorToken target,Guid execution,ushort status,ushort counter)=>inner.RetireLayeredBarrier(source,target,execution,status,counter);
        public CombatNativeDsrBenisonPlan? PrepareDsrBenison(CombatActorToken source,CombatActorToken target,string profile,int level,uint amount,double remaining,Guid execution,out string reason)
            =>inner.PrepareDsrBenison(source,target,profile,level,amount,remaining,execution,out reason);
        public CombatDsrBenisonCommit CommitDsrBenison(CombatNativeDsrBenisonPlan plan,CombatResolutionResult release)=>inner.CommitDsrBenison(plan,release);
        public void SynchronizeJobState(CombatActorToken source,string job,JsonElement state,CombatJobNativeData data,IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friendly)
            =>inner.SynchronizeJobState(source,job,state,data,enemies,friendly);
        public void ClearJobState(CombatActorToken source)=>inner.ClearJobState(source);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;private OwnedWorldCombatTransport owned=null!;
    private SimPartyNpc caster=null!,first=null!,second=null!;private CombatActorToken source=null!,a=null!,b=null!,enemy=null!;
    private CombatJobNativeData data=null!;private readonly List<CombatJobModelBridge> models=[];private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var member in game.World.Party.AllMembers()){if(member is SimPartyNpc npc)npc.AiEnabled=false;member.SetPosition(Vector3.Zero);}
        caster=(SimPartyNpc)game.World.Party.Get(0)!;first=(SimPartyNpc)game.World.Party.Get(1)!;second=(SimPartyNpc)game.World.Party.Get(2)!;
        fake.BattleCharas.Find(caster.EntityId)!.ClassJob=24;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        owned.TryBind(caster,out var s);source=s!;owned.TryBind(first,out var x);a=x!;owned.TryBind(second,out var y);b=y!;
        owned.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable),out var e);enemy=e!;
        engine=new();data=CombatJobNativeData.LoadEmbedded();
    }
    [TearDown]public void Stop(){foreach(var model in models)model.Dispose();models.Clear();engine.Dispose();game.Dispose();results.Clear();}
    private CombatJobModelBridge Model(string? selection=CombatDsrHealerSupportRules.Profile90,int level=90,string job="WHM",ICombatResolutionTransport? transport=null,bool numeric=true)
    {
        var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==job);fake.BattleCharas.Find(caster.EntityId)!.ClassJob=(byte)identity.JobId;
        NpcCombatPresets.TryGet(identity.JobId,out var preset);
        var attributes=new CombatHitAttributes(2000,1500,preset!.Profile.Determination,preset.SkillSpeed,preset.SpellSpeed);
        var model=new CombatJobModelBridge(engine.Dispatch,transport??owned,data.Action,results.Add,"dsr-whm-"+models.Count,job,source,preset.Profile with{Level=level},preset.Action.Formula,
            new{criticalHit=attributes.CriticalHit,directHit=attributes.DirectHit,determination=attributes.Determination,skillSpeed=attributes.SkillSpeed,spellSpeed=attributes.SpellSpeed,procMode="Never"},data,
            hitSettlement:numeric&&level==90?new(CombatHitSettlement.Level90,attributes,()=>new(.999m,.999m,1)):null,dsrHealerSupportProfile:selection);
        model.SetFriendlyParty([source,a,b]);models.Add(model);return model;
    }
    private static void Press(CombatJobModelBridge model,string key,string sequence,CombatActorToken target,bool complete=true)
    {
        Assert.That(model.Press(key,sequence,[target],true,true,[target]),Is.True,model.Failure);
        if(complete)Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);
    }
    private void Step(CombatJobModelBridge model,double seconds)
    {
        for(var elapsed=0d;elapsed<seconds-1e-7;){var dt=Math.Min(.05,seconds-elapsed);elapsed+=dt;
            fake.Frame((float)dt,d=>{game.Events.Advance(d);game.World.Tick(d);});model.Advance(dt);}
    }
    private JsonElement[] Shields()=>owned.CaptureExactShields().Select(row=>JsonSerializer.SerializeToElement(row)).ToArray();
    private uint Shield(CombatActorToken token)=>Shields().Where(r=>r.GetProperty("TargetEntityId").GetUInt32()==token.EntityId&&r.GetProperty("StatusId").GetUInt16()==1218).Select(r=>r.GetProperty("RemainingHp").GetUInt32()).SingleOrDefault();
    private int Releases(uint action)=>fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==action);
    private static JsonElement Benison(CombatJobModelBridge model,string origin)=>model.Snapshot.GetProperty("dsrBenisons").EnumerateArray().Single(r=>r.GetProperty("origin").GetString()==origin);
    private uint Plume(SimPartyNpc actor)=>IncomingDamage.Taken(actor,DragonsongNumbers.Unmitigated("P6",27945)!.Value,DamageKind.Magic,new Rng(77),true,includeShields:false);

    [Test]public void BenisonRequiresOriginalApplicationAndNativeReceiptWithoutHealingTheRecipient()
    {
        var model=Model();var hp=first.Health;Press(model,"DIVINE_BENISON","one",a,false);Step(model,1);
        Assert.That(Shield(a),Is.Zero);Assert.That(Releases(7432u),Is.Zero);
        Assert.That(model.CompleteInput("one"),Is.True,model.Failure);Assert.That(model.Faulted,Is.False,model.Failure);
        var row=Benison(model,"one");NpcCombatPresets.TryGet(24u,out var preset);
        var baseline=CombatSourceHealingCalculator.Calculate(500,preset!.Profile);
        var expected=(uint)decimal.Floor(baseline.Baseline*row.GetProperty("shieldPotency").GetDecimal()/500);
        Assert.That(Shield(a),Is.EqualTo(expected));
        Assert.That(row.GetProperty("base").GetInt32(),Is.EqualTo(500));Assert.That(row.GetProperty("start").GetDouble(),Is.EqualTo(.8).Within(.001));
        Assert.That(row.GetProperty("end").GetDouble(),Is.EqualTo(15.8).Within(.001));
        Assert.That(Shield(a),Is.GreaterThan(0));Assert.That(Shield(source),Is.Zero);Assert.That(first.Health,Is.EqualTo(hp));
        Assert.That(first.FindStatus(1218,caster.GameObjectId)!.RemainingTime,Is.EqualTo(14.8).Within(.02));
        Assert.That(results.Single().ShieldRemaining,Is.EqualTo(Shield(a)));Assert.That(results.Single().GlobalSequence,Is.GreaterThan(0));
        Assert.That(model.CompleteInput("one"),Is.True);Assert.That(Releases(7432u),Is.EqualTo(1));
    }
    [Test]public void CompleteBeforePointEightSecondsCannotPublishAnEarlyShield()
    {
        var model=Model();Press(model,"DIVINE_BENISON","one",a);Step(model,.79);Assert.That(Shield(a),Is.Zero);Assert.That(Releases(7432u),Is.Zero);
        Step(model,.02);Assert.That(Shield(a),Is.GreaterThan(0));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void TwoOriginalChargesBindTwoIndependentRecipientsAndAquaveilDoesNotMoveEitherShield()
    {
        var model=Model();Press(model,"DIVINE_BENISON","one",a);Step(model,1);var firstAmount=Shield(a);
        Press(model,"DIVINE_BENISON","two",b);Step(model,1);Assert.That(Shield(a),Is.EqualTo(firstAmount));Assert.That(Shield(b),Is.GreaterThan(0));
        var two=Shields();Assert.That(two,Has.Length.EqualTo(2));Assert.That(two.All(r=>r.GetProperty("SourceEntityId").GetUInt32()==source.EntityId),Is.True);
        Assert.That(two.Select(r=>r.GetProperty("OriginalBarrierExecution").GetGuid()).Distinct().Count(),Is.EqualTo(2));
        Assert.That(model.Actions(7432u).Single(r=>r.Key=="DIVINE_BENISON").Ready,Is.False,"Both original 30s charges are spent.");
        var bare=Plume(second);Press(model,"AQUAVEIL","aqua",b);Step(model,.7);
        Assert.That(second.FindStatus(2708,caster.GameObjectId),Is.Not.Null);Assert.That(caster.FindStatus(2708,caster.GameObjectId),Is.Null);Assert.That(first.FindStatus(2708,caster.GameObjectId),Is.Null);
        Assert.That(Plume(second),Is.EqualTo(bare*.85).Within(2));Assert.That(Shield(a),Is.EqualTo(firstAmount));Assert.That(Shield(b),Is.GreaterThan(0));
        Step(model,7.95);Assert.That(second.FindStatus(2708,caster.GameObjectId),Is.Null);
    }
    [TestCase("DIVINE_BENISON",7432u,false)] [TestCase("DIVINE_BENISON",7432u,true)]
    [TestCase("AQUAVEIL",25861u,false)] [TestCase("AQUAVEIL",25861u,true)]
    [TestCase("TEMPERANCE",16536u,false)] [TestCase("TEMPERANCE",16536u,true)]
    public void CancelledUnconfirmedSourceAbilityCannotPublishOrRefund(string key,uint action,bool afterSource)
    {
        var model=Model();var recipient=key=="TEMPERANCE"?source:a;Press(model,key,"cancel",recipient,false);if(afterSource)Step(model,1);
        var cooldowns=model.Snapshot.GetProperty("cooldowns").GetRawText();Assert.That(model.CancelInput("cancel"),Is.True);
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(cooldowns));model.CompleteInput("cancel");Step(model,1);
        Assert.That(Releases(action),Is.Zero);Assert.That(Shields(),Is.Empty);Assert.That(model.ConfirmedGrants(),Is.Empty);
        Assert.That(first.FindStatus(2708,caster.GameObjectId),Is.Null);Assert.That(caster.FindStatus(1872,caster.GameObjectId),Is.Null);
    }
    [TestCase(false)] [TestCase(true)]public void SourceOrTargetDeathRetiresShieldAndCannotRematerializeOnRevival(bool owner)
    {
        var model=Model();Press(model,"DIVINE_BENISON","one",a);Step(model,1);Assert.That(Shield(a),Is.GreaterThan(0));
        var actor=owner?caster:first;var native=fake.BattleCharas.Find(actor.EntityId)!;var hp=native.Health;native.Health=0;Step(model,.1);native.Health=hp;
        Step(model,1);Assert.That(Shields(),Is.Empty);Assert.That(Releases(7432u),Is.EqualTo(1));
    }
    [TestCase(false)] [TestCase(true)]public void ObservedDeathBeforeOriginalApplicationCannotGrantAfterRevival(bool owner)
    {
        var model=Model();Press(model,"DIVINE_BENISON","one",a);
        var actor=owner?caster:first;var native=fake.BattleCharas.Find(actor.EntityId)!;var hp=native.Health;native.Health=0;Step(model,.1);native.Health=hp;
        Step(model,1);Assert.That(Shields(),Is.Empty);Assert.That(Releases(7432u),Is.Zero);
    }
    [Test]public void ActualIncomingSettlementConsumesTheExactShieldAndNoResourceTickRecreatesIt()
    {
        var model=Model();Press(model,"DIVINE_BENISON","one",a);Step(model,1);var amount=Shield(a);
        var fixture=IncomingDamageCalculatorTests.Fixture(a.EntityId,a.GameObjectId);
        var incoming=fixture with{Base=fixture.Base! with{AmountBeforeTargetDefense=amount*8+1000},ShieldAmount=amount,ShieldSource="Confirmed original 500-potency Benison fixture"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,a,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming fixture"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:incoming);
        var result=new CombatResolutionService(new CombatActionCatalog([]),owned).Resolve(request);
        Assert.That(result.State,Is.EqualTo("applied"),result.Reason);Assert.That(result.ShieldAbsorbed,Is.EqualTo(amount));
        Step(model,1);Assert.That(Shields(),Is.Empty);Assert.That(Releases(7432u),Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void FrozenRecipientHealingModifierChangesOnlyThatRecipientsOriginalPotencyShield()
    {
        first.AddStatus(2622,10,1,true,caster.GameObjectId);first.Tick(0);
        var model=Model();Press(model,"DIVINE_BENISON","buffed",a);Step(model,1);Press(model,"DIVINE_BENISON","plain",b);Step(model,1);
        var buffed=Benison(model,"buffed");var plain=Benison(model,"plain");
        Assert.That(buffed.GetProperty("critical").GetBoolean(),Is.False);Assert.That(plain.GetProperty("critical").GetBoolean(),Is.False);
        Assert.That(buffed.GetProperty("shieldPotency").GetDouble(),Is.EqualTo(plain.GetProperty("shieldPotency").GetDouble()*1.2).Within(.001));
        Assert.That(Shield(a),Is.EqualTo(Shield(b)*1.2).Within(2));
    }
    [Test]public void ExistingSameRecipientBenisonIsPreservedWhenUnreviewedReplacementIsRejected()
    {
        var model=Model();Press(model,"DIVINE_BENISON","first",a);Step(model,1);var amount=Shield(a);
        Press(model,"DIVINE_BENISON","second",a);Step(model,1);
        Assert.That(Shield(a),Is.EqualTo(amount));Assert.That(model.RejectedBarriers,Is.EqualTo(1));Assert.That(Releases(7432u),Is.EqualTo(1));
        Assert.That(model.DsrHealerSupportReason,Does.Contain("replacement"));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void NativeAcknowledgementFailureCannotRegisterShieldOrReplayTheAction()
    {
        var model=Model(transport:new FailConfirmation(owned));Press(model,"DIVINE_BENISON","one",a);
        for(var step=0;step<20&&!model.Faulted;step++)Step(model,.05);
        Assert.That(model.Faulted,Is.True);Assert.That(model.Failure,Does.Contain("Injected Benison native acknowledgement failure."));
        Assert.That(Shields(),Is.Empty);Assert.That(Releases(7432u),Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(()=>model.Advance(1));Assert.That(Releases(7432u),Is.EqualTo(1));
    }
    [Test]public void OriginalTimerAndDisposalRemoveOnlyThisSourcesBenisons()
    {
        var model=Model();Press(model,"DIVINE_BENISON","one",a);Step(model,1);Press(model,"DIVINE_BENISON","two",b);Step(model,14.75);
        Assert.That(Shield(a),Is.GreaterThan(0));Step(model,.1);Assert.That(Shield(a),Is.Zero);Assert.That(Shield(b),Is.GreaterThan(0));
        model.Dispose();Assert.That(Shields(),Is.Empty);
    }
    [Test]public void SelectedOverrideMapsOnlyAquaveilAndLeavesGenericBenisonUnmapped()
    {
        var selected=data.WithDsrHealerSupport90("WHM",90,CombatDsrHealerSupportRules.Profile90);
        Assert.That(selected.Status("WHM","AQUAVEIL"),Is.EqualTo(2708));Assert.That(data.Status("WHM","AQUAVEIL"),Is.Null);
        Assert.That(selected.Status("WHM","DIVINE_BENISON"),Is.Null);Assert.That(data.Status("WHM","DIVINE_BENISON"),Is.Null);
        Assert.That(selected.MappedStatuses,Is.EqualTo(data.MappedStatuses+1));
    }
    [TestCase(70)] [TestCase(80)] [TestCase(100)]public void SelectedProfileRejectsOtherLevels(int level)=>Assert.Throws<InvalidOperationException>(()=>Model(level:level));
    [Test]public void SelectedProfileRejectsOtherJobVersionAndNonnumericalSource()
    {
        Assert.Throws<InvalidOperationException>(()=>Model(job:"SCH"));Assert.Throws<InvalidOperationException>(()=>Model(selection:"another-profile"));
        Assert.Throws<InvalidOperationException>(()=>Model(numeric:false));
    }
    [TestCase(70)] [TestCase(80)] [TestCase(90)] [TestCase(100)]public void UnselectedLevelsKeepOriginalResourcesAndNoNewStateOrShield(int level)
    {
        var model=Model(selection:null,level:level,numeric:false);Press(model,"DIVINE_BENISON","old",a);Step(model,1);
        Assert.That(model.DsrHealerSupportProfile,Is.Null);Assert.That(model.Snapshot.TryGetProperty("dsrBenisons",out _),Is.False);Assert.That(Shields(),Is.Empty);
        Assert.That(model.Resource("DIVINE_BENISON"),Is.EqualTo(1));Assert.That(Releases(7432u),Is.EqualTo(1));
    }
}
