using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class CombatConfirmedHitRecoveryTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatJobStateTransport,ICombatHitRecoveryTransport,ICombatDamageAdmissionTransport
    {
        public readonly List<ActionEffectData> Releases=[];public bool FailConfirmation,FailRecovery;public byte? FailAtIndex;public CombatActorToken? ProtectedTarget;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason){var ok=owned.TryRead(token,out actor,out reason);if(actor!=null&&token==ProtectedTarget)actor=actor with{PracticeProtected=true};return ok;}
        public uint Emit(CombatActorToken source,ActionEffectData action){Releases.Add(action);return owned.Emit(source,action);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyHealing(CombatActorToken target,uint amount){if(FailRecovery)throw new InvalidOperationException("Injected recovery failure");return owned.ApplyHealing(target,amount);}
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health){if(FailConfirmation||FailAtIndex==index)throw new InvalidOperationException("Injected hostile confirmation failure");owned.Confirm(target,sequence,index,health);}
        public bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,out string reason)=>owned.HasNeutralRecoveryContext(target,originatingStatus,out reason);
        public bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,CombatDerivedRecoveryChannel channel,out string reason)=>owned.HasNeutralRecoveryContext(target,originatingStatus,channel,out reason);
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>owned.QuoteDamage(source,target,action,category);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>owned.DamageQuoteCurrent(quote);
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid execution)=>quote.Target==ProtectedTarget?0:owned.ApplyAdmittedDamage(quote,amount,execution);
        public void PresentPeriodicTick(CombatActorToken target,uint amount,bool healing)=>owned.PresentPeriodicTick(target,amount,healing);
        public void SynchronizeJobState(CombatActorToken source,string job,System.Text.Json.JsonElement state,CombatJobNativeData data,IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friends)=>owned.SynchronizeJobState(source,job,state,data,enemies,friends);
        public void ClearJobState(CombatActorToken source)=>owned.ClearJobState(source);
        public bool AddPeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)=>owned.AddPeriodicStatus(source,target,status,duration);
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source,CombatActorToken target,ushort status)=>owned.PeriodicStatusState(source,target,status);
        public void RemovePeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status)=>owned.RemovePeriodicStatus(source,target,status);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;
    private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;private CombatActorToken source=null!,target=null!,other=null!;
    private SimPartyNpc actor=null!;private SimEnemy enemy=null!;private readonly List<CombatResolutionResult> receipts=[];private byte attackType=1;private bool localInput;
    private void Create(string job="DRG",bool local=false)
    {
        localInput=local;fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==job);actor=(SimPartyNpc)game.World.Party.Get(0)!;
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=(byte)identity.JobId;
        enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);
        var second=game.World.Children.OfType<SimEnemy>().First(e=>e!=enemy&&e.SpawnConfig.IsHostile&&e.Targetable);
        foreach(var npc in new[]{enemy,second}){npc.Proxy!.SetPos(Vector3.Zero,0);var n=fake.BattleCharas.ActorAt(npc.Proxy.Slot)!;n.MaxHealth=10000000;n.Health=10000000;}
        actor.Proxy.SetPos(Vector3.Zero,0);fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.MaxHealth=1000000;fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.Health=100000;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);engine=new();
        owned.TryBind(actor,out var s);source=s!;owned.TryBind(enemy,out var t);target=t!;owned.TryBind(second,out var o);other=o!;
        if(local){var player=game.World.Party.Player!;player.Proxy!.SetPos(Vector3.Zero,0);fake.BattleCharas.Player.ClassJob=(byte)identity.JobId;fake.BattleCharas.Player.MaxHealth=1000000;fake.BattleCharas.Player.Health=100000;owned.TryBind(player,out s);source=s!;}
        NpcCombatPresets.TryGet(identity.JobId,out var preset);var data=CombatJobNativeData.LoadEmbedded();
        CombatJobActionMetadata? Metadata(uint id)=>data.Action(id) is{} row?row with{Range=100,AttackType=attackType}:null;
        model=new(engine.Dispatch,transport,Metadata,receipts.Add,"hit-"+job,job,source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data,local);
    }
    private void Buff(bool complete=true)
    {Assert.That(model.Press("BLOODBATH","buff",[source],true,true,nativeSequence:localInput?(ushort)61:(ushort)0),Is.True,model.Failure);if(complete)model.CompleteInput("buff");model.Advance(1.1);}
    private void Hit(string key="TRUE_THRUST",bool complete=true,ushort native=0,IReadOnlyList<CombatActorToken>? targets=null,string sequence="hit")
    {var selected=model.Actions().Single(a=>a.Key==key);if(!selected.Ready&&selected.LevelResolvedKey!=null)key=selected.LevelResolvedKey;
        Assert.That(model.Press(key,sequence,targets??[target],false,true,nativeSequence:native),Is.True,model.Failure??model.Actions().Single(a=>a.Key==key).Availability.GetRawText());if(complete)model.CompleteInput(sequence);model.Advance(2);}
    [TearDown]public void Stop(){model?.Dispose();engine?.Dispose();game?.Dispose();receipts.Clear();attackType=1;}
    [TestCase("MNK","BOOTSHINE")] [TestCase("DRG","TRUE_THRUST")] [TestCase("NIN","SPINNING_EDGE")]
    [TestCase("SAM","HAKAZE")] [TestCase("RPR","SLICE")] [TestCase("VPR","STEEL_FANGS")]
    public void SixSourceJobsRecoverFromActualConfirmedPhysicalHitWithoutSecondAction(string job,string key)
    {
        Create(job);Assert.That(model.Actions().Single(a=>a.Key=="BLOODBATH").HitRecovery,Is.True);Buff();Hit(key);Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=receipts.Single(r=>r.TargetEntityId==target.EntityId&&r.State=="applied");var heal=receipts.Single(r=>r.ParentExecutionId==hit.ExecutionId);
        Assert.That(heal.NominalAmount,Is.EqualTo(hit.AppliedDelta/4));Assert.That(heal.AppliedDelta,Is.EqualTo(heal.NominalAmount));
        Assert.That(heal.GlobalSequence,Is.Zero);Assert.That(heal.ParentGlobalSequence,Is.EqualTo(hit.GlobalSequence));Assert.That(heal.ResponseEmissionStarted,Is.False);
        Assert.That(transport.Releases,Has.Count.EqualTo(2));model.CompleteInput("hit");model.Advance(.1);Assert.That(model.AppliedHitRecoveries,Is.EqualTo(1));
    }
    [Test]public void AoeHasIndependentPositiveTargetReceiptsButOneNativeAttack()
    {
        Create("NIN");Buff();Hit("DEATH_BLOSSOM",targets:[target,other]);Assert.That(model.Faulted,Is.False,model.Failure);
        var damage=receipts.Where(r=>r.TargetEntityId!=source.EntityId&&r.State=="applied").ToArray();Assert.That(damage,Has.Length.EqualTo(2));
        Assert.That(model.AppliedHitRecoveries,Is.EqualTo(2));Assert.That(receipts.Where(r=>r.ParentExecutionId!=null).Sum(r=>r.NominalAmount),Is.EqualTo(damage.Sum(r=>r.AppliedDelta/4)));
        Assert.That(transport.Releases,Has.Count.EqualTo(2));
    }
    [Test]public void FullHpUsesNominalDerivedAmountWithoutInventingEffectiveRecovery()
    {
        Create();fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health=1000000;Buff();Hit();
        var heal=receipts.Single(r=>r.ParentExecutionId!=null);Assert.That(heal.NominalAmount,Is.GreaterThan(0));Assert.That(heal.AppliedDelta,Is.Zero);Assert.That(heal.HealthAfter,Is.EqualTo(1000000));
    }
    [TestCase(5)] [TestCase(6)]public void NonphysicalDirectDamageDoesNotGenerateRecovery(byte type)
    {Create();attackType=type;Buff();Hit();Assert.That(receipts.Any(r=>r.TargetEntityId==target.EntityId&&r.AppliedDelta>0),Is.True);Assert.That(model.AppliedHitRecoveries,Is.Zero);}
    [Test]public void OverkillIsExplicitlyUnsupportedAndNotNominalLifesteal()
    {Create();Buff();fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=1;Hit();Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(model.HitRecoveryReason,Does.Contain("overkill"));}
    [TestCase("DRG", "TRUE_THRUST")] [TestCase("SAM", "HAKAZE")]
    public void SelectedDsrSourceHitRespectsActualEncounterHealthFloorWithoutFaultOrReplay(string job,string action)
    {
        Create(job);model.BossModWindow=DragonsongCombatWindows.Apply(new(Phase:"P4.5"));enemy.HealthFloor=1;
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=10;
        Hit(action);Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=receipts.Single(r=>r.TargetEntityId==target.EntityId&&r.State=="applied");
        Assert.That(hit.AppliedDelta,Is.EqualTo(9));Assert.That(hit.HealthAfter,Is.EqualTo(1));
        Assert.That(enemy.Health,Is.EqualTo(1));Assert.That(enemy.Dead,Is.False);
        var emitted=transport.Releases.Count;model.CompleteInput("hit");model.Advance(3);
        Assert.That(transport.Releases.Count,Is.EqualTo(emitted));
        Hit(action,sequence:"floor-hit");Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(receipts.Last(r=>r.TargetEntityId==target.EntityId).AppliedDelta,Is.Zero);
    }

    [Test]public void AdditionalReceiverStatusCannotSilentlyChooseHealingModifierSemantics()
    {Create();Buff();actor.AddStatus(2622,10,1,true,actor.GameObjectId);actor.Tick(0);Hit();Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(model.HitRecoveryReason,Does.Contain("neutral"));}
    [Test]public void PendingUnconfirmedBloodbathCannotAuthorizeHealing()
    {Create();Buff(false);Hit();Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(receipts.Any(r=>r.ParentExecutionId!=null),Is.False);}
    [Test]public void FailedHostileConfirmationCannotTriggerSecondaryHpOrReplay()
    {Create();Buff();transport.FailConfirmation=true;Hit();Assert.That(model.Faulted,Is.True);Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(transport.Releases,Has.Count.EqualTo(2));}
    [Test]public void FailedSecondaryRecoveryStopsAfterConfirmedAttackWithoutReplay()
    {Create();Buff();transport.FailRecovery=true;Hit();Assert.That(model.Faulted,Is.True);Assert.That(receipts.Any(r=>r.TargetEntityId==target.EntityId&&r.State=="applied"),Is.True);Assert.That(transport.Releases,Has.Count.EqualTo(2));Assert.Throws<InvalidOperationException>(()=>model.Advance(1));}
    [Test]public void ActualPlayerAcknowledgesOriginalInputOnceAndDerivedResultHasOnlyParentIdentity()
    {Create(local:true);Buff();Hit(native:82);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases.Last().SourceSequence,Is.EqualTo(82));Assert.That(receipts.Single(r=>r.ParentExecutionId!=null).GlobalSequence,Is.Zero);Assert.That(transport.Releases,Has.Count.EqualTo(2));}
    [Test]public void OriginalApplicationInsideWindowCanCompleteNativelyAfterBuffExpires()
    {Create();Buff();Hit(complete:false);model.Advance(21);model.CompleteInput("hit");Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedHitRecoveries,Is.EqualTo(1));}
    [Test]public void ExpiredSourceWindowDoesNotCreateRecoveryForLaterApplication()
    {Create();Buff();model.Advance(21);Hit();Assert.That(model.AppliedHitRecoveries,Is.Zero);}
    [TestCase(CombatDamageAdmissionState.Denied)] [TestCase(CombatDamageAdmissionState.Unresolved)]
    public void AcknowledgedButNotPermittedDamageCannotTriggerRecovery(CombatDamageAdmissionState state)
    {Create();Buff();owned.DamageAdmissionPolicy=(_,_,_,_)=>new(state,"Explicit denial fixture");Hit();Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(enemy.Health,Is.EqualTo(10000000));Assert.That(transport.Releases,Has.Count.EqualTo(2));}
    [Test]public void MixedAoeOnlyRecoversFromActualPermittedRecipient()
    {
        Create("NIN");Buff();owned.DamageAdmissionPolicy=(_,to,_,_)=>to==enemy?new(CombatDamageAdmissionState.Denied,"Explicit mixed fixture"):CombatDamageAdmissionDecision.Allowed;
        Hit("DEATH_BLOSSOM",targets:[target,other]);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedHitRecoveries,Is.EqualTo(1));
        Assert.That(enemy.Health,Is.EqualTo(10000000));Assert.That(receipts.Single(r=>r.ParentExecutionId!=null).NominalAmount,Is.EqualTo(receipts.Single(r=>r.TargetEntityId==other.EntityId&&r.State=="applied").AppliedDelta/4));
    }
    [Test]public void TargetDeathBeforeNativeApplicationDoesNotRedirectOrRecover()
    {Create();Buff();fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=0;Assert.Throws<InvalidOperationException>(()=>Hit());Assert.That(model.AppliedHitRecoveries,Is.Zero);}
    [Test]public void ExistingLateCancelContractRetainsConfirmedInstantAttackAndOnlyOneRecovery()
    {Create();Buff();Hit(complete:false);model.CancelInput("hit");model.CompleteInput("hit");model.Advance(1);Assert.That(model.LateCancellationConfirmations,Is.EqualTo(1));Assert.That(model.AppliedHitRecoveries,Is.EqualTo(1));Assert.That(transport.Releases,Has.Count.EqualTo(2));}
    [Test]public void ExplicitProtectedNativeTargetHasZeroHpDamageAndNoRecovery()
    {Create();Buff();transport.ProtectedTarget=target;Hit();Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(enemy.Health,Is.EqualTo(10000000));Assert.That(receipts.Single(r=>r.TargetEntityId==target.EntityId&&r.State=="applied").AppliedDelta,Is.Zero);}
    [Test]public void AoePartialConfirmationKeepsOnlyEarlierConfirmedRecoveryAndNeverReplays()
    {Create("NIN");Buff();transport.FailAtIndex=1;Hit("DEATH_BLOSSOM",targets:[target,other]);Assert.That(model.Faulted,Is.True);Assert.That(model.AppliedHitRecoveries,Is.EqualTo(1));Assert.That(transport.Releases,Has.Count.EqualTo(2));Assert.Throws<InvalidOperationException>(()=>model.Advance(1));}
    [TestCase("MNK")] [TestCase("DRG")] [TestCase("NIN")] [TestCase("SAM")] [TestCase("RPR")] [TestCase("VPR")]
    public void ReviewedRecoveryStatusIsNativeReadBackAndRetiredWithOriginalSourceWindow(string job)
    {
        Create(job);Assert.That(CombatJobNativeData.LoadEmbedded().Status(job,"BLOODBATH"),Is.EqualTo(84));
        Assert.That(model.Press("BLOODBATH","buff",[source],true,true),Is.True);model.CompleteInput("buff");model.Advance(.624);actor.Tick(0);
        var read=(ICombatStatusReadback)actor.Proxy!;Assert.That(read.ReadCombatStatuses()!.Any(s=>s.StatusId==84),Is.False);
        model.Advance(.002);actor.Tick(0);Assert.That(actor.FindStatus(84,actor.GameObjectId),Is.Not.Null);
        Assert.That(read.ReadCombatStatuses()!.Any(s=>s.StatusId==84&&s.SourceEntityId==actor.EntityId),Is.True);Assert.That(read.ReadCombatStatuses()!.Any(s=>s.StatusId==1982),Is.False);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,out var reason),Is.True,reason);
        model.Advance(20);actor.Tick(0);Assert.That(actor.FindStatus(84,actor.GameObjectId),Is.Null);Assert.That(read.ReadCombatStatuses()!.Any(s=>s.StatusId==84),Is.False);
    }
    [TestCase(true,false)] [TestCase(false,true)] [TestCase(true,true)]
    public void ForeignReceiverRefusalSeparatesExactNativeAndLogicalIds(bool native,bool logical)
    {
        Create();Buff();actor.Tick(0);if(logical)actor.AddStatus(2622,10,1,true,actor.GameObjectId);
        if(native)actor.Proxy!.ReceiveStatusList([new(84,1,19,actor.EntityId),new(2622,1,10,actor.EntityId)],actor.Health,actor.Proxy.Mana,0);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,out var reason),Is.False);
        Assert.That(reason,Does.Contain("native foreign status IDs ["+(native?"2622":"")+"]"));
        Assert.That(reason,Does.Contain("logical foreign status IDs ["+(logical?"2622":"")+"]"));Assert.That(reason,Does.Contain("permitted origin status 84"));
    }
    [TestCase((ushort)786)] [TestCase((ushort)141)] [TestCase((ushort)1185)] [TestCase((ushort)2218)] [TestCase((ushort)2964)]
    public void ReviewedOutgoingPartyBuffOnlyModifiesItsOriginalParentNotTheDerivedRatio(ushort status)
    {
        Create("NIN");Buff();actor.AddStatus(status,18,3,true,game.World.Party.Get(1)!.GameObjectId);actor.Tick(0);
        model.SetPartyEffects([new(status,3,0,20,null)]);Hit("SPINNING_EDGE");Assert.That(model.Faulted,Is.False,model.Failure);
        var parent=receipts.Single(r=>r.TargetEntityId==target.EntityId&&r.State=="applied");var child=receipts.Single(r=>r.ParentExecutionId==parent.ExecutionId);
        Assert.That(child.NominalAmount,Is.EqualTo(parent.AppliedDelta/4));Assert.That(child.AppliedDelta,Is.EqualTo(child.NominalAmount));
        Assert.That(child.GlobalSequence,Is.Zero);Assert.That(child.ParentGlobalSequence,Is.EqualTo(parent.GlobalSequence));Assert.That(transport.Releases,Has.Count.EqualTo(2));
    }
    [TestCase(true,false)] [TestCase(false,true)] [TestCase(true,true)]
    public void VersionedOutgoingContextReadsActualNativeAndLogicalStatusesIndependently(bool native,bool logical)
    {
        Create();Buff();actor.Tick(0);ushort[] ids=[786,141,1185,2218,2964];var caster=game.World.Party.Get(1)!.EntityId;
        if(logical)foreach(var status in ids)actor.AddStatus(status,18,3,true,game.World.Party.Get(1)!.GameObjectId);
        if(native)actor.Proxy!.ReceiveStatusList([new(84,1,19,actor.EntityId),..ids.Select(s=>new StatusSlot(s,3,18,caster))],actor.Health,actor.Proxy.Mana,0);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,out var reason),Is.True,reason);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,out reason),Is.False,reason);
    }
    [TestCase((ushort)2622)] [TestCase((ushort)2621)] [TestCase((ushort)65000)]
    public void ReviewedBuffsDoNotHideReceivedHealingOrUnknownContext(ushort foreign)
    {
        Create();Buff();actor.AddStatus(786,18,1,true,actor.GameObjectId);actor.AddStatus(foreign,18,1,true,actor.GameObjectId);actor.Tick(0);Hit();
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(receipts.Any(r=>r.ParentExecutionId!=null),Is.False);
        Assert.That(model.HitRecoveryReason,Does.Contain("native foreign status IDs ["+(foreign==65000?"":foreign.ToString())+"]"));Assert.That(model.HitRecoveryReason,Does.Contain("logical foreign status IDs ["+foreign+"]"));
    }
    [Test]public void ClemencyZeroOriginAndUnknownChannelKeepOriginalStrictContext()
    {
        Create();actor.AddStatus(786,18,1,true,actor.GameObjectId);actor.Tick(0);
        Assert.That(owned.HasNeutralRecoveryContext(source,0,out var reason),Is.False);Assert.That(reason,Does.Contain("permitted origin status 0"));
        Assert.That(owned.HasNeutralRecoveryContext(source,0,(CombatDerivedRecoveryChannel)999,out reason),Is.False);
    }
    [Test]public void UnknownNativeOnlyStatusIsNotHiddenByReviewedOutgoingBuff()
    {
        Create();Buff();actor.Tick(0);actor.Proxy!.ReceiveStatusList([new(84,1,19,actor.EntityId),new(786,1,18,actor.EntityId),new(65000,1,18,actor.EntityId)],actor.Health,actor.Proxy.Mana,0);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,out var reason),Is.False);
        Assert.That(reason,Does.Contain("native foreign status IDs [65000]"));Assert.That(reason,Does.Contain("logical foreign status IDs []"));
    }

    [Test]public void MnkBloodbathRecoversAcrossTheActualThreeFormSequence()
    {
        Create("MNK");Buff();Hit("BOOTSHINE",sequence:"opo");actor.Tick(0);
        Assert.That(actor.FindStatus(108,actor.GameObjectId),Is.Not.Null);
        model.Advance(.6);Hit("TRUE_STRIKE",sequence:"raptor");actor.Tick(0);
        Assert.That(actor.FindStatus(109,actor.GameObjectId),Is.Not.Null);
        model.Advance(.6);Hit("SNAP_PUNCH",sequence:"coeurl");
        Assert.That(model.AppliedHitRecoveries,Is.EqualTo(3),model.HitRecoveryReason);
        var parents=receipts.Where(r=>r.TargetEntityId==target.EntityId&&r.State=="applied").ToArray();
        Assert.That(parents,Has.Length.EqualTo(3));
        foreach(var parent in parents)
            Assert.That(receipts.Single(r=>r.ParentExecutionId==parent.ExecutionId).NominalAmount,Is.EqualTo(parent.AppliedDelta/4));
        Assert.That(transport.Releases,Has.Count.EqualTo(4));
    }

    [TestCase((ushort)107)][TestCase((ushort)108)][TestCase((ushort)109)][TestCase((ushort)110)]
    [TestCase((ushort)1181)][TestCase((ushort)1182)][TestCase((ushort)2513)][TestCase((ushort)2687)]
    public void MnkOutgoingUtilityStatusesDoNotScaleTheConfirmedRecoveryTwice(ushort status)
    {
        Create("MNK");Buff();actor.AddStatus(status,10,1,true,actor.GameObjectId);actor.Tick(0);Hit("BOOTSHINE");
        Assert.That(model.AppliedHitRecoveries,Is.EqualTo(1),model.HitRecoveryReason);
        var parent=receipts.Single(r=>r.TargetEntityId==target.EntityId&&r.State=="applied");
        var child=receipts.Single(r=>r.ParentExecutionId==parent.ExecutionId);
        Assert.That(child.NominalAmount,Is.EqualTo(parent.AppliedDelta/4));Assert.That(child.GlobalSequence,Is.Zero);
    }

    [TestCase((ushort)102)][TestCase((ushort)2622)][TestCase((ushort)65000)]
    public void MnkFormsDoNotHideReceivedHealingOrUnknownStatus(ushort status)
    {
        Create("MNK");Buff();actor.AddStatus(107,10,1,true,actor.GameObjectId);actor.AddStatus(status,10,1,true,actor.GameObjectId);actor.Tick(0);
        Hit("BOOTSHINE");Assert.That(model.AppliedHitRecoveries,Is.Zero);Assert.That(receipts.Any(r=>r.ParentExecutionId!=null),Is.False);
        Assert.That(model.HitRecoveryReason,Does.Contain("logical foreign status IDs ["+status+"]"));
    }

    [Test]public void MnkNeutralContextRequiresItsJobOriginAndSpecificChannel()
    {
        Create("MNK");Buff();actor.AddStatus(108,10,1,true,actor.GameObjectId);actor.Tick(0);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit,out var reason),Is.True,reason);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,out reason),Is.False);
        Assert.That(owned.HasNeutralRecoveryContext(source,84,out reason),Is.False);
        Assert.That(owned.HasNeutralRecoveryContext(source,0,CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit,out reason),Is.False);
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=22;
        Assert.That(owned.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit,out reason),Is.False);
    }
}
