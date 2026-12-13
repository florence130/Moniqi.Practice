using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatConditionalHealingTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatConditionalHealingTransport,ICombatIncomingDamageFeedbackTransport
    {
        public readonly List<ActionEffectData> Effects=[];
        public int Pulses;public bool FailConfirm;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>owned.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken token,ActionEffectData action){Effects.Add(action);return owned.Emit(token,action);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyDamage(CombatActorToken source,CombatActorToken target,uint amount,uint action,Guid id)=>owned.ApplyDamage(source,target,amount,action,id);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)
        {if(FailConfirm)throw new InvalidOperationException("Injected native confirmation failure");owned.Confirm(target,sequence,index,health);}
        public bool AddPeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)=>owned.AddPeriodicStatus(source,target,status,duration);
        public bool CanAttachHealingStatus(CombatActorToken source,CombatActorToken target,ushort status,out string reason)=>owned.CanAttachHealingStatus(source,target,status,out reason);
        public bool AttachHealingStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)=>owned.AttachHealingStatus(source,target,status,duration);
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source,CombatActorToken target,ushort status)=>owned.PeriodicStatusState(source,target,status);
        public void RemovePeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status)=>owned.RemovePeriodicStatus(source,target,status);
        public void PresentPeriodicTick(CombatActorToken target,uint amount,bool healing){Pulses++;owned.PresentPeriodicTick(target,amount,healing);}
        public void ConfirmIncomingDamage(Guid id,CombatActorToken source,CombatActorToken target,uint action,uint sequence,byte index,uint before,uint after,uint nominal,uint absorbed,bool protect)
            =>owned.ConfirmIncomingDamage(id,source,target,action,sequence,index,before,after,nominal,absorbed,protect);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc caster=null!,other=null!;private CombatActorToken source=null!,recipient=null!,enemy=null!;
    private readonly List<CombatResolutionResult> results=[];private readonly List<CombatConfirmedIncomingDamage> incoming=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        caster=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=28;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);owned.IncomingDamageConfirmed+=incoming.Add;
        owned.TryBind(caster,out var a);source=a!;owned.TryBind(other,out var b);recipient=b!;
        owned.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable),out var c);enemy=c!;
        other.Proxy!.SetPos(caster.Proxy.Position+new Vector3(2,0,0),0);
        foreach(var actor in new[]{caster,other}){var native=fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;native.MaxHealth=100000;native.Health=90000;}
        engine=new();Create("SCH");
    }
    private void Create(string job,bool local=false, Func<object, System.Text.Json.JsonElement>? dispatch=null)
    {
        var jobId=CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId;NpcCombatPresets.TryGet(jobId,out var preset);var data=CombatJobNativeData.LoadEmbedded();
        model=new(dispatch ?? engine.Dispatch,transport,data.Action,results.Add,"conditional",job,source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data,local);
        model.SetFriendlyParty([source,recipient]);
    }
    [TearDown]public void Stop(){model.Dispose();engine.Dispose();game.Dispose();results.Clear();incoming.Clear();}
    private void Press(string action,string sequence,CombatActorToken target,ushort native=0)
    {Assert.That(model.Press(action,sequence,[target],true,true,nativeSequence:native),Is.True);Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);}
    private void Excog(ushort native=0)
    {Press("RECITATION","recitation",source,native==0?(ushort)0:(ushort)(native-1));model.Advance(1);Press("EXCOGITATION","attach",recipient,native);}
    private CombatConfirmedIncomingDamage Hit()
    {
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,recipient,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic native incoming"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,
            IncomingDamage:IncomingDamageCalculatorTests.Fixture(recipient.EntityId,recipient.GameObjectId));
        Assert.That(new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request).State,Is.EqualTo("applied"));return incoming.Last();
    }
    [Test]public void ExcogAttachesToSelectedTargetThenConfirmedDamageTriggersOnce()
    {
        Excog();Assert.That(other.Health,Is.EqualTo(90000));model.Advance(1);
        Assert.That(owned.PeriodicStatusState(source,recipient,1220),Is.EqualTo(CombatPeriodicStatusState.Active));
        Assert.That(caster.ActiveStatuses.Any(s=>s.StatusId==1220),Is.False);
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=51000;var receipt=Hit();
        Assert.That(receipt.MaxHealth,Is.EqualTo(100000));Assert.That(model.OwnsIncomingRecipient(recipient),Is.True);
        Assert.That(model.ObserveConditionalIncomingDamage(receipt,2.1),Is.True);Assert.That(transport.Pulses,Is.Zero);
        model.Advance(.2);Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(other.Health,Is.GreaterThan(receipt.HealthAfter));
        Assert.That(model.ObserveConditionalIncomingDamage(receipt,2.2),Is.False);model.Advance(30);model.Advance(15);
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Effects.Count(e=>e.ActionId==7434),Is.EqualTo(1));
    }
    [Test]public void OriginalExpiryHealsAfterCasterMovesOutsideCastRangeAndDies()
    {
        Excog();model.Advance(1);caster.Proxy!.SetPos(caster.Proxy.Position+new Vector3(60,0,0),0);
        fake.BattleCharas.ActorAt(caster.Proxy.Slot)!.Health=0;model.Advance(30);Assert.That(transport.Pulses,Is.Zero);
        model.Advance(15);Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [TestCase(true)] [TestCase(false)]public void TargetDeathOrStatusRemovalCancelsWithoutExpiryReplay(bool death)
    {
        Excog();model.Advance(1);
        if(death)fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;else owned.RemovePeriodicStatus(source,recipient,1220);
        model.Advance(.2);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=90000;model.Advance(30);model.Advance(15);
        Assert.That(transport.Pulses,Is.Zero);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void LaterHealAndMaximumChangeDoNotEraseFrozenThresholdCrossing()
    {
        Excog();model.Advance(1);var native=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;native.Health=51000;var receipt=Hit();
        native.Health=70000;native.MaxHealth=80000;
        Assert.That(model.ObserveConditionalIncomingDamage(receipt,2.1),Is.True);model.Advance(.2);
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]
    public void FinishedExcogSnapshotBeforeItsHealingEventStillPaysTheConfirmedRecipientOnce()
    {
        model.Dispose();
        bool nested = false;
        System.Text.Json.JsonElement Dispatch(object request)
        {
            var result = engine.Dispatch(request);
            if (!nested && result.TryGetProperty("events", out var events) && events.EnumerateArray().Any(e =>
                    e.GetProperty("kind").GetString() == "healing" &&
                    e.GetProperty("args")[0].GetProperty("conditionalEffect").ValueKind == System.Text.Json.JsonValueKind.Object))
            {
                nested = true;
                model.SetFriendlyParty(model.Resource("PARTY_SIZE") == 1 ? [source, recipient] : [source]);
            }
            return result;
        }
        Create("SCH", dispatch: Dispatch);
        Excog();
        model.Advance(1);
        model.Advance(30);
        model.Advance(15);
        Assert.That(nested, Is.True);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(transport.Pulses, Is.EqualTo(1));
        Assert.That(results.Single(r => r.ActionId == 7434).TargetEntityId, Is.EqualTo(recipient.EntityId));
        model.Advance(1);
        Assert.That(transport.Pulses, Is.EqualTo(1));
    }

    [Test]
    public void FinishedExcogCannotRemoveTheNextAttachmentToTheSameRecipient()
    {
        Excog();
        model.Advance(1);
        for (var i = 0; i < 4; i++) model.Advance(30);
        Assert.That(transport.Pulses, Is.EqualTo(1));
        Press("RECITATION", "recitation-2", source);
        model.Advance(1);
        Press("EXCOGITATION", "attach-2", recipient);
        model.Advance(1);
        model.Advance(1);
        Assert.That(owned.PeriodicStatusState(source, recipient, 1220), Is.EqualTo(CombatPeriodicStatusState.Active));
        model.Advance(30);
        model.Advance(15);
        Assert.That(transport.Pulses, Is.EqualTo(2));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]public void AlreadyLowTargetTriggersAtConfirmedApplication()
    {
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=49000;Excog();Assert.That(transport.Pulses,Is.Zero);
        model.Advance(1);Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void ConfirmedDeathCannotRearmAnAttachmentAfterSameFrameRevival()
    {
        Excog();model.Advance(1);var native=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;native.Health=1000;var receipt=Hit();
        Assert.That(receipt.HealthAfter,Is.Zero);native.Health=90000;
        Assert.That(model.ObserveConditionalIncomingDamage(receipt,2.1),Is.True);model.Advance(30);model.Advance(15);
        Assert.That(transport.Pulses,Is.Zero);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void NativeConfirmationFailureStopsBeforeStatusOrHealing()
    {
        Excog();transport.FailConfirm=true;Assert.Throws<InvalidOperationException>(()=>model.Advance(1));
        Assert.That(model.Faulted,Is.True);Assert.That(transport.Pulses,Is.Zero);
        Assert.That(owned.PeriodicStatusState(source,recipient,1220),Is.EqualTo(CombatPeriodicStatusState.Missing));
    }
    [Test]public void ExistingSameStatusIsPreservedBeforeAnyAttachmentResponse()
    {
        other.AddStatus(1220,30,1,true,other.GameObjectId);Excog();var previous=transport.Effects.Count;
        Assert.Throws<InvalidOperationException>(()=>model.Advance(1));
        Assert.That(transport.Effects.Count,Is.EqualTo(previous));Assert.That(transport.Pulses,Is.Zero);
        Assert.That(other.FindStatus(1220,other.GameObjectId),Is.Not.Null);Assert.That(model.Faulted,Is.True);
    }
    [Test]public void ExaltationProtectsActualTargetAndHealsOnlyAfterEightSeconds()
    {
        model.Dispose();fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=33;Create("AST");
        Press("EXALTATION","attach",recipient);model.Advance(1);
        Assert.That(owned.PeriodicStatusState(source,recipient,2717),Is.EqualTo(CombatPeriodicStatusState.Active));
        Assert.That(AnoMech.Core.UserActions.Mitigation.ByStatusId[2717].Damage,Is.EqualTo(.1f));
        Assert.That(caster.ActiveStatuses.Any(s=>s.StatusId==2717),Is.False);Assert.That(transport.Pulses,Is.Zero);
        model.Advance(6);Assert.That(transport.Pulses,Is.Zero);model.Advance(2);
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(results.Single(r=>r.ActionId==25873).AppliedDelta,Is.GreaterThan(0));
    }
    [Test]public void LocalRequestSequenceBelongsOnlyToAttachmentMarker()
    {
        model.Dispose();owned.TryBind(game.World.Party.Player!,out var player);source=player!;Create("SCH",true);
        Excog(52);model.Advance(1);model.Advance(30);model.Advance(15);
        Assert.That(transport.Effects.Single(e=>e.ActionId==7434).SourceSequence,Is.EqualTo(52));
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(transport.Effects.Count(e=>e.SourceSequence==52),Is.EqualTo(1));
    }
    private void CorundumJob()
    {model.Dispose();fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=37;Create("GNB");}
    [TestCase(false)] [TestCase(true)]public void CorundumBindsHealingAndBothMitigationsToActualSelectedRecipient(bool self)
    {
        CorundumJob();var token=self?source:recipient;var actor=self?caster:other;var untouched=self?other:caster;
        Press("HEART_OF_CORUNDUM","attach",token);model.Advance(.619);
        Assert.That(transport.Effects,Is.Empty);model.Advance(.002);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Pulses,Is.Zero);
        foreach(ushort status in new ushort[]{2683,2684,2685})
        {Assert.That(actor.FindStatus(status,caster.GameObjectId),Is.Not.Null);Assert.That(untouched.FindStatus(status,caster.GameObjectId),Is.Null);}
        Assert.That(actor.FindStatus(2683,caster.GameObjectId)!.RemainingTime,Is.EqualTo(7.999).Within(.01));
        Assert.That(actor.FindStatus(2684,caster.GameObjectId)!.RemainingTime,Is.EqualTo(3.999).Within(.01));
        var resource=model.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="CLARITY_OF_CORUNDUM");
        Assert.That(resource.GetProperty("remaining").GetDouble(),Is.EqualTo(3.999).Within(.01));
        actor.Tick(4.1f);model.Advance(4.1);
        Assert.That(actor.FindStatus(2684,caster.GameObjectId),Is.Null);Assert.That(actor.FindStatus(2683,caster.GameObjectId),Is.Not.Null);
        Assert.That(model.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="CLARITY_OF_CORUNDUM").GetProperty("value").GetDouble(),Is.Zero);
    }
    [Test]public void CorundumStrictThresholdUsesConfirmedDamageOnceAndLeavesMitigationActive()
    {
        CorundumJob();fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=50000;
        Press("HEART_OF_CORUNDUM","attach",recipient);model.Advance(.621);Assert.That(transport.Pulses,Is.Zero);
        var receipt=Hit();Assert.That(model.ObserveConditionalIncomingDamage(receipt,.7),Is.True);model.Advance(.1);
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(other.Health,Is.GreaterThan(receipt.HealthAfter));
        Assert.That(other.FindStatus(2685,caster.GameObjectId),Is.Null);Assert.That(other.FindStatus(2683,caster.GameObjectId),Is.Not.Null);
        Assert.That(model.ObserveConditionalIncomingDamage(receipt,.8),Is.False);model.Advance(20);
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(transport.Effects.Count(e=>e.ActionId==25758),Is.EqualTo(1));
    }
    [Test]public void CorundumOriginalTwentySecondExpiryHealsOnlySelectedRecipient()
    {
        CorundumJob();Press("HEART_OF_CORUNDUM","attach",recipient);model.Advance(.621);model.Advance(19.99);
        Assert.That(transport.Pulses,Is.Zero);model.Advance(.02);
        Assert.That(transport.Pulses,Is.EqualTo(1));Assert.That(other.Health,Is.GreaterThan(90000));Assert.That(caster.Health,Is.EqualTo(90000));
        Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [TestCase(false)] [TestCase(true)]public void CorundumCancellationBeforeOrAfterSourceApplicationNeverReleases(bool afterApplication)
    {
        CorundumJob();Assert.That(model.Press("HEART_OF_CORUNDUM","attach",[recipient],true,true),Is.True);
        if(afterApplication)model.Advance(.7);
        Assert.That(model.CancelInput("attach"),Is.True);model.Advance(21);
        Assert.That(transport.Effects,Is.Empty);Assert.That(transport.Pulses,Is.Zero);Assert.That(other.FindStatus(2685,caster.GameObjectId),Is.Null);
    }
    [Test]public void CorundumNativeFailureCannotAttachAnyCompanionOrTriggerHealing()
    {
        CorundumJob();Press("HEART_OF_CORUNDUM","attach",recipient);transport.FailConfirm=true;
        Assert.Throws<InvalidOperationException>(()=>model.Advance(.621));Assert.That(model.Faulted,Is.True);
        foreach(ushort status in new ushort[]{2683,2684,2685})Assert.That(other.FindStatus(status,caster.GameObjectId),Is.Null);
        Assert.That(transport.Pulses,Is.Zero);
    }
    [Test]public void CorundumTargetDeathRetiresCompanionsAndCannotHealAfterRevival()
    {
        CorundumJob();Press("HEART_OF_CORUNDUM","attach",recipient);model.Advance(.621);
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;model.Advance(.1);fake.BattleCharas.ActorAt(other.Proxy.Slot)!.Health=90000;model.Advance(21);
        Assert.That(transport.Pulses,Is.Zero);foreach(ushort status in new ushort[]{2683,2684,2685})Assert.That(other.FindStatus(status,caster.GameObjectId),Is.Null);
    }
    [Test]public void LevelNinetyDarkKnightCannotAdmitShadowedVigil()
    {
        model.Dispose();fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=32;Create("DRK");
        Assert.That(model.Actions().Single(a=>a.Key=="SHADOWED_VIGIL").Ready,Is.False);
        Assert.That(model.Press("SHADOWED_VIGIL","wrong-level",[source],true,true),Is.False);
        Assert.That(CombatConditionalHealingRules.Embedded.Find("DRK",36927,90),Is.Null);
        Assert.That(CombatConditionalHealingRules.Embedded.Find("DRK",36927,92)!.SelfOnly,Is.True);
        Assert.That(transport.Effects,Is.Empty);
    }
    [Test]public void CorundumDeferredNativeCompletionReleasesOnceAtOriginalApplication()
    {
        CorundumJob();Assert.That(model.Press("HEART_OF_CORUNDUM","attach",[recipient],true,true),Is.True);model.Advance(1);
        Assert.That(transport.Effects,Is.Empty);Assert.That(model.CompleteInput("attach"),Is.True);Assert.That(model.CompleteInput("attach"),Is.True);
        Assert.That(transport.Effects.Count(e=>e.ActionId==25758),Is.EqualTo(1));
        Assert.That(other.FindStatus(2685,caster.GameObjectId)!.RemainingTime,Is.EqualTo(19.62).Within(.01));
    }
    [Test]public void CorundumObservedDeathBeforeApplicationCannotAttachAfterRevival()
    {
        CorundumJob();Press("HEART_OF_CORUNDUM","attach",recipient);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;model.Advance(.1);
        fake.BattleCharas.ActorAt(other.Proxy.Slot)!.Health=90000;model.Advance(21);
        Assert.That(transport.Effects,Is.Empty);Assert.That(transport.Pulses,Is.Zero);Assert.That(model.Faulted,Is.False,model.Failure);
    }
}
