using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatMantraTests
{
    private FakeGame fake=null!; private Game game=null!; private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!; private CombatJobNativeData data=null!;
    private CombatJobModelBridge monk=null!,healer=null!;
    private SimPartyNpc owner=null!,recipient=null!,distant=null!;
    private CombatActorToken source=null!,target=null!,far=null!;
    private readonly List<CombatResolutionResult> results=[];
    [SetUp] public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var bots=game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();foreach(var b in bots){b.AiEnabled=false;b.SetPosition(Vector3.Zero);}
        recipient=bots.First(b=>b.ClassJob==24);owner=bots.First(b=>b!=recipient);distant=bots.First(b=>b!=recipient&&b!=owner);
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=20;distant.SetPosition(new Vector3(40,0,0));
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(owner,out var t);source=t!;
        transport.TryBind(recipient,out t);target=t!;transport.TryBind(distant,out t);far=t!;data=CombatJobNativeData.LoadEmbedded();engine=new();
        monk=Create(20,source,"monk");healer=Create(24,target,"healer");
    }
    private CombatJobModelBridge Create(uint job,CombatActorToken actor,string id)
    {NpcCombatPresets.TryGet(job,out var p);var m=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,results.Add,id,CombatJobCatalog.Find(job)!.Key,actor,p!.Profile,p.Action.Formula,nativeData:data);m.SetFriendlyParty([source,target,far]);return m;}
    [TearDown] public void Stop(){monk.Dispose();healer.Dispose();engine.Dispose();game.Dispose();results.Clear();}
    private void Press(CombatJobModelBridge m,string key,string sequence,CombatActorToken t)
    {Assert.That(m.Press(key,sequence,[t],true,true),Is.True,m.Failure);Assert.That(m.CompleteInput(sequence),Is.True,m.Failure);}
    private void Sync(){transport.SynchronizePartyEffects(source,monk.ConfirmedGrants(),data.Action);fake.Frame(0,game.World.Tick);}
    private uint Heal(string key,string sequence)
    {Press(healer,key,sequence,target);healer.Advance(3);return results.Last(r=>r.ActionId==healer.Actions().Single(a=>a.Key==key).ActionId&&r.NominalAmount>0).NominalAmount;}
    [Test] public void ConfirmedApplicationWaitsOnePointFiveSecondsAndLastsFifteenWithFrozenRadius()
    {
        recipient.SetPosition(new Vector3(30,0,0));Press(monk,"MANTRA","mantra",source);monk.Advance(1.49);Sync();
        Assert.That(monk.ConfirmedGrants().Where(g=>g.SourceKey=="MANTRA"),Is.Empty);Assert.That(recipient.FindStatus(102,owner.GameObjectId),Is.Null);
        monk.Advance(.02);Sync();var grant=monk.ConfirmedGrants().Single(g=>g.SourceKey=="MANTRA");
        Assert.That(grant.Remaining,Is.EqualTo(14.99).Within(.001));Assert.That(owner.FindStatus(102,owner.GameObjectId),Is.Not.Null);
        Assert.That(recipient.FindStatus(102,owner.GameObjectId),Is.Not.Null);Assert.That(distant.FindStatus(102,owner.GameObjectId),Is.Null);
        distant.SetPosition(Vector3.Zero);Sync();Assert.That(distant.FindStatus(102,owner.GameObjectId),Is.Null);
        monk.Advance(15);Sync();Assert.That(recipient.FindStatus(102,owner.GameObjectId),Is.Null);
    }
    [TestCase("CURE")][TestCase("TETRAGRAMMATON")]
    public void ConfirmedOwnedGrantRaisesSpellAndAbilityHealingTenPercent(string key)
    {
        var baseline=Heal(key,"baseline");healer.Dispose();healer=Create(24,target,"buffed-healer");
        Press(monk,"MANTRA","mantra",source);monk.Advance(1.51);Sync();
        Assert.That(transport.ReadReceivedHealingEffects(target).Single().StatusId,Is.EqualTo(102));
        Assert.That(Heal(key,"buffed"),Is.EqualTo((uint)(baseline*1.1m)).Within(1));
    }
    [Test] public void UnconfirmedAndReplacedSameIdentityStatusCannotAuthorizeHealing()
    {
        recipient.AddStatus(102,15,sourceObject:owner.GameObjectId);fake.Frame(0,game.World.Tick);
        Assert.Throws<InvalidOperationException>(()=>transport.ReadReceivedHealingEffects(target));recipient.RemoveStatus(102,owner.GameObjectId);
        Press(monk,"MANTRA","mantra",source);monk.Advance(1.51);Sync();recipient.RemoveStatus(102,owner.GameObjectId);
        recipient.AddStatus(102,15,sourceObject:owner.GameObjectId);fake.Frame(0,game.World.Tick);
        Assert.Throws<InvalidOperationException>(()=>transport.ReadReceivedHealingEffects(target));
    }
    [Test] public void UnknownNativeProviderFaultsBeforeAnyHealingResponse()
    {
        Press(monk,"MANTRA","mantra",source);monk.Advance(1.51);Sync();
        var native=fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!;
        var key=native.Statuses.Keys.Single(k=>k.StatusId==102);native.Statuses[key]=native.Statuses[key] with{SourceEntityId=123456};
        var before=fake.BattleCharas.ActionEffects.Count;
        Assert.Throws<InvalidOperationException>(()=>healer.Press("CURE","unknown-provider",[target],true,true));
        Assert.That(healer.Faulted,Is.True);Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(before));
    }
    [Test] public void WrongJobOrBelowUnlockGrantCannotProjectStatus()
    {
        Press(monk,"MANTRA","mantra",source);monk.Advance(1.51);
        var grant=monk.ConfirmedGrants().Single(g=>g.SourceKey=="MANTRA");
        Assert.Throws<InvalidOperationException>(()=>transport.SynchronizePartyEffects(source,[grant with{SourceLevel=41}],data.Action));
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=21;
        Assert.Throws<InvalidOperationException>(()=>transport.SynchronizePartyEffects(source,[grant],data.Action));
        Assert.That(recipient.FindStatus(102,owner.GameObjectId),Is.Null);
    }
    private CombatConfirmedIncomingDamage EarthHit()
    {
        var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);transport.TryBind(enemy,out var from);
        Assert.That(transport.TryReadReviewedMitigationStages(source,out var stages,out var reason),Is.True,reason);
        var input=AnoMech.Tests.Core.Combat.IncomingDamageCalculatorTests.Fixture(source.EntityId,source.GameObjectId);
        input=input with{OrderedStages=input.OrderedStages!.SelectMany(s=>s.Kind==IncomingDamageStageKind.Mitigation?stages:new[]{s}).ToArray()};
        var receipts=new List<CombatConfirmedIncomingDamage>();transport.IncomingDamageConfirmed+=receipts.Add;
        var request=new CombatResolutionRequest(Guid.NewGuid(),from!,source,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Explicit synthetic incoming context"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        Assert.That(new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request).State,Is.EqualTo("applied"));
        transport.IncomingDamageConfirmed-=receipts.Add;return receipts.Single();
    }
    private void Riddle(){Press(monk,"RIDDLE_OF_EARTH","riddle",source);monk.Advance(1);fake.Frame(0,game.World.Tick);}
    [Test] public void RiddleHasNoImmediateHealAndConfirmedInjuryStartsOwnedHotOnce()
    {
        Assert.That(monk.Actions().Single(a=>a.Key=="RIDDLE_OF_EARTH").HealingPotency,Is.Zero);Riddle();
        Assert.That(results.Any(r=>r.ActionId==7394&&r.NominalAmount>0),Is.False);Assert.That(owner.FindStatus(1179,owner.GameObjectId),Is.Not.Null);
        Assert.That(owner.FindStatus(3841,owner.GameObjectId),Is.Not.Null);Assert.That(owner.FindStatus(1180,owner.GameObjectId),Is.Null);
        var receipt=EarthHit();Assert.That(receipt.HealthDamage,Is.EqualTo(1224));
        Assert.That(monk.ObserveIncomingDamage(receipt,1),Is.True);Assert.That(monk.ObserveIncomingDamage(receipt,1),Is.False);
        Assert.That(owner.FindStatus(1180,owner.GameObjectId),Is.Not.Null);monk.Advance(4);
        Assert.That(monk.Faulted,Is.False,monk.Failure);Assert.That(results.Any(r=>r.ActionId==7394&&r.GlobalSequence==0&&r.NominalAmount>0),Is.True,monk.Snapshot.GetProperty("events").GetRawText());
    }
    [Test] public void ShieldOnlyAndLateInjuryCannotInventResolve()
    {
        Riddle();var receipt=EarthHit();
        Assert.That(monk.ObserveIncomingDamage(receipt with{HealthAfter=receipt.HealthBefore,ShieldAbsorbed=1000},1),Is.False);
        Assert.That(owner.FindStatus(1180,owner.GameObjectId),Is.Null);monk.Advance(10);
        Assert.That(owner.FindStatus(1179,owner.GameObjectId),Is.Null);
        Assert.That(monk.ObserveIncomingDamage(receipt with{ReceiptId=Guid.NewGuid()},11),Is.False);Assert.That(owner.FindStatus(1180,owner.GameObjectId),Is.Null);
    }
    [Test] public void ConfirmedMantraAndRiddleKeepOnlyRiddleIncomingReduction()
    {
        Press(monk,"MANTRA","mantra",source);monk.Advance(1.51);Sync();Riddle();
        Assert.That(transport.TryReadReviewedMitigationStages(source,out var stages,out var reason),Is.True,reason);
        Assert.That(stages.Count(s=>s.Numerator!=s.Denominator),Is.EqualTo(1));Assert.That(stages.Single().Numerator,Is.EqualTo(80));
    }
    [Test] public void ReplyUsesThreeHundredOrFiveHundredAtItsSourceConfirmation()
    {
        Riddle();Assert.That(monk.Actions().Single(a=>a.Key=="EARTHS_REPLY").HealingPotency,Is.EqualTo(300));
        Press(monk,"EARTHS_REPLY","base-reply",source);monk.Advance(2);var baseline=results.Last(r=>r.ActionId==36944).NominalAmount;
        monk.Dispose();monk=Create(20,source,"enhanced-monk");Riddle();var receipt=EarthHit();Assert.That(monk.ObserveIncomingDamage(receipt,1),Is.True);
        fake.Frame(0,game.World.Tick);Assert.That(monk.Actions().Single(a=>a.Key=="EARTHS_REPLY").HealingPotency,Is.EqualTo(500));
        Press(monk,"EARTHS_REPLY","enhanced-reply",source);monk.Advance(2);
        Assert.That(results.Last(r=>r.ActionId==36944).NominalAmount,Is.EqualTo((uint)(baseline*5m/3m)).Within(2));
        Assert.That(CombatJobNativeData.LoadEmbedded().Status("MNK","EARTHS_RESOLVE"),Is.Null,"Raw source100 metadata remains unchanged.");
    }
    [Test] public void ResolveExpiresWithoutReplyAndLostNativeIdentityCannotAuthorizeEnhancedReply()
    {
        Riddle();var receipt=EarthHit();Assert.That(monk.ObserveIncomingDamage(receipt,1),Is.True);monk.Advance(15.1);
        Assert.That(owner.FindStatus(1180,owner.GameObjectId),Is.Null);Assert.That(monk.Actions().Single(a=>a.Key=="EARTHS_REPLY").HealingPotency,Is.EqualTo(300));
        monk.Dispose();monk=Create(20,source,"lost-monk");Riddle();receipt=EarthHit();Assert.That(monk.ObserveIncomingDamage(receipt,1),Is.True);
        owner.RemoveStatus(1180,owner.GameObjectId);fake.Frame(0,game.World.Tick);var before=monk.Snapshot.GetRawText();
        Assert.Throws<InvalidOperationException>(()=>monk.Press("EARTHS_REPLY","lost-reply",[source],true,true));Assert.That(monk.Snapshot.GetRawText(),Is.EqualTo(before));
    }
    [Test] public void ReplyFreezesOnlyOwnedLivingPartyWithinFiveYalms()
    {
        recipient.SetPosition(new Vector3(5,0,0));Riddle();var receipt=EarthHit();Assert.That(monk.ObserveIncomingDamage(receipt,1),Is.True);fake.Frame(0,game.World.Tick);
        var foreign=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a!=owner&&a!=recipient&&a!=distant);transport.TryBind(foreign,out var token);
        var before=monk.Snapshot.GetRawText();
        Assert.Throws<InvalidOperationException>(()=>monk.Press("EARTHS_REPLY","foreign",[source],true,true,[token!]));
        Assert.That(monk.Snapshot.GetRawText(),Is.EqualTo(before));
        Press(monk,"EARTHS_REPLY","circle",source);recipient.SetPosition(new Vector3(40,0,0));distant.SetPosition(Vector3.Zero);monk.Advance(2);
        var hits=results.Where(r=>r.ActionId==36944&&r.NominalAmount>0).ToArray();
        Assert.That(hits.Select(r=>r.TargetEntityId),Is.EquivalentTo(new[]{source.EntityId,target.EntityId}));
        Assert.That(hits.Select(r=>r.NominalAmount).Distinct().Count(),Is.EqualTo(1));
        var expected=CombatSourceHealingCalculator.Calculate(500,NpcCombatPresets.TryGet(20,out var p)?p!.Profile:throw new InvalidOperationException());
        Assert.That(hits[0].NominalAmount,Is.GreaterThanOrEqualTo(expected.Baseline));
    }
    [Test] public void DistinctInjuryRefreshesResolveWithFreshTickNode()
    {
        Riddle();var first=EarthHit();Assert.That(monk.ObserveIncomingDamage(first,1),Is.True);monk.Advance(3);
        fake.Frame(0,game.World.Tick);var second=EarthHit();Assert.That(monk.ObserveIncomingDamage(second,4),Is.True);
        Assert.That(owner.FindStatus(1180,owner.GameObjectId)!.RemainingTime,Is.EqualTo(15).Within(.01));results.Clear();monk.Advance(12);
        Assert.That(monk.Faulted,Is.False,monk.Failure);Assert.That(results.Count(r=>r.ActionId==7394&&r.GlobalSequence==0&&r.NominalAmount>0),Is.GreaterThanOrEqualTo(3));
    }
    private CombatJobPartyResourceGrant Brotherhood()
    {Press(monk,"BROTHERHOOD","brotherhood",source);monk.Advance(1);Sync();return monk.ConfirmedPartyResourceGrants().Single(g=>g.Resource=="MEDITATIVE_BROTHERHOOD");}
    [Test]
    public void MeditativeBrotherhoodIsReadableBeforeTheNextPartyTick()
    {
        Press(monk, "BROTHERHOOD", "first-weave", source);
        monk.Advance(1);
        var grants = monk.ConfirmedGrants();
        var meditative = grants.Single(g => g.SourceKey == "MEDITATIVE_BROTHERHOOD");
        transport.SynchronizePartyEffects(source, grants, data.Action);
        Assert.That(transport.ReadBrotherhoodLifetime(source, meditative.Sequence, meditative.Revision), Is.EqualTo("active"));
        Assert.That(transport.ReadBrotherhoodLifetime(source, meditative.Sequence, meditative.Revision, target), Is.EqualTo("active"));
    }

    private JsonElement Chakra=>monk.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="CHAKRA");
    [Test] public void MeditativeGrantRejectsUnreviewedProviderPayloadBeforeStatusProjection()
    {
        Press(monk,"BROTHERHOOD","brotherhood",source);monk.Advance(1);
        var grant=monk.ConfirmedGrants().Single(g=>g.SourceKey=="MEDITATIVE_BROTHERHOOD");
        foreach(var invalid in new[]{grant with{SourceLevel=69},grant with{SourceLevel=100},grant with{ActionId=65},
            grant with{SourceKey="BROTHERHOOD"},grant with{Scope="self"},grant with{Stacks=2},grant with{Remaining=21}})
            Assert.Throws<InvalidOperationException>(()=>transport.SynchronizePartyEffects(source,[invalid],data.Action));
        Assert.That(owner.FindStatus(1182,owner.GameObjectId),Is.Null);
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=21;
        Assert.Throws<InvalidOperationException>(()=>transport.SynchronizePartyEffects(source,[grant],data.Action));
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=20;
        Sync();Assert.That(owner.FindStatus(1182,owner.GameObjectId),Is.Not.Null);
        Assert.That(CombatJobNativeData.LoadEmbedded().Status("MNK","MEDITATIVE_BROTHERHOOD"),Is.Null);
    }
    [TestCase(false)][TestCase(true)] public void ConfirmedMeditativeLossRestoresFiveCapacityAndClampsOnlyOverflow(bool overflow)
    {
        var grant=Brotherhood();Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(10));
        if(overflow)for(var i=0;i<200&&monk.Resource("CHAKRA")<8;i++)
        {
            var action=new CombatJobConfirmedAction(Guid.NewGuid(),target,"synthetic-confirmed"+i,120,"spell",24,1,1,1,1,true,false);
            monk.ObservePartyAction(action,grant,1,1);
        }
        var before=monk.Resource("CHAKRA");Assert.That(before,overflow?Is.GreaterThan(5):Is.EqualTo(5));
        owner.RemoveStatus(1182,owner.GameObjectId);fake.Frame(0,game.World.Tick);monk.Advance(0);
        Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(5));Assert.That(monk.Resource("CHAKRA"),Is.EqualTo(Math.Min(before,5)));
        Assert.That(monk.Resource("BROTHERHOOD"),Is.EqualTo(1),"Attack buff is independent.");monk.Advance(0);Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(5));
    }
    [Test] public void ReplacedOrForeignNativeStatusCannotAuthorizeCapacityRetirement()
    {
        Brotherhood();owner.RemoveStatus(1182,owner.GameObjectId);owner.AddStatus(1182,19,sourceObject:owner.GameObjectId);fake.Frame(0,game.World.Tick);
        Assert.Throws<InvalidOperationException>(()=>monk.Advance(0));Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(10));
    }
    [Test] public void NaturalBrotherhoodExpiryRestoresCapacityOnOriginalClock()
    {Brotherhood();monk.Advance(19);Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(10));monk.Advance(1);Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(5));}
    [Test] public void FirstPartyReceiptAfterOwnerLossKeepsOtherExactStatusAndAuthoredWindow()
    {
        var grant=Brotherhood();var before=monk.Resource("CHAKRA");
        owner.RemoveStatus(1182,owner.GameObjectId);fake.Frame(0,game.World.Tick);
        var action=new CombatJobConfirmedAction(Guid.NewGuid(),target,"after-loss",120,"spell",24,1,1,1,1,true,false);
        Assert.That(monk.ObservePartyAction(action,grant,1,1),Is.True);Sync();
        Assert.That(recipient.FindStatus(1182,owner.GameObjectId),Is.Not.Null);Assert.That(owner.FindStatus(1182,owner.GameObjectId),Is.Null);
        Assert.That(monk.ConfirmedPartyResourceGrants().Single().End,Is.EqualTo(grant.End));
        Assert.That(monk.ObservePartyAction(action,grant,1,1),Is.False);
        Assert.That(monk.Resource("CHAKRA"),Is.EqualTo(Math.Min(before,5)));Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(5));Assert.That(monk.Faulted,Is.False,monk.Failure);
        Assert.Throws<InvalidOperationException>(()=>monk.ObservePartyAction(action,grant with{End=grant.End+1},1,1));
        Assert.Throws<InvalidOperationException>(()=>monk.ObservePartyAction(action with{ReceiptId=Guid.Empty},grant,1,1));
        monk.Advance(19);Sync();Assert.That(recipient.FindStatus(1182,owner.GameObjectId),Is.Not.Null);
        monk.Advance(1);Sync();Assert.That(recipient.FindStatus(1182,owner.GameObjectId),Is.Null);
    }
    [TestCase(false)][TestCase(true)] public void RecipientLossStopsOnlyItsOwnReactionWithoutResurrection(bool ownerLost)
    {
        var grant=Brotherhood();recipient.RemoveStatus(1182,owner.GameObjectId);
        if(ownerLost)owner.RemoveStatus(1182,owner.GameObjectId);fake.Frame(0,game.World.Tick);monk.Advance(0);Sync();
        var action=new CombatJobConfirmedAction(Guid.NewGuid(),target,"recipient-loss",120,"spell",24,1,1,1,1,true,false);
        Assert.That(monk.ObservePartyAction(action,grant,1,1),Is.False);Sync();
        Assert.That(recipient.FindStatus(1182,owner.GameObjectId),Is.Null);Assert.That(monk.Faulted,Is.False,monk.Failure);
        Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(ownerLost?5:10));
    }
    [TestCase(false)][TestCase(true)] public void ReplacedRecipientStatusCannotAuthorizePartyReaction(bool ownerLost)
    {
        var grant=Brotherhood();recipient.RemoveStatus(1182,owner.GameObjectId);recipient.AddStatus(1182,19,sourceObject:owner.GameObjectId);
        if(ownerLost)owner.RemoveStatus(1182,owner.GameObjectId);fake.Frame(0,game.World.Tick);monk.Advance(0);Sync();
        var action=new CombatJobConfirmedAction(Guid.NewGuid(),target,"recipient-replaced",120,"spell",24,1,1,1,1,true,false);
        Assert.Throws<InvalidOperationException>(()=>monk.ObservePartyAction(action,grant,1,1));
    }
    [Test] public void OutsideFrozenRadiusAndForeignProviderCannotAuthorizePartyChakra()
    {
        var grant=Brotherhood();var action=new CombatJobConfirmedAction(Guid.NewGuid(),far,"outside-radius",120,"spell",24,1,1,1,1,true,false);
        distant.SetPosition(Vector3.Zero);Sync();Assert.That(monk.ObservePartyAction(action,grant,1,1),Is.False);
        recipient.RemoveStatus(1182,owner.GameObjectId);recipient.AddStatus(1182,19,sourceObject:recipient.GameObjectId);fake.Frame(0,game.World.Tick);
        Assert.That(monk.ObservePartyAction(action with{ReceiptId=Guid.NewGuid(),Caster=target},grant,1,1),Is.False);
    }
    [Test] public void AttackOnlyLossKeepsIndependentMeditativeCapacity()
    {
        Brotherhood();owner.RemoveStatus(1185,owner.GameObjectId);fake.Frame(0,game.World.Tick);monk.Advance(0);
        Assert.That(owner.FindStatus(1182,owner.GameObjectId),Is.Not.Null);Assert.That(monk.Resource("MEDITATIVE_BROTHERHOOD"),Is.EqualTo(1));
        Assert.That(Chakra.GetProperty("max").GetInt32(),Is.EqualTo(10));Assert.That(monk.Faulted,Is.False,monk.Failure);
    }
}
