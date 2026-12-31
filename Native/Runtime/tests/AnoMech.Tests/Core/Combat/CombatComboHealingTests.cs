using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class CombatComboHealingTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatConditionalHealingTransport,ICombatHealerBarrierTransport,ICombatComboBarrierTransport,ICombatShieldCopyAssessmentTransport,ICombatDamageAdmissionTransport
    {
        public readonly List<ActionEffectData> Releases=[];public byte? FailConfirmIndex;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>owned.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken token,ActionEffectData action){Releases.Add(action);return owned.Emit(token,action);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyDamage(CombatActorToken source,CombatActorToken target,uint amount,uint action,Guid execution)=>owned.ApplyDamage(source,target,amount,action,execution);
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>owned.QuoteDamage(source,target,action,category);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>owned.DamageQuoteCurrent(quote);
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid execution)=>owned.ApplyAdmittedDamage(quote,amount,execution);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)
        {if(index==FailConfirmIndex)throw new InvalidOperationException("Injected composite native confirmation fault");owned.Confirm(target,sequence,index,health);}
        public CombatNativeHealerBarrierPlan? PrepareHealerBarrier(CombatActorToken from,CombatActorToken to,uint job,uint action,int level,uint amount,bool crit,bool et,out string reason,Guid? execution=null)
            =>owned.PrepareHealerBarrier(from,to,job,action,level,amount,crit,et,out reason,execution);
        public CombatNativeHealerBarrierPlan? PrepareComboBarrier(CombatActorToken from,uint action,int level,uint amount,bool crit,Guid execution,out string reason)
            =>owned.PrepareComboBarrier(from,action,level,amount,crit,execution,out reason);
        public CombatHealerBarrierCommit CommitHealerBarrier(CombatNativeHealerBarrierPlan plan,CombatResolutionResult receipt)=>owned.CommitHealerBarrier(plan,receipt);
        public CombatShieldCopyAssessment AssessShieldCopy(CombatActorToken from,CombatActorToken to,uint action,int level)=>owned.AssessShieldCopy(from,to,action,level);
        public CombatShieldCopyAssessment CommitShieldCopy(CombatActorToken from,CombatActorToken to,uint action,int level,Guid original)=>owned.CommitShieldCopy(from,to,action,level,original);
        public bool CanAttachHealingStatus(CombatActorToken from,CombatActorToken to,ushort status,out string reason)=>owned.CanAttachHealingStatus(from,to,status,out reason);
        public bool AttachHealingStatus(CombatActorToken from,CombatActorToken to,ushort status,float duration)=>owned.AttachHealingStatus(from,to,status,duration);
        public bool AddPeriodicStatus(CombatActorToken from,CombatActorToken to,ushort status,float duration)=>owned.AddPeriodicStatus(from,to,status,duration);
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken from,CombatActorToken to,ushort status)=>owned.PeriodicStatusState(from,to,status);
        public void RemovePeriodicStatus(CombatActorToken from,CombatActorToken to,ushort status)=>owned.RemovePeriodicStatus(from,to,status);
        public void PresentPeriodicTick(CombatActorToken target,uint amount,bool healing)=>owned.PresentPeriodicTick(target,amount,healing);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc actor=null!,other=null!;private SimEnemy enemyActor=null!;private CombatActorToken source=null!,enemy=null!,recipient=null!;
    private readonly List<CombatResolutionResult> results=[];
    private string sourceJob="GNB";
    [SetUp]public void Setup()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        actor=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        enemyActor=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);
        actor.Proxy!.SetPos(enemyActor.Proxy!.Position+new Vector3(2,0,0),0);other.Proxy!.SetPos(actor.Proxy.Position+new Vector3(2,0,0),0);
        fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.ClassJob=37;var native=fake.BattleCharas.ActorAt(actor.Proxy.Slot)!;native.MaxHealth=1000000;native.Health=500000;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);
        owned.TryBind(actor,out var a);source=a!;owned.TryBind(enemyActor,out var b);enemy=b!;owned.TryBind(other,out var c);recipient=c!;
        sourceJob="GNB";engine=new();Create();
    }
    private void Create(bool critical=false,bool local=false, bool configured=false)
    {
        NpcCombatPresets.TryGet(CombatJobCatalog.Jobs.Single(j=>j.Key==sourceJob).JobId,out var preset);var data=CombatJobNativeData.LoadEmbedded();
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} info?info with{Range=info.Range<0?3:info.Range,
            AttackType=info.AttackType==0&&info.CanTargetHostile?(byte)1:info.AttackType}:null;
        CombatHitSettlementContext? settlement = null;
        if (configured)
        {
            preset = CombatConfiguredPartyAttributes.ComposeNpc(preset!, [21, 19, 24, 28, 34, 22, 23, 25]);
            var stats = new CombatHitAttributes(preset.CriticalHit, preset.DirectHit, preset.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
            settlement = new(CombatHitSettlement.Level90, stats, () => new CombatHitRolls(0, 0, 1));
        }
        model=new(engine.Dispatch,transport,Metadata,results.Add,"combo-heal",sourceJob,source,preset!.Profile,preset.Action.Formula,
            configured ? new { procMode = "Never", criticalHit = preset.CriticalHit, directHit = preset.DirectHit,
                determination = preset.Profile.Determination, skillSpeed = preset.SkillSpeed, spellSpeed = preset.SpellSpeed } :
                (object)new { procMode = critical ? "Always" : "Never" }, data, local, hitSettlement: settlement);
        model.SetFriendlyParty([source,recipient]);
    }
    [TearDown]public void Stop(){model.Dispose();engine.Dispose();game.Dispose();results.Clear();}
    private void Press(string key,string sequence,ushort native=0,bool complete=true,bool healing=false,CombatActorToken? target=null)
    {
        Assert.That(model.Press(key,sequence,[target??enemy],healing,true,nativeSequence:native),Is.True,model.Failure);
        if(complete)Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);
    }
    private void BeginCombo(bool complete=true,ushort native=0)
    {Press("KEEN_EDGE","start",native==0?(ushort)0:(ushort)(native-1));model.Advance(3);results.Clear();transport.Releases.Clear();Press("BRUTAL_SHELL","combo",native,complete);}
    private uint Shield(CombatActorToken? target=null)=>owned.CaptureExactShields().Select(value=>JsonSerializer.SerializeToElement(value)).Single(r=>r.GetProperty("StatusId").GetUInt32()==1898&&r.GetProperty("TargetEntityId").GetUInt32()==(target??source).EntityId).GetProperty("RemainingHp").GetUInt32();
    [TestCase(false)] [TestCase(true)]public void ComboDamageHealingAndNominalShieldShareOneReleaseAndFrozenCritical(bool critical)
    {
        if(critical){model.Dispose();Create(true);}BeginCombo();var before=actor.Health;var enemyBefore=enemyActor.Health;
        model.Advance(1.069);Assert.That(transport.Releases,Is.Empty);Assert.That(actor.Health,Is.EqualTo(before));model.Advance(.002);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Has.Count.EqualTo(1));
        Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(2));Assert.That(enemyActor.Health,Is.LessThan(enemyBefore));
        var heal=results.Single(r=>r.TargetEntityId==source.EntityId);Assert.That(actor.Health-before,Is.EqualTo(heal.AppliedDelta));
        Assert.That(heal.NominalAmount,Is.EqualTo(Shield()));Assert.That(heal.CalculationSteps!["sourceCritical"],Is.EqualTo(critical?1:0));
        Assert.That(actor.FindStatus(1898,actor.GameObjectId),Is.Not.Null);Assert.That(other.FindStatus(1898,actor.GameObjectId),Is.Null);
        Assert.That(actor.FindStatus(1898,actor.GameObjectId)!.RemainingTime,Is.EqualTo(30).Within(.01));
    }
    [Test]public void DeniedHostileComboPreservesExistingSourceDerivedRecoveryAndOneCompositeResponse()
    {
        owned.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"No eye permit","combo-denied");
        var enemyBefore=enemyActor.Health;var before=actor.Health;BeginCombo();model.Advance(1.071);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemyActor.Health,Is.EqualTo(enemyBefore));Assert.That(actor.Health,Is.GreaterThan(before));
        Assert.That(transport.Releases,Has.Count.EqualTo(1));var response=transport.Releases.Single();Assert.That(response.Targets,Has.Count.EqualTo(2));
        Assert.That(response.Targets![0].Effects!.Any(e=>e.Type==7),Is.True);Assert.That(response.Targets[0].Effects!.Any(e=>e.Type==3),Is.False);
        Assert.That(response.Targets[1].Effects!.Any(e=>e.Type==4),Is.True);Assert.That(Shield(),Is.GreaterThan(0));
        Assert.That(results.Any(r=>r.State=="applied"&&r.TargetEntityId==enemy.EntityId),Is.False);Assert.That(results.Any(r=>r.State=="denied"),Is.True);
    }
    [Test]public void NonComboBrutalShellHasOnlyOriginalDamage()
    {
        Press("BRUTAL_SHELL","plain");model.Advance(1.071);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(actor.Health,Is.EqualTo(500000));Assert.That(owned.CaptureExactShields(),Is.Empty);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(1));
    }
    [Test]public void FullOverhealStillRegistersNominalShieldAndDuplicateCompletionCannotReplay()
    {
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health=1000000;BeginCombo();model.Advance(1.071);
        var heal=results.Single(r=>r.TargetEntityId==source.EntityId);Assert.That(heal.AppliedDelta,Is.Zero);Assert.That(Shield(),Is.EqualTo(heal.NominalAmount));
        model.CompleteInput("combo");model.Advance(.1);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void ExistingShieldRefusesOnlyTheNewBarrierAndPreservesComboHealing()
    {
        Assert.That(owned.RegisterExactShield(source,source,1457,7777,30,"Explicit existing shield fixture",out var reason),Is.True,reason);
        BeginCombo();model.Advance(1.071);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(actor.Health,Is.GreaterThan(500000));
        Assert.That(actor.FindStatus(1457,actor.GameObjectId),Is.Not.Null);Assert.That(actor.FindStatus(1898,actor.GameObjectId),Is.Null);
        Assert.That(model.RejectedBarriers,Is.EqualTo(1));Assert.That(owned.CaptureExactShields(),Has.Length.EqualTo(1));
    }
    [TestCase((byte)0)] [TestCase((byte)1)]public void NativePartialFailureNeverRegistersOrReplaysShield(byte failIndex)
    {
        BeginCombo();transport.FailConfirmIndex=failIndex;model.Advance(1.071);Assert.That(model.Faulted,Is.True);
        Assert.That(owned.CaptureExactShields(),Is.Empty);Assert.That(transport.Releases,Has.Count.EqualTo(1));
        Assert.That(results.Any(r=>r.State=="partial"),Is.True);Assert.Throws<InvalidOperationException>(()=>model.Advance(.1));
    }
    [TestCase(false)] [TestCase(true)]public void PendingCompletionWaitsOrCancellationSuppressesTheEntireComposite(bool cancel)
    {
        BeginCombo(complete:false);model.Advance(1.071);Assert.That(transport.Releases,Is.Empty);
        if(cancel){model.CancelInput("combo");model.Advance(1);Assert.That(actor.Health,Is.EqualTo(500000));Assert.That(owned.CaptureExactShields(),Is.Empty);}
        else{model.CompleteInput("combo");Assert.That(Shield(),Is.GreaterThan(0));Assert.That(transport.Releases,Has.Count.EqualTo(1));}
    }
    [Test]public void DepartedHostileCancelsCompositeRatherThanHealingWithoutItsNativeHit()
    {
        BeginCombo();fake.BattleCharas.ActorAt(enemyActor.Proxy!.Slot)!.Health=0;model.Advance(1.071);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Is.Empty);Assert.That(actor.Health,Is.EqualTo(500000));
    }
    [Test]public void ActualPlayerRequestSequenceAppearsOnlyOnSingleCompositeRelease()
    {
        model.Dispose();var player=game.World.Party.Player!;player.Proxy!.SetPos(actor.Proxy!.Position,0);
        fake.BattleCharas.Player.ClassJob=37;owned.TryBind(player,out var token);source=token!;Create(local:true);
        BeginCombo(native:62);model.Advance(1.071);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().SourceSequence,Is.EqualTo(62));
        Assert.That(Shield(),Is.GreaterThan(0));
    }
    [Test]public void CorundumCopiesRemainingBalanceOnlyOnceAfterConfirmation()
    {
        BeginCombo();model.Advance(1.071);var initial=Shield();HitShield(true);var remaining=Shield();
        var assessment=owned.AssessShieldCopy(source,recipient,25758,90);
        Assert.That(assessment.State,Is.EqualTo("ready"));Assert.That(assessment.InitialHp,Is.EqualTo(initial));
        Assert.That(assessment.RemainingHp,Is.EqualTo(remaining));Assert.That(remaining,Is.LessThan(initial));
        var before=other.Health;model.Advance(1);Press("HEART_OF_CORUNDUM","heart",healing:true,target:recipient);model.Advance(.619);
        Assert.That(other.FindStatus(1898,actor.GameObjectId),Is.Null);model.Advance(.002);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.ShieldCopyAssessment!.State,Is.EqualTo("registered"));
        Assert.That(other.FindStatus(2685,actor.GameObjectId),Is.Not.Null);Assert.That(other.Health,Is.EqualTo(before));
        Assert.That(other.FindStatus(1898,actor.GameObjectId)!.RemainingTime,Is.EqualTo(30).Within(.01));
        Assert.That(Shield(recipient),Is.EqualTo(remaining));Assert.That(Shield(),Is.EqualTo(remaining));
        Assert.That(owned.TryPrepareShield(recipient,remaining,remaining,out var plan,out var reason),Is.True,reason);
        owned.ShieldBroken+=receipt=>model.ObserveShieldBroken(receipt);
        var execution=Guid.NewGuid();Assert.That(owned.ConsumeShield(execution,plan!,out reason),Is.True,reason);
        owned.ConfirmShieldConsumption(execution,plan!);model.Advance(.1);
        Assert.That(other.FindStatus(1898,actor.GameObjectId),Is.Null);Assert.That(Shield(),Is.EqualTo(remaining));
        Assert.That(model.Resource("BRUTAL_SHELL"),Is.EqualTo(1));
    }
    [Test]public void FailedCorundumConfirmationLeavesOnlyTheOriginalShield()
    {
        BeginCombo();model.Advance(2);var amount=Shield();Press("HEART_OF_CORUNDUM","heart",healing:true,target:recipient);
        transport.FailConfirmIndex=0;Assert.Throws<InvalidOperationException>(()=>model.Advance(.621));
        Assert.That(other.FindStatus(1898,actor.GameObjectId),Is.Null);Assert.That(Shield(),Is.EqualTo(amount));
    }
    [TestCase(16161u,70)] [TestCase(25758u,100)]
    public void CopyRequiresCurrentDonorAndPreservesOtherRecipientShields(uint action,int level)
    {
        BeginCombo();model.Advance(1.071);var amount=Shield();
        Assert.That(owned.AssessShieldCopy(source,source,action,level).State,Is.EqualTo("unsupported"));
        Assert.That(owned.AssessShieldCopy(source,recipient,action,67).State,Is.EqualTo("unsupported"));
        other.Proxy!.SetPos(actor.Proxy!.Position+new Vector3(50,0,0),0);
        Assert.That(owned.AssessShieldCopy(source,recipient,action,level).Reason,Does.Contain("range"));
        other.Proxy.SetPos(actor.Proxy.Position+new Vector3(2,0,0),0);
        Assert.That(owned.RegisterExactShield(source,recipient,1457,7000,30,"Explicit recipient shield fixture",out var reason),Is.True,reason);
        var donor=owned.AssessShieldCopy(source,recipient,action,level).OriginalBarrierExecution!.Value;
        Assert.That(owned.CommitShieldCopy(source,recipient,action,level,Guid.NewGuid()).State,Is.EqualTo("rejected"));
        Assert.That(owned.CommitShieldCopy(source,recipient,action,level,donor).State,Is.EqualTo("registered"));
        Assert.That(owned.AssessShieldCopy(source,recipient,action,level).Reason,Does.Contain("preserved"));
        Assert.That(owned.TryPrepareShield(recipient,amount+7000,amount,out var plan,out reason),Is.True,reason);
        Assert.That(owned.ConsumeShield(Guid.NewGuid(),plan!,out reason),Is.True,reason);
        Assert.That(other.FindStatus(1457,actor.GameObjectId),Is.Not.Null);Assert.That(other.FindStatus(1898,actor.GameObjectId),Is.Null);
        Assert.That(Shield(),Is.EqualTo(amount));
    }
    private CombatResolutionResult HitShield(bool partial)
    {
        var shield=Shield();var input=IncomingDamageCalculatorTests.Fixture(source.EntityId,source.GameObjectId);
        input=input with{Base=input.Base! with{AmountBeforeTargetDefense=partial?shield*2:shield*8+1000},ShieldAmount=shield,ShieldSource="Confirmed combo shield fixture"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,source,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        var result=new CombatResolutionService(new CombatActionCatalog([]),owned).Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);return result;
    }
    [Test]public void NativeConfirmedDepletionRetiresOnlyItsSourceFlagAndNeverReplaysHeal()
    {
        BeginCombo();model.Advance(1.071);var original=Shield();var receipts=new List<CombatConfirmedShieldBreak>();
        owned.ShieldBroken+=receipt=>{receipts.Add(receipt);model.ObserveShieldBroken(receipt);};HitShield(true);
        Assert.That(Shield(),Is.LessThan(original));Assert.That(model.Resource("BRUTAL_SHELL"),Is.EqualTo(1));Assert.That(receipts,Is.Empty);
        var assessment=owned.AssessShieldCopy(source,recipient,25758,90);Assert.That(assessment.InitialHp,Is.EqualTo(original));Assert.That(assessment.RemainingHp,Is.EqualTo(Shield()));
        HitShield(false);Assert.That(receipts,Has.Count.EqualTo(1));Assert.That(model.Resource("BRUTAL_SHELL"),Is.Zero);
        Assert.That(model.ObserveShieldBroken(receipts.Single()),Is.False);Assert.That(model.ConfirmedShieldBreaks,Is.EqualTo(1));
        Assert.That(owned.CaptureExactShields(),Is.Empty);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void NaturalExpiryRetiresNativeShieldWithoutCreatingBreakOrAnotherHealing()
    {
        BeginCombo();model.Advance(1.071);var before=actor.Health;actor.Tick(30.1f);model.Advance(30);model.Advance(.1);
        Assert.That(model.Resource("BRUTAL_SHELL"),Is.Zero);Assert.That(owned.CaptureExactShields(),Is.Empty);
        Assert.That(actor.Health,Is.EqualTo(before));Assert.That(model.ConfirmedShieldBreaks,Is.Zero);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    private void SwitchJob(string job,bool critical=false)
    {
        model.Dispose();sourceJob=job;fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=(byte)CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId;Create(critical);
    }
    [TestCase("WAR","HEAVY_SWING","MAIM","STORMS_PATH",42u,"BEAST_GAUGE",1.52,false)]
    [TestCase("WAR","HEAVY_SWING","MAIM","STORMS_PATH",42u,"BEAST_GAUGE",1.52,true)]
    [TestCase("DRK","HARD_SLASH","SYPHON_STRIKE","SOULEATER",3632u,"BLOOD_GAUGE",.62,false)]
    [TestCase("DRK","HARD_SLASH","SYPHON_STRIKE","SOULEATER",3632u,"BLOOD_GAUGE",.62,true)]
    public void TankComboRecoveryUsesSameExecutorAndPreservesOriginalGauge(string job,string first,string second,string finisher,uint action,string gauge,double delay,bool critical)
    {
        SwitchJob(job,critical);Press(first,"first");model.Advance(3);Press(second,"second");model.Advance(3);
        var gaugeBefore=model.Resource(gauge);var before=actor.Health;results.Clear();transport.Releases.Clear();Press(finisher,"finisher");
        Assert.That(model.Resource(gauge)-gaugeBefore,Is.EqualTo(20));model.Advance(delay-.001);Assert.That(transport.Releases,Is.Empty);model.Advance(.002);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Has.Count.EqualTo(1));
        Assert.That(transport.Releases.Single().ActionId,Is.EqualTo(action));Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(2));
        var heal=results.Single(r=>r.TargetEntityId==source.EntityId);Assert.That(actor.Health-before,Is.EqualTo(heal.NominalAmount));
        Assert.That(heal.CalculationSteps!["sourceCritical"],Is.EqualTo(critical?1:0));Assert.That(owned.CaptureExactShields(),Is.Empty);
        Assert.That(model.CompleteInput("finisher"),Is.True);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [TestCase("WAR","STORMS_PATH",1.52)] [TestCase("DRK","SOULEATER",.62)]
    public void TankFinisherWithoutOriginalComboDoesNotHealOrGrantGauge(string job,string finisher,double delay)
    {
        SwitchJob(job);var before=actor.Health;Press(finisher,"plain");model.Advance(delay+.001);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(actor.Health,Is.EqualTo(before));
        Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(1));Assert.That(owned.CaptureExactShields(),Is.Empty);
        Assert.That(model.Resource(job=="WAR"?"BEAST_GAUGE":"BLOOD_GAUGE"),Is.Zero);
    }
    private void PreparePld(string key)
    {
        SwitchJob("PLD");
        if(key is not("HOLY_SPIRIT" or "HOLY_CIRCLE"))
        {
            Press("REQUIESCAT","requiescat");model.Advance(1.1);
            foreach(var prefix in new[]{"CONFITEOR","BLADE_OF_FAITH","BLADE_OF_TRUTH"})
            {
                if(prefix==key)break;Press(prefix,"prefix-"+prefix);model.Advance(3);
            }
        }
        results.Clear();transport.Releases.Clear();
    }
    [TestCase("HOLY_SPIRIT",7384u)] [TestCase("HOLY_CIRCLE",16458u)] [TestCase("CONFITEOR",16459u)]
    [TestCase("BLADE_OF_FAITH",25748u)] [TestCase("BLADE_OF_TRUTH",25749u)] [TestCase("BLADE_OF_VALOR",25750u)]
    public void PldOriginalMagicApplicationHasOneSelfRecoveryWithoutInventingAWeaponskillCombo(string key,uint action)
    {
        PreparePld(key);var before=actor.Health;var delay=model.Actions().Single(a=>a.Key==key).Availability.GetProperty("timeTillDamageApplication").GetDouble();
        Press(key,"magic");model.Advance(delay-.001);Assert.That(transport.Releases,Is.Empty);model.Advance(.002);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().ActionId,Is.EqualTo(action));
        Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(2));Assert.That(actor.Health,Is.GreaterThan(before));
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId==source.EntityId),Is.EqualTo(1));Assert.That(owned.CaptureExactShields(),Is.Empty);
        model.CompleteInput("magic");model.Advance(.1);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]
    public void SelectedDsrCompositeDamageRespectsEncounterFloorAndKeepsOneOriginalSelfHeal()
    {
        PreparePld("HOLY_SPIRIT");model.BossModWindow=DragonsongCombatWindows.Apply(new(Phase:"P4.5"));
        enemyActor.HealthFloor=1;fake.BattleCharas.ActorAt(enemyActor.Proxy!.Slot)!.Health=10;
        var before=actor.Health;Press("HOLY_SPIRIT","floor-composite");model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=results.Single(r=>r.TargetEntityId==enemy.EntityId&&r.State=="applied");
        Assert.That(hit.AppliedDelta,Is.EqualTo(9));Assert.That(enemyActor.Health,Is.EqualTo(1));
        Assert.That(actor.Health,Is.GreaterThan(before));Assert.That(transport.Releases,Has.Count.EqualTo(1));
        model.CompleteInput("floor-composite");model.Advance(3);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }

    [TestCase("WAR", "STORMS_PATH")]
    [TestCase("PLD", "HOLY_SPIRIT")]
    [TestCase("PLD", "HOLY_CIRCLE")]
    public void ConfiguredTankCompositeConfirmsOneDamageRollPerAllowedTargetAndOneSelfHeal(string job, string action)
    {
        model.Dispose();
        sourceJob = job;
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob = job == "WAR" ? (byte)21 : (byte)19;
        Create(configured: true);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        if (job == "WAR")
        {
            Press("HEAVY_SWING", "first"); model.Advance(3);
            Press("MAIM", "second"); model.Advance(3);
        }
        var before = model.SettledDirectHits;
        results.Clear(); transport.Releases.Clear();
        var targets = new List<CombatActorToken> { enemy };
        if (action == "HOLY_CIRCLE")
        {
            var second = game.World.Children.OfType<SimEnemy>().First(e => e != enemyActor && e.SpawnConfig.IsHostile && e.Targetable);
            second.Proxy!.SetPos(enemyActor.Proxy!.Position, 0);
            Assert.That(owned.TryBind(second, out var token), Is.True);
            targets.Add(token!);
        }
        Assert.That(model.Press(action, "tank-composite", targets, false, true), Is.True, model.Failure);
        model.CompleteInput("tank-composite"); model.Advance(3);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var release = transport.Releases.Single();
        Assert.That(model.SettledDirectHits - before, Is.EqualTo(targets.Count));
        foreach (var target in targets)
        {
            var hit = results.Single(r => r.TargetEntityId == target.EntityId && r.State == "applied");
            Assert.That(hit.FormulaRevision, Is.EqualTo(CombatHitSettlement.Revision));
            Assert.That(hit.CalculationSteps!["critical"], Is.EqualTo(1));
            Assert.That(hit.CalculationSteps["direct"], Is.EqualTo(1));
            Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
            Assert.That(hit.AppliedDelta, Is.EqualTo(hit.NominalAmount));
        }
        var heal = results.Single(r => r.TargetEntityId == source.EntityId && r.State == "applied");
        Assert.That(heal.CalculationSteps!["sourceCritical"], Is.Zero);
        Assert.That(heal.AppliedDelta, Is.GreaterThan(0));
        Assert.That(release.Targets, Has.Count.EqualTo(targets.Count + 1));
        model.CompleteInput("tank-composite"); model.Advance(1);
        Assert.That(transport.Releases, Has.Count.EqualTo(1));
    }

    [Test]public void PldAreaMixedAdmissionUsesOriginalTargetAmountsAndOnlyOneSelfRecovery()
    {
        PreparePld("HOLY_CIRCLE");var secondEnemy=game.World.Children.OfType<SimEnemy>().First(e=>e!=enemyActor&&e.SpawnConfig.IsHostile&&e.Targetable);
        secondEnemy.Proxy!.SetPos(enemyActor.Proxy!.Position,0);owned.TryBind(secondEnemy,out var secondToken);
        owned.DamageAdmissionPolicy=(_,target,_,_)=>target==secondEnemy?new(CombatDamageAdmissionState.Denied,"Explicit area fixture restriction"):CombatDamageAdmissionDecision.Allowed;
        var secondHp=secondEnemy.Health;var before=actor.Health;
        Assert.That(model.Press("HOLY_CIRCLE","area",[enemy,secondToken!],false,true),Is.True,model.Failure);model.CompleteInput("area");model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(3));
        Assert.That(secondEnemy.Health,Is.EqualTo(secondHp));Assert.That(actor.Health,Is.GreaterThan(before));
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId==source.EntityId),Is.EqualTo(1));
        Assert.That(model.HostileApplications.Count(a=>a.InputSequence=="area"&&a.State=="applied"),Is.EqualTo(1));
        Assert.That(model.HostileApplications.Count(a=>a.InputSequence=="area"&&a.State=="denied"),Is.EqualTo(1));
    }
    [TestCase(CombatDamageAdmissionState.Denied)] [TestCase(CombatDamageAdmissionState.Unresolved)]
    public void PldUnestablishedEntirelyBlockedHealingDoesNotBypassDamagePolicy(CombatDamageAdmissionState state)
    {
        PreparePld("HOLY_SPIRIT");owned.DamageAdmissionPolicy=(_,_,_,_)=>new(state,"Explicit blocked spell fixture");var before=actor.Health;var enemyBefore=enemyActor.Health;
        Press("HOLY_SPIRIT","blocked");model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(actor.Health,Is.EqualTo(before));Assert.That(enemyActor.Health,Is.EqualTo(enemyBefore));Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(1));
        Assert.That(model.CompositeHealingReason,Does.Contain("not established"));Assert.That(model.CompleteInput("blocked"),Is.True);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void PldNativeDamageConfirmationFailureStopsRecoveryWithoutReplay()
    {
        PreparePld("HOLY_SPIRIT");var before=actor.Health;Press("HOLY_SPIRIT","partial");transport.FailConfirmIndex=0;model.Advance(3);
        Assert.That(model.Faulted,Is.True);Assert.That(actor.Health,Is.EqualTo(before));Assert.That(transport.Releases,Has.Count.EqualTo(1));
        Assert.Throws<InvalidOperationException>(()=>model.Advance(1));Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void PldCancelledOriginalCastHasNoDelayedDamageOrSelfRecovery()
    {
        PreparePld("HOLY_SPIRIT");var before=actor.Health;Press("HOLY_SPIRIT","cancel",complete:false);model.Advance(.1);model.CancelInput("cancel");model.Advance(3);
        Assert.That(transport.Releases,Is.Empty);Assert.That(actor.Health,Is.EqualTo(before));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void PldOriginalAreaFalloffDoesNotMultiplyItsSingleRecovery()
    {
        PreparePld("CONFITEOR");var secondEnemy=game.World.Children.OfType<SimEnemy>().First(e=>e!=enemyActor&&e.SpawnConfig.IsHostile&&e.Targetable);
        secondEnemy.Proxy!.SetPos(enemyActor.Proxy!.Position,0);owned.TryBind(secondEnemy,out var secondToken);
        Assert.That(model.Press("CONFITEOR","falloff",[enemy,secondToken!],false,true),Is.True,model.Failure);model.CompleteInput("falloff");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(3));
        var primary=results.Single(r=>r.State=="applied"&&r.TargetEntityId==enemy.EntityId);var splash=results.Single(r=>r.State=="applied"&&r.TargetEntityId==secondToken!.EntityId);
        Assert.That(splash.NominalAmount,Is.EqualTo(primary.NominalAmount*.4).Within(1));
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId==source.EntityId),Is.EqualTo(1));
    }
    [TestCase(false)] [TestCase(true)]public void PldPlayerInputAnswersExactlyOnceEvenWhenItsRecoveryContractIsUnsupported(bool blocked)
    {
        model.Dispose();sourceJob="PLD";var player=game.World.Party.Player!;player.Proxy!.SetPos(actor.Proxy!.Position,0);
        fake.BattleCharas.Player.ClassJob=19;owned.TryBind(player,out var token);source=token!;Create(local:true);
        if(blocked)owned.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"Explicit player restriction");
        Press("HOLY_SPIRIT","player",74);model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().SourceSequence,Is.EqualTo(74));
        Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(blocked?1:2));model.CompleteInput("player");model.Advance(.1);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void FullBoundedAreaRosterStillAddsOnlyOneRecoveryTarget()
    {
        PreparePld("HOLY_CIRCLE");var targets=new List<CombatActorToken>{enemy};
        for(var i=1;i<16;i++)
        {
            var extra=game.World.SpawnEnemy(new(enemyActor.SpawnConfig.BNpcBaseId,Targetable:true,IsHostile:true,MaxHealth:1000000,InitialHealth:1000000))!;
            extra.Proxy!.SetPos(enemyActor.Proxy!.Position,0);Assert.That(owned.TryBind(extra,out var token),Is.True);targets.Add(token!);
        }
        Assert.That(model.Press("HOLY_CIRCLE","bounded",targets,false,true),Is.True,model.Failure);model.CompleteInput("bounded");model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(17));
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId!=source.EntityId),Is.EqualTo(16));
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId==source.EntityId),Is.EqualTo(1));
    }
}
