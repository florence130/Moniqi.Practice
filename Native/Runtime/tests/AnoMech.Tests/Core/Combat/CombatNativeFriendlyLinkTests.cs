using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatNativeFriendlyLinkTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatDamageAdmissionTransport,ICombatJobStateTransport,ICombatFriendlyLinkTransport,ICombatHostileStatusApplicationTransport
    {
        public readonly List<ActionEffectData> Releases=[];public bool FailConfirmation;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>owned.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData action){Releases.Add(action);return owned.Emit(source,action);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyDamage(CombatActorToken source,CombatActorToken target,uint amount,uint action,Guid execution)=>owned.ApplyDamage(source,target,amount,action,execution);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health){if(FailConfirmation)throw new InvalidOperationException("Injected native confirmation failure");owned.Confirm(target,sequence,index,health);}
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>owned.QuoteDamage(source,target,action,category);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>owned.DamageQuoteCurrent(quote);
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid execution)=>owned.ApplyAdmittedDamage(quote,amount,execution);
        public void SynchronizeJobState(CombatActorToken source,string job,System.Text.Json.JsonElement state,CombatJobNativeData data,IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friends)=>owned.SynchronizeJobState(source,job,state,data,enemies,friends);
        public void ClearJobState(CombatActorToken source)=>owned.ClearJobState(source);
        public void SynchronizeFriendlyLink(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target)=>owned.SynchronizeFriendlyLink(source,rule,target);
        public bool FriendlyLinkPresent(CombatActorToken source,CombatFriendlyLinkRule rule,CombatActorToken target)=>owned.FriendlyLinkPresent(source,rule,target);
        public void ClearFriendlyLink(CombatActorToken source,string resource)=>owned.ClearFriendlyLink(source,resource);
        public bool HostileStatusApplied(CombatActorToken source,CombatActorToken target,string resource,ushort status)=>owned.HostileStatusApplied(source,target,resource,status);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc actor=null!,selected=null!,unselected=null!;private SimEnemy enemyActor=null!,secondEnemyActor=null!;
    private CombatActorToken source=null!,recipient=null!,other=null!,enemy=null!,secondEnemy=null!;
    private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        actor=(SimPartyNpc)game.World.Party.Get(0)!;selected=(SimPartyNpc)game.World.Party.Get(1)!;unselected=(SimPartyNpc)game.World.Party.Get(2)!;
        var targets=game.World.Children.OfType<SimEnemy>().Where(e=>e.SpawnConfig.IsHostile&&e.Targetable).ToArray();enemyActor=targets[0];secondEnemyActor=targets[1];
        actor.Proxy!.SetPos(Vector3.Zero,0);selected.Proxy!.SetPos(new(1,0,0),0);unselected.Proxy!.SetPos(new(2,0,0),0);
        enemyActor.Proxy!.SetPos(new(3,0,0),0);secondEnemyActor.Proxy!.SetPos(new(4,0,0),0);
        foreach(var npc in new[]{actor,selected,unselected}){var native=fake.BattleCharas.ActorAt(npc.Proxy!.Slot)!;native.MaxHealth=1000000;native.Health=500000;}
        fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.ClassJob=40;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);
        owned.TryBind(actor,out var a);source=a!;owned.TryBind(selected,out var b);recipient=b!;owned.TryBind(unselected,out var c);other=c!;
        owned.TryBind(enemyActor,out var d);enemy=d!;owned.TryBind(secondEnemyActor,out var e);secondEnemy=e!;
        engine=new();Create();
    }
    private void Create(bool local=false)
    {
        NpcCombatPresets.TryGet(40,out var preset);var data=CombatJobNativeData.LoadEmbedded();
        model=new(engine.Dispatch,transport,data.Action,results.Add,"friendly-links","SGE",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data,local);
        model.SetFriendlyParty([source,other,recipient]);
    }
    [TearDown]public void Stop(){model.Dispose();engine.Dispose();game.Dispose();results.Clear();}
    private void Press(string key,string sequence,CombatActorToken target,bool healing=false,ushort native=0,bool complete=true)
    {
        Assert.That(model.Press(key,sequence,[target],healing,true,friendlyTargets:healing?[target]:[source,other,recipient],nativeSequence:native),Is.True,model.Failure);
        if(complete)Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);
    }
    private void Link(CombatActorToken target,string sequence="select",ushort native=0)
    {Press("KARDIA",sequence,target,true,native);model.Advance(1.1);Assert.That(model.Faulted,Is.False,model.Failure);}
    private void Hit(string sequence="hit",ushort native=0)
    {Press("DOSIS_III",sequence,enemy,native:native);model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);}
    [Test]public void ApplicationWaitsOriginalTimerAndNativeConfirmationThenRegistersOnlySelectedPair()
    {
        Press("KARDIA","select",recipient,true);Assert.That(model.FriendlyLinks,Is.Empty);Assert.That(transport.Releases,Is.Empty);
        model.Advance(.619);Assert.That(model.FriendlyLinks,Is.Empty);model.Advance(.002);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.FriendlyLinks.Single().Target,Is.EqualTo(recipient));
        Assert.That(actor.FindStatus(2604,actor.GameObjectId),Is.Not.Null);Assert.That(selected.FindStatus(2605,actor.GameObjectId),Is.Not.Null);
        Assert.That(actor.FindStatus(2605,actor.GameObjectId),Is.Null);Assert.That(unselected.FindStatus(2605,actor.GameObjectId),Is.Null);
        model.CompleteInput("select");model.Advance(.1);Assert.That(transport.Releases,Has.Count.EqualTo(1));
    }
    [Test]public void OriginalDamageAndOneSecondaryHealUseActualRecipientInsteadOfRosterOrder()
    {
        Link(recipient);var enemyHp=enemyActor.Health;var chosenHp=selected.Health;var sourceHp=actor.Health;var wrongHp=unselected.Health;
        Hit();Assert.That(enemyActor.Health,Is.LessThan(enemyHp));Assert.That(selected.Health,Is.GreaterThan(chosenHp));
        Assert.That(actor.Health,Is.EqualTo(sourceHp));Assert.That(unselected.Health,Is.EqualTo(wrongHp));
        Assert.That(results.Count(r=>r.State=="applied"&&r.TargetEntityId==recipient.EntityId),Is.EqualTo(1));
        Assert.That(model.HostileApplications.Any(a=>a.InputSequence=="hit"&&a.Target==enemy&&a.State=="applied"),Is.True);
    }
    [Test]public void SoteriaUsesFourOriginalBoostedRecoveriesForTheBoundRecipient()
    {
        Link(recipient);Hit("baseline");var baseline=results.Single(r=>r.TargetEntityId==recipient.EntityId&&r.State=="applied").NominalAmount;
        Press("SOTERIA","boost",source,true);model.Advance(1.1);Assert.That(model.Resource("SOTERIA"),Is.EqualTo(4));
        for(var i=0;i<4;i++)
        {
            results.Clear();Hit("boosted-"+i);var healed=results.Single(r=>r.TargetEntityId==recipient.EntityId&&r.State=="applied");
            Assert.That(healed.NominalAmount,Is.EqualTo(baseline*1.7).Within(2));Assert.That(model.Resource("SOTERIA"),Is.EqualTo(3-i));
        }
        results.Clear();Hit("after-four");Assert.That(results.Single(r=>r.TargetEntityId==recipient.EntityId&&r.State=="applied").NominalAmount,Is.EqualTo(baseline));
        Assert.That(actor.Health,Is.EqualTo(500000));Assert.That(unselected.Health,Is.EqualTo(500000));
    }
    [Test]public void RecipientRangeUsesTheLinkActionAndNeverTheOffensiveSpellRangeOrAnUntargetedFallback()
    {
        Link(recipient);selected.Proxy!.SetPos(new(29,0,0),0);Hit("within-link-range");var before=selected.Health;
        Assert.That(before,Is.GreaterThan(500000));selected.Proxy.SetPos(new(100,0,0),0);Hit("outside-link-range");
        Assert.That(selected.Health,Is.EqualTo(before));Assert.That(actor.Health,Is.EqualTo(500000));Assert.That(model.FriendlyLinks,Has.Count.EqualTo(1));
    }
    [Test]public void NoDefaultLinkProducesHealingAndExplicitSelfSelectionIsSupported()
    {
        Hit("without-link");Assert.That(selected.Health,Is.EqualTo(500000));Assert.That(actor.Health,Is.EqualTo(500000));
        Link(source);Hit("self-hit");Assert.That(actor.Health,Is.GreaterThan(500000));Assert.That(selected.Health,Is.EqualTo(500000));
    }
    [Test]public void FailedOrCancelledSelectionNeverBecomesCurrent()
    {
        Press("KARDIA","cancel",recipient,true,complete:false);Assert.That(model.CancelInput("cancel"),Is.True);model.Advance(1);
        Assert.That(model.FriendlyLinks,Is.Empty);Assert.That(transport.Releases,Is.Empty);
        model.Advance(5);Press("KARDIA","failure",recipient,true);transport.FailConfirmation=true;model.Advance(1);
        Assert.That(model.Faulted,Is.True);Assert.That(model.FriendlyLinks,Is.Empty);Assert.That(selected.FindStatus(2605,actor.GameObjectId),Is.Null);
    }
    [Test]public void HostileOrNonpartySelectionIsRejectedWithoutConsumingTheSourceCooldown()
    {
        Assert.Throws<InvalidOperationException>(()=>model.Press("KARDIA","hostile",[enemy],true,true));
        var friend=game.World.SpawnEnemy(new(enemyActor.SpawnConfig.BNpcBaseId,Targetable:true,IsHostile:false,MaxHealth:1000,InitialHealth:500))!;
        friend.Proxy!.SetPos(new(1,0,0),0);Assert.That(owned.TryBind(friend,out var ally),Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.Press("KARDIA","not-party",[ally!],true,true));
        Assert.That(model.Actions().Single(a=>a.Key=="KARDIA").Ready,Is.True);Assert.That(model.FriendlyLinks,Is.Empty);
    }
    [Test]public void DisposingAndRecreatingTheSameSourceDoesNotInheritTheFormerLinkOrItsStatuses()
    {
        Link(recipient);model.Dispose();Assert.That(selected.FindStatus(2605,actor.GameObjectId),Is.Null);Assert.That(actor.FindStatus(2604,actor.GameObjectId),Is.Null);
        Create();Assert.That(model.FriendlyLinks,Is.Empty);Assert.That(model.Resource("KARDIA"),Is.Zero);Hit("new-lifetime");
        Assert.That(selected.Health,Is.EqualTo(500000));Assert.That(actor.Health,Is.EqualTo(500000));
    }
    [Test]public void SwitchingRetiresOnlyTheOldCasterOwnedPairAndDuplicateOldConfirmationCannotRestoreIt()
    {
        Link(recipient);var unrelated=selected.AddStatus(2605,sourceObject:unselected.GameObjectId)!;model.Advance(5);
        Link(other,"switch");model.CompleteInput("select");Hit();
        Assert.That(selected.Health,Is.EqualTo(500000));Assert.That(unselected.Health,Is.GreaterThan(500000));
        Assert.That(selected.FindStatus(2605,actor.GameObjectId),Is.Null);Assert.That(unrelated.IsActive,Is.True);
    }
    [Test]public void RecipientDeathAndSourceDeathRetireBothStatusesWithoutFallbackAfterRevival()
    {
        Link(recipient);fake.BattleCharas.ActorAt(selected.Proxy!.Slot)!.Health=0;model.Advance(.1);
        Assert.That(model.FriendlyLinks,Is.Empty);Assert.That(actor.FindStatus(2604,actor.GameObjectId),Is.Null);
        fake.BattleCharas.ActorAt(selected.Proxy.Slot)!.Health=500000;Hit();Assert.That(selected.Health,Is.EqualTo(500000));Assert.That(actor.Health,Is.EqualTo(500000));
        model.Advance(5);Link(other,"new");fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health=0;model.Advance(.1);
        Assert.That(model.FriendlyLinks,Is.Empty);Assert.That(unselected.FindStatus(2605,actor.GameObjectId),Is.Null);
    }
    [TestCase(CombatDamageAdmissionState.Denied)] [TestCase(CombatDamageAdmissionState.Unresolved)]
    public void AnAcknowledgedBlockedSpellNeverTriggersItsOnHitSecondaryHealing(CombatDamageAdmissionState state)
    {
        Link(recipient);owned.DamageAdmissionPolicy=(_,_,_,_)=>new(state,"Explicit blocked fixture","fixture");Hit();
        Assert.That(selected.Health,Is.EqualTo(500000));Assert.That(model.Faulted,Is.False);
        Assert.That(model.HostileApplications.Single(a=>a.InputSequence=="hit").State,Is.EqualTo(state==CombatDamageAdmissionState.Denied?"denied":"unresolved"));
        Assert.That(results.Any(r=>r.TargetEntityId==recipient.EntityId&&r.State=="applied"),Is.False);
    }
    [Test]public void AZeroDirectDotTriggersOnlyAfterItsOriginalHostileStatusIsDeliveredAndNeverPerTick()
    {
        Link(recipient);Press("EUKRASIA","eukrasia",source,true);model.Advance(1.1);
        Press("EUKRASIAN_DOSIS_III","dot",enemy);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemyActor.FindStatus(2616,actor.GameObjectId),Is.Not.Null);
        Assert.That(model.HostileApplications.Single(a=>a.InputSequence=="dot").State,Is.EqualTo("applied"));
        var healed=selected.Health;Assert.That(healed,Is.GreaterThan(500000));model.Advance(10);Assert.That(selected.Health,Is.EqualTo(healed));
    }
    [Test]public void DeniedInitialDotCannotBePlantedOrTickedAfterThePolicyLaterChanges()
    {
        Link(recipient);owned.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"No original permission","fixture-denied");
        Press("EUKRASIA","eukrasia",source,true);model.Advance(1.1);var before=enemyActor.Health;
        Press("EUKRASIAN_DOSIS_III","denied-dot",enemy);model.Advance(1);
        Assert.That(selected.Health,Is.EqualTo(500000));Assert.That(enemyActor.FindStatus(2616,actor.GameObjectId),Is.Null);
        owned.DamageAdmissionPolicy=null;model.Advance(10);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemyActor.Health,Is.EqualTo(before));Assert.That(enemyActor.FindStatus(2616,actor.GameObjectId),Is.Null);
    }
    [Test]public void MixedAreaAllowsOneRecoveryWithPerTargetSuccessAndDenial()
    {
        Link(recipient);owned.DamageAdmissionPolicy=(_,target,_,_)=>new(target==enemyActor?CombatDamageAdmissionState.Denied:CombatDamageAdmissionState.Allowed,"Explicit mixed fixture","fixture-mixed");
        Assert.That(model.Press("PHLEGMA_III","area",[enemy,secondEnemy],false,true,friendlyTargets:[source,other,recipient]),Is.True);
        model.CompleteInput("area");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(selected.Health,Is.GreaterThan(500000));
        Assert.That(results.Count(r=>r.TargetEntityId==recipient.EntityId&&r.State=="applied"),Is.EqualTo(1));
        Assert.That(model.HostileApplications.Where(a=>a.InputSequence=="area").Select(a=>a.State),Is.EquivalentTo(new[]{"denied","applied"}));
    }
    [Test]public void PlayerSourceAcknowledgesEachActualInputOnlyOnceAndHealsItsSelectedPartyRecipient()
    {
        model.Dispose();var player=game.World.Party.Player!;fake.BattleCharas.Player.ClassJob=40;fake.BattleCharas.Player.Position=Vector3.Zero;
        owned.TryBind(player,out var token);source=token!;Create(local:true);
        Link(recipient,native:21);Hit(native:22);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(selected.Health,Is.GreaterThan(500000));
        Assert.That(transport.Releases.Count(r=>r.SourceSequence==21),Is.EqualTo(1));Assert.That(transport.Releases.Count(r=>r.SourceSequence==22),Is.EqualTo(1));
        model.CompleteInput("hit");model.Advance(.1);Assert.That(transport.Releases.Count(r=>r.SourceSequence==22),Is.EqualTo(1));
    }
}
