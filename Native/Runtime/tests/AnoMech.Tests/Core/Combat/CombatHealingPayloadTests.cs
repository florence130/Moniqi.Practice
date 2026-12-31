using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatHealingPayloadTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatHealingPayloadTransport,ICombatJobStateTransport,ICombatHealerBarrierTransport,ICombatHitRecoveryTransport
    {
        public readonly List<ActionEffectData> Releases=[];public bool FailConfirmation;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public readonly Dictionary<CombatActorToken, int> Reads = [];
        public bool TryRead(CombatActorToken token, out CombatActorState? actor, out string reason)
        {
            Reads[token] = Reads.GetValueOrDefault(token) + 1;
            return owned.TryRead(token, out actor, out reason);
        }
        public uint Emit(CombatActorToken source,ActionEffectData action){Releases.Add(action);return owned.Emit(source,action);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health){if(FailConfirmation)throw new InvalidOperationException("Injected recovery confirmation failure");owned.Confirm(target,sequence,index,health);}
        public CombatLayeredRecipientModifiers ReadHealingPayloadModifiers(CombatActorToken target)=>owned.ReadHealingPayloadModifiers(target);
        public bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,out string reason)=>owned.HasNeutralRecoveryContext(target,originatingStatus,out reason);
        public bool CanAttachPayloadStatus(CombatActorToken source,CombatActorToken target,ushort status,IReadOnlyList<ushort> conflicts,out string reason)=>owned.CanAttachPayloadStatus(source,target,status,conflicts,out reason);
        public bool AddPeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)=>owned.AddPeriodicStatus(source,target,status,duration);
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source,CombatActorToken target,ushort status)=>owned.PeriodicStatusState(source,target,status);
        public void RemovePeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status)=>owned.RemovePeriodicStatus(source,target,status);
        public void PresentPeriodicTick(CombatActorToken target,uint amount,bool healing)=>owned.PresentPeriodicTick(target,amount,healing);
        public void SynchronizeJobState(CombatActorToken source,string job,JsonElement state,CombatJobNativeData data,IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friends)=>owned.SynchronizeJobState(source,job,state,data,enemies,friends);
        public void ClearJobState(CombatActorToken source)=>owned.ClearJobState(source);
        public CombatNativeHealerBarrierPlan? PrepareHealerBarrier(CombatActorToken from,CombatActorToken to,uint job,uint action,int level,uint nominal,bool critical,bool et,out string reason,Guid? execution=null)
            =>owned.PrepareHealerBarrier(from,to,job,action,level,nominal,critical,et,out reason,execution);
        public CombatNativeHealerBarrierPlan? PrepareHealerBarrierAtApplication(CombatActorToken from,CombatActorToken to,uint job,uint action,int level,uint nominal,bool critical,bool et,double remaining,out string reason,Guid? execution=null)
            =>owned.PrepareHealerBarrierAtApplication(from,to,job,action,level,nominal,critical,et,remaining,out reason,execution);
        public CombatHealerBarrierCommit CommitHealerBarrier(CombatNativeHealerBarrierPlan plan,CombatResolutionResult receipt)=>owned.CommitHealerBarrier(plan,receipt);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;
    private CombatJobModelBridge? model;private SimPartyNpc actor=null!,first=null!,second=null!;
    private CombatActorToken source=null!,one=null!,two=null!;private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        actor=(SimPartyNpc)game.World.Party.Get(0)!;first=(SimPartyNpc)game.World.Party.Get(1)!;second=(SimPartyNpc)game.World.Party.Get(2)!;
        foreach(var member in new[]{actor,first,second}){member.Proxy!.SetPos(Vector3.Zero,0);var native=fake.BattleCharas.ActorAt(member.Proxy.Slot)!;native.MaxHealth=1000000;native.Health=100000;}
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);engine=new();
        owned.TryBind(actor,out var a);source=a!;owned.TryBind(first,out var b);one=b!;owned.TryBind(second,out var c);two=c!;
    }
    private void Create(string job,bool local=false,bool critical=false)
    {
        model?.Dispose();var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==job);if(!local)fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=(byte)identity.JobId;
        NpcCombatPresets.TryGet(identity.JobId,out var preset);var data=CombatJobNativeData.LoadEmbedded();
        model=new(engine.Dispatch,transport,data.Action,results.Add,"healing-payload",""+job,source,preset!.Profile,preset.Action.Formula,new{procMode=critical?"Always":"Never"},data,local);
        model.SetFriendlyParty([source,two,one]);
    }
    private CombatJobModelAction Press(string key,string sequence,CombatActorToken target,ushort native=0,bool complete=true)
    {
        var action=model!.Actions().Single(a=>a.Key==key);Assert.That(action.Ready,Is.True,action.Availability.GetRawText());
        Assert.That(model.Press(key,sequence,[target],true,true,[target],nativeSequence:native),Is.True,model.Failure);
        if(complete)Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);return action;
    }
    [TearDown]public void Stop(){model?.Dispose();model=null;engine.Dispose();game.Dispose();results.Clear();}
    [TestCase("RDM","VERCURE",350)] [TestCase("WAR","EQUILIBRIUM",1200)] [TestCase("SGE","TAUROCHOLE",700)]
    public void VersionedRecoveryUsesOriginalApplicationAndSingleFrozenRecipient(string job,string key,int potency)
    {
        Create(job);var target=job=="WAR"?source:one;var action=Press(key,"recover",target);Assert.That(action.HealingPotency,Is.EqualTo(potency));
        var delay=action.Availability.GetProperty("timeTillDamageApplication").GetDouble();model!.Advance(delay-.001);
        Assert.That(transport.Releases,Is.Empty);model.Advance(.002);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().Targets!.Single().Id.Id,Is.EqualTo(target.GameObjectId));
        Assert.That((job=="WAR"?actor:first).Health,Is.GreaterThan(100000));Assert.That(second.Health,Is.EqualTo(100000));
        model.CompleteInput("recover");model.Advance(.01);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void AuroraTwoChargesKeepTwoIndependentRecipientsAndOriginalSourceTicks()
    {
        Create("GNB");var aura=Press("AURORA","first",one);Assert.That(aura.OverTime.EnumerateArray().Any(e=>e.GetProperty("healing").GetBoolean()),Is.True);
        model!.Advance(1.1);Press("AURORA","second",two);model.Advance(1.1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.FindStatus(1835,actor.GameObjectId),Is.Not.Null);Assert.That(second.FindStatus(1835,actor.GameObjectId),Is.Not.Null);
        Assert.That(model.EffectActive(aura,one),Is.True);Assert.That(model.EffectActive(aura,two),Is.True);Assert.That(model.EffectActive(aura,source),Is.False);
        model.Advance(10);Assert.That(first.Health,Is.GreaterThan(100000));Assert.That(second.Health,Is.GreaterThan(100000));Assert.That(actor.Health,Is.EqualTo(100000));
        Assert.That(transport.Releases,Has.Count.EqualTo(2));model.Advance(10);
        Assert.That(first.FindStatus(1835,actor.GameObjectId),Is.Null);Assert.That(second.FindStatus(1835,actor.GameObjectId),Is.Null);Assert.That(model.EffectActive(aura,one),Is.False);
    }
    [Test]public void AuroraRefreshReplacesOnlyItsSameRecipientInstance()
    {
        Create("GNB");Press("AURORA","old",one);model!.Advance(1.1);Press("AURORA","refresh",one);model.Advance(1.1);model.Advance(6);
        Assert.That(model.Faulted,Is.False,model.Failure);var rows=model.Snapshot.GetProperty("healingPayloads").EnumerateArray().ToArray();
        Assert.That(rows.Single(r=>r.GetProperty("origin").GetString()=="old").GetProperty("retired").GetBoolean(),Is.True);
        Assert.That(rows.Single(r=>r.GetProperty("origin").GetString()=="refresh").GetProperty("retired").GetBoolean(),Is.False);
        Assert.That(first.ActiveStatuses.Count(s=>s.StatusId==1835&&s.SourceObject==actor.GameObjectId),Is.EqualTo(1));
    }
    [Test]public void EquilibriumHasOneDirectHealAndItsSourceTraitGatedFiveTicksOnlyOnSelf()
    {
        Create("WAR");Assert.Throws<InvalidOperationException>(()=>model!.Press("EQUILIBRIUM","wrong",[one],true,true));
        Press("EQUILIBRIUM","self",source);model!.Advance(20);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId==source.EntityId),Is.EqualTo(6));Assert.That(first.Health,Is.EqualTo(100000));
        Assert.That(actor.FindStatus(2681,actor.GameObjectId),Is.Null);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void TaurocholeConsumesOriginalGallAndRefundButCompanionBindsOnlySelectedParty()
    {
        Create("SGE");Press("TAUROCHOLE","tauro",one);model!.Advance(.671);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(model.Resource("ADDERSGALL"),Is.EqualTo(2));Assert.That(first.FindStatus(2619,actor.GameObjectId),Is.Not.Null);Assert.That(actor.FindStatus(2619,actor.GameObjectId),Is.Null);
        fake.BattleCharas.ActorAt(first.Proxy!.Slot)!.Health=0;model.Advance(.1);model.Advance(20);
        Assert.That(model.Resource("ADDERSGALL"),Is.EqualTo(3));Assert.That(first.FindStatus(2619,actor.GameObjectId),Is.Null);
    }
    [Test]public void EmptyGallIsSourceUnavailableWithoutNewCooldownOrManaMutation()
    {
        Create("SGE");for(var i=0;i<3;i++){Press("DRUOCHOLE","spend"+i,one);model!.Advance(1.1);}
        var before=model!.Snapshot.GetProperty("cooldowns").GetRawText();var mana=model.Resource("MANA");
        Assert.That(model.Actions().Single(a=>a.Key=="TAUROCHOLE").Ready,Is.False);Assert.That(model.Press("TAUROCHOLE","empty",[one],true,true),Is.False);
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(before));Assert.That(model.Resource("MANA"),Is.EqualTo(mana));
    }
    [TestCase((ushort)2618)] [TestCase((ushort)2619)]public void TaurocholePreservesExistingIncompatibleMitigationButStillDeliversItsHealing(ushort status)
    {
        Create("SGE");var existing=first.AddStatus(status,15,sourceObject:second.GameObjectId)!;fake.Frame(.01f,game.Tick);
        Press("TAUROCHOLE","conflict",one);model!.Advance(1);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.Health,Is.GreaterThan(100000));
        Assert.That(existing.IsActive,Is.True);Assert.That(first.FindStatus(2619,actor.GameObjectId),Is.Null);Assert.That(model.HealingPayloadReason,Does.Contain("conflicting"));
    }
    [Test]public void VercureCancellationAndRecipientDeathNeverCreateFallbackHealing()
    {
        Create("RDM");Press("VERCURE","cancel",one,complete:false);model!.Advance(.1);Assert.That(model.CancelInput("cancel"),Is.True);model.Advance(3);
        Assert.That(transport.Releases,Is.Empty);Press("VERCURE","dead-target",one);fake.BattleCharas.ActorAt(first.Proxy!.Slot)!.Health=0;model.Advance(3);
        Assert.That(second.Health,Is.EqualTo(100000));Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void NativeConfirmationFailureNeverAttachesOrReplaysAurora()
    {
        Create("GNB");Press("AURORA","failure",one);transport.FailConfirmation=true;model!.Advance(1);
        Assert.That(model.Faulted,Is.True);Assert.That(first.FindStatus(1835,actor.GameObjectId),Is.Null);Assert.That(first.Health,Is.EqualTo(100000));
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.Advance(3));
    }
    [Test]public void OwnerDeathRetiresAllAurorasWithoutStoppingUnrelatedSourceCooldownTime()
    {
        Create("GNB");Press("AURORA","one",one);model!.Advance(1.1);Press("AURORA","two",two);model.Advance(1.1);
        var a=first.Health;var b=second.Health;fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health=0;model.Advance(10);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.Health,Is.EqualTo(a));Assert.That(second.Health,Is.EqualTo(b));
        Assert.That(first.FindStatus(1835,actor.GameObjectId),Is.Null);Assert.That(second.FindStatus(1835,actor.GameObjectId),Is.Null);
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(),Is.EqualTo(12.2).Within(.001));
    }
    [TestCase("WAR","EQUILIBRIUM",(byte)21)] [TestCase("GNB","AURORA",(byte)37)]
    public void ActualPlayerSequenceAcknowledgesOnlyItsOriginalReleaseAndNotLaterTicks(string job,string key,byte nativeJob)
    {
        var player=game.World.Party.Player!;player.Proxy!.SetPos(Vector3.Zero,0);fake.BattleCharas.Player.ClassJob=nativeJob;
        fake.BattleCharas.Player.MaxHealth=1000000;fake.BattleCharas.Player.Health=100000;owned.TryBind(player,out var token);source=token!;
        Create(job,true);Press(key,"player",source,71);model!.Advance(20);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().SourceSequence,Is.EqualTo(71));
        Assert.That(player.Health,Is.GreaterThan(100000));Assert.That(results.Count(r=>r.State=="applied"),Is.GreaterThan(1));
        model.CompleteInput("player");model.Advance(.1);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void RecipientKrasisUsesOriginalSourceModifierInsteadOfCasterOrOtherPartyState()
    {
        Create("RDM");Press("VERCURE","plain",one);model!.Advance(3);var baseline=first.Health-100000;
        fake.BattleCharas.ActorAt(first.Proxy!.Slot)!.Health=100000;Create("RDM");
        first.AddStatus(2622,10,1,true,second.GameObjectId);first.Tick(0);Press("VERCURE","boosted",one);model!.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.Health-100000,Is.GreaterThan(baseline*1.19));
        Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(second.Health,Is.EqualTo(100000));
    }
    [Test]public void RecipientZoeIsNotMistakenForKrasisIncomingHealing()
    {
        Create("RDM");Press("VERCURE","plain",one);model!.Advance(3);var plain=first.Health-100000;
        fake.BattleCharas.ActorAt(first.Proxy!.Slot)!.Health=100000;Create("RDM");
        first.AddStatus(2611,10,1,true,second.GameObjectId);first.Tick(0);Press("VERCURE","zoe",one);model!.Advance(3);
        Assert.That(first.Health-100000,Is.EqualTo(plain));Assert.That(owned.ReadHealingPayloadModifiers(one).Krasis,Is.False);
    }
    private void Holos(string sequence="holos",bool complete=true,ushort native=0,IReadOnlyList<CombatActorToken>? party=null)
    {
        var targets=party??new[]{source,one,two};
        Assert.That(model!.Press("HOLOS",sequence,[source],true,true,targets,nativeSequence:native),Is.True,model.Failure);
        if(complete)Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);
    }
    [TestCase(false)] [TestCase(true)]public void HolosOriginalPartyApplicationHasOneReleaseAndSameCriticalHealingBarrier(bool critical)
    {
        Create("SGE",critical:critical);Assert.That(model!.Actions().Single(a=>a.Key=="HOLOS").AoeHeal,Is.True);
        Holos();model.Advance(.619);Assert.That(transport.Releases,Is.Empty);model.Advance(.002);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(3));
        foreach(var target in new[]{source,one,two})
        {
            var receipt=results.Single(r=>r.ActionId==24310&&r.TargetEntityId==target.EntityId&&r.State=="applied");
            Assert.That(receipt.NominalAmount,Is.GreaterThan(0));Assert.That(receipt.ShieldRemaining,Is.EqualTo(receipt.NominalAmount));
            Assert.That(receipt.CalculationSteps!["sourceCritical"],Is.EqualTo(critical?1:0));
        }
        foreach(var member in new[]{actor,first,second}){Assert.That(member.FindStatus(3365,actor.GameObjectId),Is.Not.Null);Assert.That(member.FindStatus(3003,actor.GameObjectId),Is.Not.Null);}
        model.CompleteInput("holos");Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]
    public void HolosStopsReadingExpiredRecipientsWithoutDroppingTheOriginalReceipt()
    {
        Create("SGE");
        Holos();
        model!.Advance(.621);
        Assert.That(first.FindStatus(3003, actor.GameObjectId), Is.Not.Null);
        model.Advance(21);
        Assert.That(first.FindStatus(3003, actor.GameObjectId), Is.Null);
        transport.Reads.Clear();
        for (var step = 0; step < 10; step++) model.Advance(.04);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(transport.Reads.GetValueOrDefault(one), Is.Zero);
        Assert.That(transport.Reads.GetValueOrDefault(two), Is.Zero);
        Assert.That(model.Snapshot.GetProperty("healingPayloads").GetArrayLength(), Is.EqualTo(1));
        Assert.That(transport.Releases, Has.Count.EqualTo(1));
    }

    [Test]
    public void HolosLosingOneMemberNeverReattachesOrRemovesAnotherMembersStatus()
    {
        Create("SGE");
        Holos();
        model!.Advance(.621);
        var survivor = second.FindStatus(3003, actor.GameObjectId);
        Assert.That(survivor, Is.Not.Null);
        var recipient = fake.BattleCharas.ActorAt(first.Proxy!.Slot)!;
        recipient.Health = 0;
        model.Advance(.1);
        recipient.Health = 100000;
        model.Advance(.1);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(first.FindStatus(3003, actor.GameObjectId), Is.Null);
        Assert.That(second.FindStatus(3003, actor.GameObjectId), Is.SameAs(survivor));
        Assert.That(transport.Releases, Has.Count.EqualTo(1));
    }

    [Test]public void HolosActualRecipientKrasisAffectsOnlyItsHealingAndNominalShield()
    {
        Create("SGE");first.AddStatus(2622,10,1,true,second.GameObjectId);first.Tick(0);Holos();model!.Advance(.621);
        Assert.That(model.Faulted,Is.False,model.Failure);var plain=results.Single(r=>r.TargetEntityId==source.EntityId&&r.State=="applied");var boosted=results.Single(r=>r.TargetEntityId==one.EntityId&&r.State=="applied");
        Assert.That(boosted.NominalAmount,Is.GreaterThan(plain.NominalAmount*1.19));Assert.That(boosted.ShieldRemaining,Is.EqualTo(boosted.NominalAmount));
    }
    [Test]public void HolosFiltersFarAndDepartedRecipientsWithoutInventingNewPartyTargets()
    {
        Create("SGE");first.Proxy!.SetPos(new Vector3(100,0,0),0);Holos();fake.BattleCharas.ActorAt(second.Proxy!.Slot)!.Health=0;model!.Advance(.621);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(1));
        Assert.That(first.Health,Is.EqualTo(100000));Assert.That(first.FindStatus(3003,actor.GameObjectId),Is.Null);Assert.That(first.FindStatus(3365,actor.GameObjectId),Is.Null);
        Assert.That(second.FindStatus(3003,actor.GameObjectId),Is.Null);Assert.That(second.FindStatus(3365,actor.GameObjectId),Is.Null);
        first.Proxy.SetPos(Vector3.Zero,0);model.Advance(1);Assert.That(first.FindStatus(3003,actor.GameObjectId),Is.Null);
    }
    [Test]public void HolosPreservesExistingShieldButStillDeliversHealingAndMitigation()
    {
        Create("SGE");Assert.That(owned.RegisterExactShield(source,one,1457,500,30,"Independent shield fixture",out var reason),Is.True,reason);
        Holos();model!.Advance(.621);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.Health,Is.GreaterThan(100000));
        Assert.That(first.FindStatus(1457,actor.GameObjectId),Is.Not.Null);Assert.That(first.FindStatus(3365,actor.GameObjectId),Is.Null);Assert.That(first.FindStatus(3003,actor.GameObjectId),Is.Not.Null);
        Assert.That(model.RejectedBarriers,Is.EqualTo(1));Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void HolosLateNativeCompletionKeepsOriginalCompanionAndShieldExpiry()
    {
        Create("SGE");Holos(complete:false);model!.Advance(1);Assert.That(transport.Releases,Is.Empty);model.CompleteInput("holos");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.FindStatus(3003,actor.GameObjectId)!.RemainingTime,Is.EqualTo(19.62).Within(.005));
        Assert.That(first.FindStatus(3365,actor.GameObjectId)!.RemainingTime,Is.EqualTo(29.62).Within(.005));Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void HolosCancelledPendingInputNeverCompletesFromItsOriginalResourceGrant()
    {
        Create("SGE");Holos(complete:false);model!.CancelInput("holos");model.CompleteInput("holos");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Is.Empty);Assert.That(owned.CaptureExactShields(),Is.Empty);Assert.That(first.Health,Is.EqualTo(100000));
    }
    [Test]public void HolosNativeConfirmationFailureCannotProjectPredictedPartyStatuses()
    {
        Create("SGE");Holos();transport.FailConfirmation=true;model!.Advance(.621);Assert.That(model.Faulted,Is.True);
        Assert.That(owned.CaptureExactShields(),Is.Empty);Assert.That(first.FindStatus(3003,actor.GameObjectId),Is.Null);Assert.That(first.FindStatus(3365,actor.GameObjectId),Is.Null);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.Advance(1));
    }
    [Test]public void HolosEachConfirmedNativeBreakRetiresOnlyThatExactInstanceWithoutNewResourceOrCast()
    {
        Create("SGE");Holos();model!.Advance(.621);
        var boss=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);boss.Proxy!.SetPos(Vector3.Zero,0);owned.TryBind(boss,out var enemy);
        var breaks=new List<CombatConfirmedShieldBreak>();owned.ShieldBroken+=receipt=>{breaks.Add(receipt);model.ObserveShieldBroken(receipt);};
        foreach(var token in new[]{one,two,source})
        {
            var shield=results.Single(r=>r.ActionId==24310&&r.TargetEntityId==token.EntityId&&r.State=="applied").ShieldRemaining;
            var fixture=AnoMech.Tests.Core.Combat.IncomingDamageCalculatorTests.Fixture(token.EntityId,token.GameObjectId);
            fixture=fixture with{Base=fixture.Base! with{AmountBeforeTargetDefense=shield*8+1000},ShieldAmount=shield,ShieldSource="Actual confirmed Holos barrier fixture"};
            var request=new CombatResolutionRequest(Guid.NewGuid(),enemy!,token,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
                new(100,0,0,0,1,"Explicit fake incoming presentation"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:fixture);
            var receipt=new CombatResolutionService(new CombatActionCatalog([]),owned).Resolve(request);Assert.That(receipt.State,Is.EqualTo("applied"),receipt.Reason);
            Assert.That(model.Resource("HOLOSAKOS"),Is.EqualTo(token==source?0:1));
        }
        Assert.That(breaks,Has.Count.EqualTo(3));Assert.That(model.ConfirmedShieldBreaks,Is.EqualTo(3));Assert.That(model.ShieldResourceCallbacks,Is.Zero);
        Assert.That(model.ObserveShieldBroken(breaks[0]),Is.False);Assert.That(model.ConfirmedShieldBreaks,Is.EqualTo(3));Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void HolosActualPlayerPartyInputAcknowledgesOnceAcrossAllRecipients()
    {
        var player=game.World.Party.Player!;player.Proxy!.SetPos(Vector3.Zero,0);fake.BattleCharas.Player.ClassJob=40;
        fake.BattleCharas.Player.MaxHealth=1000000;fake.BattleCharas.Player.Health=100000;owned.TryBind(player,out var token);source=token!;
        Create("SGE",true);Holos(native:89);model!.Advance(.621);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().SourceSequence,Is.EqualTo(89));Assert.That(transport.Releases.Single().Targets,Has.Count.EqualTo(3));
        Assert.That(first.FindStatus(3365,player.GameObjectId),Is.Not.Null);Assert.That(first.FindStatus(3003,player.GameObjectId),Is.Not.Null);
        model.CompleteInput("holos");model.Advance(1);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void HolosPartyScopeRejectsOwnedNonpartyFriendlyWithoutSpendingSourceCooldown()
    {
        Create("SGE");var boss=game.World.Children.OfType<SimEnemy>().First();var friend=game.World.SpawnEnemy(new(boss.SpawnConfig.BNpcBaseId,Targetable:true,IsHostile:false,MaxHealth:10000,InitialHealth:1000))!;
        owned.TryBind(friend,out var ally);var before=model!.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.Throws<InvalidOperationException>(()=>Holos(party:new[]{source,ally!}));
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(before));Assert.That(transport.Releases,Is.Empty);
    }
    [Test]public void ClemencyDependsOnActualOtherPartyHealingAndSharesOnlyItsParentIdentity()
    {
        Create("PLD");var action=Press("CLEMENCY","clemency",one);Assert.That(action.HealingPotency,Is.EqualTo(1000));model!.Advance(4);
        Assert.That(model.Faulted,Is.False,model.Failure);var primary=results.Single(r=>r.TargetEntityId==one.EntityId&&r.State=="applied");var secondary=results.Single(r=>r.ParentExecutionId==primary.ExecutionId);
        Assert.That(secondary.NominalAmount,Is.EqualTo(primary.AppliedDelta/2));Assert.That(secondary.AppliedDelta,Is.EqualTo(secondary.NominalAmount));
        Assert.That(secondary.GlobalSequence,Is.Zero);Assert.That(secondary.ParentGlobalSequence,Is.EqualTo(primary.GlobalSequence));Assert.That(secondary.ResponseEmissionStarted,Is.False);
        Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(second.Health,Is.EqualTo(100000));model.CompleteInput("clemency");model.Advance(.1);Assert.That(model.AppliedDependentRecoveries,Is.EqualTo(1));
    }
    [Test]public void ClemencySelfHasOnlyItsPrimaryRestoration()
    {Create("PLD");Press("CLEMENCY","self",source);model!.Advance(4);Assert.That(actor.Health,Is.GreaterThan(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);Assert.That(results.Count(r=>r.State=="applied"),Is.EqualTo(1));}
    [Test]public void ClemencyOwnedNonpartyFriendlyGetsPrimaryWithoutPartyDependentRecovery()
    {
        Create("PLD");var original=game.World.Children.OfType<SimEnemy>().First();var friend=game.World.SpawnEnemy(new(original.SpawnConfig.BNpcBaseId,Targetable:true,IsHostile:false,MaxHealth:1000000,InitialHealth:100000))!;
        friend.Proxy!.SetPos(Vector3.Zero,0);owned.TryBind(friend,out var target);Press("CLEMENCY","ally",target!);model!.Advance(4);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(friend.Health,Is.GreaterThan(100000));Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);
    }
    [TestCase(1000000u)] [TestCase(999999u)]public void ClemencyOverhealDependencyIsExplicitlyUnsupported(uint health)
    {
        Create("PLD");fake.BattleCharas.ActorAt(first.Proxy!.Slot)!.Health=health;Press("CLEMENCY","overheal",one);model!.Advance(4);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(first.Health,Is.EqualTo(1000000));Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);
        Assert.That(model.DependentRecoveryReason,Does.Contain("overheal"));Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void ClemencyActualRecipientModifierDoesNotBecomeASecondSelfModifier()
    {
        Create("PLD");first.AddStatus(2622,10,1,true,second.GameObjectId);first.Tick(0);Press("CLEMENCY","modifier",one);model!.Advance(4);
        Assert.That(model.Faulted,Is.False,model.Failure);var primary=results.Single(r=>r.TargetEntityId==one.EntityId&&r.State=="applied");Assert.That(results.Single(r=>r.ParentExecutionId==primary.ExecutionId).NominalAmount,Is.EqualTo(primary.AppliedDelta/2));
    }
    [Test]public void ClemencyUnknownSelfReceiverModifierRefusesOnlySecondaryRecovery()
    {Create("PLD");actor.AddStatus(2622,10,1,true,actor.GameObjectId);actor.Tick(0);Press("CLEMENCY","unknown",one);model!.Advance(4);Assert.That(first.Health,Is.GreaterThan(100000));Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);Assert.That(model.DependentRecoveryReason,Does.Contain("neutral"));}
    [Test]public void ClemencyCancelledCastAndNativeFailureCannotProduceSecondaryRecovery()
    {
        Create("PLD");Press("CLEMENCY","cancel",one,complete:false);model!.Advance(.1);model.CancelInput("cancel");model.Advance(4);Assert.That(transport.Releases,Is.Empty);
        Press("CLEMENCY","failure",one);transport.FailConfirmation=true;model.Advance(4);Assert.That(model.Faulted,Is.True);Assert.That(model.AppliedDependentRecoveries,Is.Zero);Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void ClemencyOriginalCastManaConfirmationIsSourceOwned()
    {
        Create("PLD");Press("CLEMENCY","mana",one);var lowest=10000m;for(var i=0;i<30;i++){model!.Advance(.1);lowest=Math.Min(lowest,model.Resource("MANA"));}
        Assert.That(lowest,Is.EqualTo(8000));Assert.That(model!.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void ClemencyActualPlayerSequenceIsNotReusedForDependentRestoration()
    {
        var player=game.World.Party.Player!;player.Proxy!.SetPos(Vector3.Zero,0);fake.BattleCharas.Player.ClassJob=19;fake.BattleCharas.Player.MaxHealth=1000000;fake.BattleCharas.Player.Health=100000;
        owned.TryBind(player,out var token);source=token!;Create("PLD",true);Press("CLEMENCY","player",one,94);model!.Advance(4);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(transport.Releases,Has.Count.EqualTo(1));Assert.That(transport.Releases.Single().SourceSequence,Is.EqualTo(94));
        Assert.That(results.Single(r=>r.ParentExecutionId!=null).GlobalSequence,Is.Zero);Assert.That(model.AppliedDependentRecoveries,Is.EqualTo(1));
    }
    [Test]public void ClemencyTargetDeathBeforeApplicationDoesNotInventSelfRestoration()
    {Create("PLD");Press("CLEMENCY","target-dead",one);fake.BattleCharas.ActorAt(first.Proxy!.Slot)!.Health=0;model!.Advance(4);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(actor.Health,Is.EqualTo(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);Assert.That(transport.Releases,Is.Empty);}
    [Test]public void ClemencyOwnerDeathStopsPendingPrimaryAndDependentHealing()
    {Create("PLD");Press("CLEMENCY","owner-dead",one);fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health=0;model!.Advance(4);Assert.That(first.Health,Is.EqualTo(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);Assert.That(transport.Releases,Is.Empty);}
    [Test]public void ClemencyAfterSourceConfirmCancellationKeepsSpentManaWithoutNativeReplay()
    {
        Create("PLD");Press("CLEMENCY","late-cancel",one,complete:false);model!.Advance(4);Assert.That(model.Resource("MANA"),Is.LessThan(10000));Assert.That(transport.Releases,Is.Empty);
        model.CancelInput("late-cancel");model.CompleteInput("late-cancel");model.Advance(.1);Assert.That(transport.Releases,Is.Empty);Assert.That(first.Health,Is.EqualTo(100000));Assert.That(model.AppliedDependentRecoveries,Is.Zero);
    }
}
