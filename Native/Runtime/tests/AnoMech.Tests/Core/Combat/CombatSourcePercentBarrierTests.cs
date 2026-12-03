using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatSourcePercentBarrierTests
{
    private sealed class FailedConversionConfirmation(OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatPercentBarrierTransport,ICombatPercentBarrierConversionTransport
    {
        private bool converting;
        public readonly List<ActionEffectData> Releases=[];public bool FailAll;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>owned.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData action){Releases.Add(action);converting=action.ActionId==34686;return owned.Emit(source,action);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyDamage(CombatActorToken source,CombatActorToken target,uint amount,uint action,Guid id)=>owned.ApplyDamage(source,target,amount,action,id);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health){if(converting||FailAll)throw new InvalidOperationException("Injected conversion confirmation failure");owned.Confirm(target,sequence,index,health);}
        public CombatNativePercentBarrierPlan? PreparePercentBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,double remaining,out string reason,Guid? executionId=null)=>owned.PreparePercentBarrier(source,target,job,action,level,remaining,out reason,executionId);
        public CombatPercentBarrierCommit CommitPercentBarrier(CombatNativePercentBarrierPlan plan,CombatResolutionResult result)=>owned.CommitPercentBarrier(plan,result);
        public CombatNativeBarrierConversionPlan? PreparePercentBarrierConversion(CombatActorToken source,IReadOnlyList<CombatActorToken> targets,uint job,uint action,int level,double remaining,out string reason)=>owned.PreparePercentBarrierConversion(source,targets,job,action,level,remaining,out reason);
        public CombatBarrierConversionCommit CommitPercentBarrierConversion(CombatNativeBarrierConversionPlan plan,IReadOnlyList<CombatResolutionResult> results)=>owned.CommitPercentBarrierConversion(plan,results);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc caster=null!,other=null!;private CombatActorToken source=null!,recipient=null!,enemy=null!;
    private readonly List<CombatResolutionResult> results=[];private readonly List<CombatConfirmedShieldBreak> breaks=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        caster=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(caster,out var a);source=a!;transport.TryBind(other,out var b);recipient=b!;
        var boss=game.World.Children.OfType<SimEnemy>().First(p=>p.SpawnConfig.IsHostile&&p.Targetable);transport.TryBind(boss,out var c);enemy=c!;
        engine=new();
    }
    [TearDown]public void End(){model?.Dispose();engine.Dispose();transport.ClearExactShields();game.Dispose();results.Clear();breaks.Clear();}
    private void Create(uint job,ICombatResolutionTransport? custom=null,bool local=false)
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=(byte)job;
        var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(job,out var preset);
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row?row with{Range=job==38&&action==16014?row.Range:100}:null;
        model=new(engine.Dispatch,custom??transport,Metadata,results.Add,"percent",CombatJobCatalog.Find(job)!.Key,source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data,local);
        model.SetFriendlyParty([source,recipient]);transport.ShieldBroken+=receipt=>{breaks.Add(receipt);model.ObserveShieldBroken(receipt);};
    }
    private void Press(string action,CombatActorToken? target=null)
    {Assert.That(model.Press(action,"shield",[target??source],true,true),Is.True);Assert.That(model.CompleteInput("shield"),Is.True,model.Failure);}
    private int Releases(uint action)=>fake.Timeline.Rows.Count(row=>row["kind"]=="ability"&&row["id"]==action.ToString()&&row["actor"]==source.EntityId.ToString("X8"));
    private CombatResolutionResult Hit(CombatActorToken target,uint shield,bool partial=false)
    {
        var fixture=IncomingDamageCalculatorTests.Fixture(target.EntityId,target.GameObjectId);
        var input=fixture with{Base=fixture.Base! with{AmountBeforeTargetDefense=partial?shield*3:shield*8+1000},ShieldAmount=shield,ShieldSource="Actual source-confirmed percentage barrier"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,target,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming presentation"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        var result=new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request);
        Assert.That(result.State,Is.EqualTo("applied"),result.Reason);return result;
    }
    [TestCase(32u,"THE_BLACKEST_NIGHT",7393u,1178,"BLACKEST_NIGHT",25,.62)]
    [TestCase(30u,"SHADE_SHIFT",2241u,488,"SHADE_SHIFT",20,.4)]
    [TestCase(25u,"MANAWARD",157u,168,"MANAWARD",30,1.114)]
    [TestCase(42u,"TEMPERA_COAT",34685u,3686,"TEMPERA_COAT",20,0)]
    [TestCase(39u,"ARCANE_CREST",24404u,2597,"CREST_OF_TIME_BORROWED",10,0)]
    [TestCase(27u,"RADIANT_AEGIS",25799u,2702,"RADIANT_AEGIS",20,.45)]
    public void FourOriginalApplicationDelaysProduceOneConfirmedExactNativeRelease(uint job,string action,uint id,int status,string key,int percent,double delay)
    {
        Create(job);var native=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;native.MaxHealth=native.Health=100003;
        Press(action);
        if(delay>0)
        {
            Assert.That(caster.FindStatus((ushort)status,caster.GameObjectId),Is.Null);Assert.That(Releases(id),Is.Zero);
            model.Advance(delay/2);Assert.That(Releases(id),Is.Zero);model.Advance(delay/2+.001);
        }
        else model.Advance(.001);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource(key),Is.EqualTo(1));
        Assert.That(caster.FindStatus((ushort)status,caster.GameObjectId),Is.Not.Null);
        var applied=results.Single(r=>r.ActionId==id&&r.State=="applied");Assert.That(applied.ShieldRemaining,Is.EqualTo(100003u*(uint)percent/100));
        Assert.That(applied.GlobalSequence,Is.GreaterThan(0));Assert.That(applied.HealthBefore,Is.EqualTo(applied.HealthAfter));
        model.CompleteInput("shield");model.Advance(1);Assert.That(Releases(id),Is.EqualTo(1));Assert.That(model.AppliedBarriers,Is.EqualTo(1));
    }
    [TestCase(0,5)] [TestCase(1,6)] [TestCase(2,7)] [TestCase(3,8)] [TestCase(4,10)]
    public void ImprovisedFinishUsesSourceStacksAndOneConfirmedEightMeterPartyPacket(int stacks,int percent)
    {
        Create(38);var owner=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;owner.MaxHealth=owner.Health=100003;
        var ally=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;ally.MaxHealth=ally.Health=200007;ally.Position=owner.Position;
        var far=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(actor=>actor!=caster&&actor!=other);
        var farActor=fake.BattleCharas.ActorAt(far.Proxy!.Slot)!;farActor.Position=owner.Position+new System.Numerics.Vector3(9,0,0);
        transport.TryBind(far,out var farToken);model.SetFriendlyParty([source,recipient,farToken!]);
        Assert.That(model.Press("IMPROVISATION","aura",[source],true,true,[source,recipient,farToken!]),Is.True);model.CompleteInput("aura");model.Advance(.9+3*stacks+.01);
        Assert.That(model.Resource("RISING_RHYTHM"),Is.EqualTo(stacks));
        Assert.That(model.Press("IMPROVISED_FINISH","finish",[source],true,true),Is.True);model.CompleteInput("finish");model.Advance(.72);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Releases(25789),Is.EqualTo(1));
        Assert.That(caster.FindStatus(2697,caster.GameObjectId),Is.Not.Null);Assert.That(other.FindStatus(2697,caster.GameObjectId),Is.Not.Null);
        Assert.That(far.FindStatus(2697,caster.GameObjectId),Is.Null);
        var applied=results.Where(r=>r.ActionId==25789&&r.State=="applied").ToArray();Assert.That(applied,Has.Length.EqualTo(2));
        Assert.That(applied.Single(r=>r.TargetEntityId==source.EntityId).ShieldRemaining,Is.EqualTo(100003u*(uint)percent/100));
        Assert.That(applied.Single(r=>r.TargetEntityId==recipient.EntityId).ShieldRemaining,Is.EqualTo(200007u*(uint)percent/100));
        Assert.That(applied.Select(r=>r.GlobalSequence).Distinct().Count(),Is.EqualTo(1));
        Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [TestCase(true)] [TestCase(false)]
    public void ImprovisedFinishFreezesPartyRosterAtPressButSamplesEightMeterPositionAtInputConfirmation(bool moveInside)
    {
        Create(38);var owner=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;owner.MaxHealth=owner.Health=100003;
        var ally=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;ally.Position=owner.Position+new System.Numerics.Vector3(moveInside?9:7,0,0);
        Assert.That(model.Press("IMPROVISED_FINISH","move",[source],true,true,[source,recipient]),Is.True);
        ally.Position=owner.Position+new System.Numerics.Vector3(moveInside?7:9,0,0);
        Assert.That(model.CompleteInput("move"),Is.True,model.Failure);model.Advance(.72);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Releases(25789),Is.EqualTo(1));
        Assert.That(other.FindStatus(2697,caster.GameObjectId),moveInside?Is.Not.Null:Is.Null);
        Assert.That(results.Count(r=>r.ActionId==25789&&r.State=="applied"),Is.EqualTo(moveInside?2:1));
    }
    [Test]public void BlackestNightOtherRecipientBreakRunsOriginalDarkArtsWithoutFakeAction()
    {
        Create(32);var native=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;native.MaxHealth=native.Health=200007;
        Press("THE_BLACKEST_NIGHT",recipient);Assert.That(model.Resource("MANA"),Is.EqualTo(7000));model.Advance(.7);
        var shield=results.Single(r=>r.ActionId==7393&&r.State=="applied").ShieldRemaining;Assert.That(shield,Is.EqualTo(50001));
        Assert.That(other.FindStatus(1178,caster.GameObjectId),Is.Not.Null);Assert.That(caster.FindStatus(1178,caster.GameObjectId),Is.Null);
        var part=Hit(recipient,shield,true);Assert.That(part.ShieldRemaining,Is.GreaterThan(0));Assert.That(model.Resource("DARK_ARTS"),Is.Zero);
        Hit(recipient,part.ShieldRemaining);Assert.That(model.Resource("DARK_ARTS"),Is.EqualTo(1));Assert.That(model.Resource("BLACKEST_NIGHT"),Is.Zero);
        model.ObserveShieldBroken(breaks.Single());Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(1));Assert.That(Releases(7393),Is.EqualTo(1));
        model.Advance(1);Assert.That(model.Press("EDGE_OF_SHADOW","edge",[enemy]),Is.True);model.Advance(1);
        Assert.That(model.Resource("DARK_ARTS"),Is.Zero,"The original Edge callback consumes Dark Arts");
    }
    [Test]public void CoatBreakInvokesOriginalCooldownReductionOnlyOnce()
    {
        Create(42);Press("TEMPERA_COAT");model.Advance(1);
        double Cooldown()=>model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_TEMPERA_COAT").GetProperty("nextStack").GetDouble();
        var before=Cooldown();Hit(source,results.Single(r=>r.ActionId==34685&&r.State=="applied").ShieldRemaining);
        Assert.That(Cooldown(),Is.EqualTo(before-60).Within(.001));Assert.That(model.Resource("TEMPERA_COAT"),Is.Zero);
        model.ObserveShieldBroken(breaks.Single());Assert.That(Cooldown(),Is.EqualTo(before-60).Within(.001));Assert.That(Releases(34685),Is.EqualTo(1));
    }
    [Test]public void GrassaConvertsCoatIntoFrozenPartyShieldsAndOnlyItsOwnerBreakRunsOriginalCooldownCallback()
    {
        Create(42);var owner=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;owner.MaxHealth=owner.Health=100003;
        var ally=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;ally.MaxHealth=ally.Health=200007;ally.Position=owner.Position;
        var far=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(actor=>actor!=caster&&actor!=other);
        var farActor=fake.BattleCharas.ActorAt(far.Proxy!.Slot)!;farActor.Position=owner.Position+new System.Numerics.Vector3(31,0,0);transport.TryBind(far,out var farToken);
        model.SetFriendlyParty([source,recipient,farToken!]);Press("TEMPERA_COAT");model.Advance(1);
        var coat=results.Single(r=>r.ActionId==34685&&r.State=="applied");
        double Cooldown()=>model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_TEMPERA_COAT").GetProperty("nextStack").GetDouble();
        var before=Cooldown();
        Assert.That(model.Press("TEMPERA_GRASSA","grassa",[source],true,true),Is.True);
        Assert.That(caster.FindStatus(3686,caster.GameObjectId),Is.Not.Null);Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Null);
        Assert.That(model.CompleteInput("grassa"),Is.True,model.Failure);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(caster.FindStatus(3686,caster.GameObjectId),Is.Null);Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Not.Null);
        Assert.That(other.FindStatus(3687,caster.GameObjectId),Is.Not.Null);Assert.That(far.FindStatus(3687,caster.GameObjectId),Is.Null);
        var converted=results.Where(r=>r.ActionId==34686&&r.State=="applied").ToArray();Assert.That(converted,Has.Length.EqualTo(2));
        Assert.That(converted.Single(r=>r.TargetEntityId==source.EntityId).ShieldRemaining,Is.EqualTo(10000));
        Assert.That(converted.Single(r=>r.TargetEntityId==recipient.EntityId).ShieldRemaining,Is.EqualTo(20000));
        Assert.That(converted.Select(r=>r.GlobalSequence).Distinct().Count(),Is.EqualTo(1));Assert.That(Cooldown(),Is.EqualTo(before));
        Hit(recipient,20000);Assert.That(model.ShieldResourceCallbacks,Is.Zero);Assert.That(model.Resource("TEMPERA_GRASSA"),Is.EqualTo(1));
        Hit(source,10000);Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(1));Assert.That(Cooldown(),Is.EqualTo(before-30));
        var lateCoat=new CombatConfirmedShieldBreak(Guid.NewGuid(),Guid.NewGuid(),coat.ExecutionId,source,source,3686,coat.ShieldRemaining);
        Assert.That(model.ObserveShieldBroken(lateCoat),Is.False);Assert.That(Cooldown(),Is.EqualTo(before-30),"Retired Coat cannot contribute its old60second reduction");
        model.ObserveShieldBroken(breaks.Last());model.CompleteInput("grassa");Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(1));
        Assert.That(Releases(34685),Is.EqualTo(1));Assert.That(Releases(34686),Is.EqualTo(1));
    }
    [TestCase(false)][TestCase(true)]public void GrassaUnconfirmedOriginalOrConflictingAllyShieldStopsWithoutFakeRollback(bool confirmedCoat)
    {
        Create(42);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Position=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Position;
        Assert.That(model.Press("TEMPERA_COAT","coat",[source],true,true),Is.True);
        if(confirmedCoat)
        {
            Assert.That(model.CompleteInput("coat"),Is.True);
            Assert.That(transport.RegisterExactShield(source,recipient,1457,500,30,"Unrelated explicitly registered fixture barrier",out var why),Is.True,why);
        }
        model.Advance(1);Assert.That(model.Press("TEMPERA_GRASSA","convert",[source],true,true),Is.True);
        Assert.That(model.CompleteInput("convert"),Is.False);Assert.That(model.Faulted,Is.True);Assert.That(Releases(34686),Is.Zero);
        Assert.That(model.Resource("TEMPERA_COAT"),Is.Zero,"Source onConfirm is retained; failure never invents a rollback");
        Assert.That(caster.FindStatus(3686,caster.GameObjectId)!=null,Is.EqualTo(confirmedCoat));Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Null);
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("convert"));Assert.That(Releases(34686),Is.Zero);
    }
    [Test]public void GrassaPostEmissionConfirmationFailurePreservesNativeCoatButStopsSourceWithoutReplayOrRollback()
    {
        Create(42,new FailedConversionConfirmation(transport));fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Position=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Position;
        Press("TEMPERA_COAT");model.Advance(1);var original=results.Single(r=>r.ActionId==34685&&r.State=="applied");
        Assert.That(model.Press("TEMPERA_GRASSA","conversion",[source],true,true),Is.True);Assert.That(model.CompleteInput("conversion"),Is.False);
        Assert.That(model.Faulted,Is.True);Assert.That(results.Last().State,Is.EqualTo("partial"));Assert.That(Releases(34686),Is.EqualTo(1));
        Assert.That(caster.FindStatus(3686,caster.GameObjectId),Is.Not.Null);Assert.That(caster.FindStatus(3687,caster.GameObjectId),Is.Null);
        Assert.That(model.Resource("TEMPERA_COAT"),Is.Zero);Assert.That(model.Resource("TEMPERA_GRASSA"),Is.EqualTo(1),"Source prediction is diagnosed as uncertain rather than silently rolled back");
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("conversion"));
        Assert.Throws<InvalidOperationException>(()=>model.ObserveShieldBroken(new(Guid.NewGuid(),Guid.NewGuid(),original.ExecutionId,source,source,3686,original.ShieldRemaining)));
        Assert.That(model.ShieldResourceCallbacks,Is.Zero);Assert.That(Releases(34686),Is.EqualTo(1));
    }
    [Test]public void CrestConfirmedBreakFreezesNearbyPartyAndHealsThroughTheSourcePeriodicScheduler()
    {
        Create(39);var owner=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;owner.MaxHealth=owner.Health=100000;
        var friend=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;friend.Position=owner.Position+new System.Numerics.Vector3(10,0,0);friend.Health=1000;
        var far=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(actor=>actor!=caster&&actor!=other);
        var farActor=fake.BattleCharas.ActorAt(far.Proxy!.Slot)!;farActor.Position=owner.Position+new System.Numerics.Vector3(16,0,0);farActor.Health=1000;
        transport.TryBind(far,out var farToken);model.SetFriendlyParty([source,recipient,farToken!]);
        Press("ARCANE_CREST");model.Advance(.1);
        Assert.That(other.FindStatus(2598,caster.GameObjectId),Is.Null,"Cast alone is not a shield break");
        var shield=results.Single(r=>r.ActionId==24404&&r.State=="applied").ShieldRemaining;
        var partial=Hit(source,shield,true);Assert.That(partial.ShieldRemaining,Is.GreaterThan(0));Assert.That(model.Resource("CREST_OF_TIME_RETURNED"),Is.Zero);
        Hit(source,partial.ShieldRemaining);Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(1));
        Assert.That(other.FindStatus(2598,caster.GameObjectId),Is.Not.Null);Assert.That(far.FindStatus(2598,caster.GameObjectId),Is.Null);
        var count=results.Count;var before=friend.Health;farActor.Position=owner.Position;
        model.ObserveShieldBroken(breaks.Single());model.Advance(15);
        var healing=results.Skip(count).Where(r=>r.State=="applied"&&r.ActionId==24404).ToArray();
        Assert.That(healing,Has.Length.EqualTo(10));Assert.That(healing.Count(r=>r.TargetEntityId==recipient.EntityId),Is.EqualTo(5));
        Assert.That(healing.All(r=>r.TargetEntityId!=farToken!.EntityId),Is.True,"Entering range later cannot join an already attached HoT");
        Assert.That(friend.Health,Is.GreaterThan(before));Assert.That(farActor.Health,Is.EqualTo(1000));
        Assert.That(model.Resource("CREST_OF_TIME_RETURNED"),Is.Zero);Assert.That(Releases(24404),Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void CrestExpiryDoesNotCreateHealing()
    {
        Create(39);Press("ARCANE_CREST");model.Advance(5.01);
        Assert.That(model.ShieldResourceCallbacks,Is.Zero);Assert.That(model.Resource("CREST_OF_TIME_RETURNED"),Is.Zero);
        Assert.That(results.Any(r=>r.ActionId==24404&&r.State=="applied"&&r.NominalAmount>0),Is.False);
    }
    [TestCase(false)][TestCase(true)]public void CrestDeadAttachedRecipientOrOwnerCancelsPendingHealing(bool ownerDies)
    {
        Create(39);var owner=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;owner.MaxHealth=owner.Health=100000;
        var friend=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;friend.Position=owner.Position;
        Press("ARCANE_CREST");model.Advance(.01);
        Hit(source,results.Single(r=>r.ActionId==24404&&r.State=="applied").ShieldRemaining);
        Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(1));if(ownerDies)owner.Health=0;else friend.Health=0;model.Advance(15);
        Assert.That(ownerDies?owner.Health:friend.Health,Is.Zero);Assert.That(model.CancelledTargets,Is.GreaterThanOrEqualTo(5));Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(results.Count(r=>r.ActionId==24404&&r.State=="applied"&&r.NominalAmount>0),Is.EqualTo(ownerDies?0:5));
    }
    [TestCase(30u,"SHADE_SHIFT",2241u,"SHADE_SHIFT")][TestCase(25u,"MANAWARD",157u,"MANAWARD")]
    [TestCase(27u,"RADIANT_AEGIS",25799u,"RADIANT_AEGIS")]
    public void OrdinaryPercentShieldBreakRetiresPresenceWithoutInventingAResourceCallback(uint job,string action,uint id,string key)
    {
        Create(job);Press(action);model.Advance(2);Hit(source,results.Single(r=>r.ActionId==id&&r.State=="applied").ShieldRemaining);
        Assert.That(model.Resource(key),Is.Zero);Assert.That(model.ConfirmedShieldBreaks,Is.EqualTo(1));Assert.That(model.ShieldResourceCallbacks,Is.Zero);
    }
    [Test]public void ExistingBarrierRefusesBeforeReleaseAndCannotRegisterPredictedTbn()
    {
        Create(32);Assert.That(transport.RegisterExactShield(source,recipient,1457,500,30,"Unrelated real native shield fixture",out var reason),Is.True,reason);
        Press("THE_BLACKEST_NIGHT",recipient);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.RejectedBarriers,Is.EqualTo(1));Assert.That(Releases(7393),Is.Zero);
        Assert.That(other.FindStatus(1178,caster.GameObjectId),Is.Null);Assert.That(model.Resource("DARK_ARTS"),Is.Zero);
        Assert.That(transport.TryPrepareShield(recipient,500,1,out _,out reason),Is.True,reason);
    }
    [Test]public void RecipientDeathBeforeDelayedApplicationProducesNoResponseOrBarrier()
    {
        Create(32);Press("THE_BLACKEST_NIGHT",recipient);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Releases(7393),Is.Zero);Assert.That(model.AppliedBarriers,Is.Zero);
        Assert.That(model.RejectedBarriers,Is.EqualTo(1));Assert.That(model.Resource("DARK_ARTS"),Is.Zero);
    }
    [Test]public void AnotherPendingCastDoesNotDelayAnAlreadyConfirmedManawardApplication()
    {
        Create(25);Press("MANAWARD");model.Advance(.8);
        Assert.That(model.Press("FIRE_III","later-cast",[enemy],false,true),Is.True);
        model.Advance(.4);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Releases(157),Is.EqualTo(1));
        Assert.That(caster.FindStatus(168,caster.GameObjectId),Is.Not.Null);
        Assert.That(results.Any(r=>r.ActionId==157&&r.State=="applied"),Is.True);
        Assert.That(results.Any(r=>r.ActionId==152&&r.State=="applied"),Is.False);
    }
    [TestCase(32u,"THE_BLACKEST_NIGHT",7393u)] [TestCase(25u,"MANAWARD",157u)] [TestCase(27u,"RADIANT_AEGIS",25799u)]
    public void CancelledPendingPercentInputKeepsOriginalSpentCooldownButNeverProjectsItsBarrier(uint job,string key,uint action)
    {
        Create(job);Assert.That(model.Press(key,"cancel",[source],true,true),Is.True);var after=model.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.That(model.CancelInput("cancel"),Is.True);Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(after));
        model.CompleteInput("cancel");model.Advance(3);Assert.That(Releases(action),Is.Zero);Assert.That(transport.CaptureExactShields(),Is.Empty);
        Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void AegisTwoSourceChargesPreserveFirstShieldInsteadOfGuessingReplacement()
    {
        Create(27);Press("RADIANT_AEGIS");model.Advance(1.1);var old=results.Single(r=>r.State=="applied").ShieldRemaining;
        Assert.That(model.Press("RADIANT_AEGIS","second",[source],true,true),Is.True);model.CompleteInput("second");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Actions().Single(a=>a.Key=="RADIANT_AEGIS").Ready,Is.False);
        Assert.That(model.RejectedBarriers,Is.EqualTo(1));Assert.That(Releases(25799),Is.EqualTo(1));
        Assert.That(transport.TryPrepareShield(source,old,1,out _,out var reason),Is.True,reason);Assert.That(model.BarrierReason,Is.Not.Null.And.Not.Empty);
    }
    [Test]public void AegisDemiWindowStillUsesOriginalSourceAvailability()
    {
        Create(27);Assert.That(model.Press("SUMMON_BAHAMUT","demi",[enemy],false,true),Is.True);model.Advance(.1);
        Assert.That(model.Actions().Single(a=>a.Key=="RADIANT_AEGIS").Ready,Is.False);Assert.That(model.Press("RADIANT_AEGIS","blocked",[source],true,true),Is.False);
        Assert.That(Releases(25799),Is.Zero);Assert.That(transport.CaptureExactShields(),Is.Empty);
    }
    [Test]public void AegisExpiryNeverInventsBreakResourceOrCooldownRefund()
    {
        Create(27);Press("RADIANT_AEGIS");model.Advance(.451);caster.Tick(30.1f);model.Advance(30);model.Advance(.1);
        Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.That(model.ConfirmedShieldBreaks,Is.Zero);Assert.That(model.ShieldResourceCallbacks,Is.Zero);
        Assert.That(caster.FindStatus(2702,caster.GameObjectId),Is.Null);Assert.That(Releases(25799),Is.EqualTo(1));Assert.That(model.Resource("RADIANT_AEGIS"),Is.Zero);
    }
    [TestCase(false)] [TestCase(true)]public void ActualPlayerAegisHasOneConfirmedReleaseOrStopsWithoutRegistering(bool fail)
    {
        var player=game.World.Party.Player!;fake.BattleCharas.Player.ClassJob=27;transport.TryBind(player,out var token);source=token!;
        var observed=new FailedConversionConfirmation(transport){FailAll=fail};Create(27,observed,true);
        Assert.That(model.Press("RADIANT_AEGIS","player",[source],true,true,nativeSequence:86),Is.True);model.CompleteInput("player");model.Advance(.451);
        Assert.That(observed.Releases,Has.Count.EqualTo(1));Assert.That(observed.Releases.Single().SourceSequence,Is.EqualTo(86));Assert.That(model.Faulted,Is.EqualTo(fail));
        if(fail){Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.Throws<InvalidOperationException>(()=>model.Advance(1));}
        else{Assert.That(player.FindStatus(2702,player.GameObjectId),Is.Not.Null);model.CompleteInput("player");model.Advance(1);}
        Assert.That(observed.Releases,Has.Count.EqualTo(1));
    }
}
