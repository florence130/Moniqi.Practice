using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private sealed class ObserveTransport(OwnedWorldCombatTransport owned) : ICombatResolutionTransport,ICombatHealerBarrierTransport,ICombatDamageAdmissionTransport
    {
        public bool FailConfirm;
        public byte? FailAtIndex;
        public Action? AfterEmit;
        public readonly List<ActionEffectData> Emitted = [];
        public readonly List<byte> Indices = [];
        public bool IsFrameworkThread => owned.IsFrameworkThread;
        public bool Ready => owned.Ready;
        public bool TryRead(CombatActorToken token, out CombatActorState? actor, out string reason) => owned.TryRead(token, out actor, out reason);
        public uint Emit(CombatActorToken source, ActionEffectData action) { Emitted.Add(action);var result=owned.Emit(source, action);AfterEmit?.Invoke();return result; }
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>owned.QuoteDamage(source,target,action,category);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>owned.DamageQuoteCurrent(quote);
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid execution)=>owned.ApplyAdmittedDamage(quote,amount,execution);
        public uint ApplyDamage(CombatActorToken token, uint amount, uint action) => owned.ApplyDamage(token, amount, action);
        public uint ApplyDamage(CombatActorToken source, CombatActorToken target, uint amount, uint action, Guid id) => owned.ApplyDamage(source, target, amount, action, id);
        public uint ApplyHealing(CombatActorToken target, uint amount) => owned.ApplyHealing(target, amount);
        public void Confirm(CombatActorToken target, uint sequence, byte index, uint health)
        {
            if (FailConfirm || FailAtIndex == index) throw new InvalidOperationException("Injected post-emission confirmation failure.");
            Indices.Add(index);
            owned.Confirm(target, sequence, index, health);
        }
        public CombatNativeHealerBarrierPlan? PrepareHealerBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,uint nominalHealing,bool critical,bool emergencyTactics,out string reason,Guid? executionId=null)
            =>owned.PrepareHealerBarrier(source,target,job,action,level,nominalHealing,critical,emergencyTactics,out reason,executionId);
        public CombatHealerBarrierCommit CommitHealerBarrier(CombatNativeHealerBarrierPlan plan,CombatResolutionResult healing)=>owned.CommitHealerBarrier(plan,healing);
    }
    private FakeGame fake = null!;
    private Game game = null!;
    private OwnedWorldCombatTransport transport = null!;
    private EmbeddedJobEngine engine = null!;
    private readonly List<CombatJobModelBridge> bridges = [];
    private readonly List<CombatResolutionResult> results = [];
    private SimEnemy enemy = null!;
    private CombatActorToken target = null!;

    [SetUp] public void Setup()
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 25;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { }); fake.Frame(1f / 60, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7), _ => { });
        fake.Frame(1f / 60, game.Tick);
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        enemy = game.World.Children.OfType<SimEnemy>().First(a => a.SpawnConfig.IsHostile && !a.Dead && a.Targetable);
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.MaxHealth = 10000000;
        fake.BattleCharas.ActorAt(enemy.Proxy.Slot)!.Health = 10000000;
        Assert.That(transport.TryBind(enemy, out var token), Is.True); target = token!;
        engine = new(); results.Clear();
    }
    [TearDown] public void Stop()
    { foreach (var bridge in bridges) bridge.Dispose(); bridges.Clear(); engine.Dispose(); game.Dispose(); }

    private CombatJobModelBridge Bridge(uint job, ICombatResolutionTransport? observed = null, Func<object, JsonElement>? sourceDispatch = null)
    {
        var actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == job);
        Assert.That(transport.TryBind(actor, out var token), Is.True);
        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
        var bridge = new CombatJobModelBridge(sourceDispatch ?? engine.Dispatch, observed ?? transport, action => new(action, 100, 1), results.Add,
            "job-" + job, job switch { 21 => "WAR", 19 => "PLD", 24 => "WHM", _ => "SCH" }, token!, preset!.Profile, preset.Action.Formula,
            sourceRevision:()=>engine.DispatchRevision);
        bridges.Add(bridge); return bridge;
    }
    private static decimal Resource(CombatJobModelBridge bridge, string key) => bridge.Snapshot.GetProperty("resources").EnumerateArray()
        .Single(r => r.GetProperty("key").GetString() == key).GetProperty("value").GetDecimal();

    [Test]
    public void RepeatedActionReadsShareOneSourceQueryButInputsAndTimeRefreshAvailability()
    {
        var calls = 0;
        var bridge = Bridge(21, sourceDispatch: request =>
        {
            if (JsonSerializer.SerializeToElement(request).GetProperty("op").GetString() == "actions") calls++;
            return engine.Dispatch(request);
        });
        for (var i = 0; i < 20; i++) Assert.That(bridge.Actions().Single(a => a.Key == "HEAVY_SWING").Ready, Is.True);
        Assert.That(calls, Is.EqualTo(1));
        engine.Dispatch(new { op = "snapshot", id = "job-21" });
        _ = bridge.Actions();
        Assert.That(calls, Is.EqualTo(2), "A dispatch outside this bridge must invalidate its cached source response.");
        Assert.That(bridge.Press("HEAVY_SWING", "cache-input", [target]), Is.True);
        Assert.That(bridge.Actions().Single(a => a.Key == "HEAVY_SWING").Ready, Is.False);
        Assert.That(calls, Is.GreaterThan(1));
        bridge.Advance(3);
        Assert.That(bridge.Actions().Single(a => a.Key == "HEAVY_SWING").Ready, Is.True);
        var refreshed = calls;
        for (var i = 0; i < 20; i++) _ = bridge.Actions();
        Assert.That(calls, Is.EqualTo(refreshed));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PartyGrantRequiresNativeConfirmationAndRetainsActualBoss(bool failConfirm)
    {
        var actor=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==28);
        transport.TryBind(actor,out var token);NpcCombatPresets.TryGet(28,out var preset);
        var observed=new ObserveTransport(transport){FailConfirm=failConfirm};
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"confirmed-buff","SCH",token!,preset!.Profile,preset.Action.Formula,nativeData:CombatJobNativeData.LoadEmbedded());
        Assert.That(model.Press("CHAIN_STRATAGEM","chain",[target],deferNative:true),Is.True);
        model.Advance(1);
        Assert.That(model.ConfirmedGrants(),Is.Empty,"Source-confirmed mutation must not escape before native release");
        Assert.That(model.CompleteInput("chain"),Is.EqualTo(!failConfirm));
        if(failConfirm){Assert.That(model.ConfirmedGrants(),Is.Empty);return;}
        var grant=model.ConfirmedGrants().Single(g=>g.StatusId==1221);
        Assert.Multiple(()=>{Assert.That(grant.Sequence,Is.EqualTo("chain"));Assert.That(grant.ActionId,Is.EqualTo(7436));
            Assert.That(grant.Scope,Is.EqualTo("enemy"));Assert.That(grant.Recipients,Is.EqualTo(new[]{target}));Assert.That(grant.Remaining,Is.GreaterThan(0));});
        Assert.That(model.CompleteInput("chain"),Is.True);Assert.That(model.ConfirmedGrants().Count(g=>g.StatusId==1221),Is.EqualTo(1));
    }

    [Test] public void LocalPlayerUsesActualNativeRequestSequenceExactlyOnce()
    {
        var player=game.Player!;Assert.That(transport.TryBind(player,out var token),Is.True);
        NpcCombatPresets.TryGet(25,out var preset);var observe=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observe,id=>new(id,100,1),results.Add,"local-player","BLM",token!,preset!.Profile,preset.Action.Formula,localPlayer:true);
        var before=enemy.Health;
        Assert.That(model.Press("BLIZZARD","request-17",[target],deferNative:true,nativeSequence:17),Is.True);
        model.Advance(3);Assert.That(enemy.Health,Is.EqualTo(before));
        Assert.That(model.CompleteInput("request-17"),Is.True);model.Advance(2);
        Assert.That(enemy.Health,Is.LessThan(before));Assert.That(observe.Emitted.Count(e=>e.SourceSequence==17),Is.EqualTo(1));
        var after=enemy.Health;model.CompleteInput("request-17");Assert.That(enemy.Health,Is.EqualTo(after));Assert.That(model.Faulted,Is.False);
    }

    [TestCase(0, false)]
    [TestCase(58.162836, false)]
    [TestCase(0, true)]
    public void EveryStandardLocalPlayerJobHasAnOwnedNativeRelease(double idleSeconds, bool cacheActions)
    {
        transport.TryBind(game.Player!,out var token);
        var jobs=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray().ToArray();
        foreach(var job in jobs)
        {
            var key=job.GetProperty("job").GetString()!;var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==key);
            fake.BattleCharas.Player.ClassJob=(byte)identity.JobId;NpcCombatPresets.TryGet(identity.JobId,out var preset);
            var observed=new ObserveTransport(transport);
            using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"player-"+key,key,token!,preset!.Profile,preset.Action.Formula,localPlayer:true,
                sourceRevision:cacheActions?()=>engine.DispatchRevision:null);
            for(var remaining=idleSeconds;remaining>0;remaining-=Math.Min(remaining,30))model.Advance(Math.Min(remaining,30),false);
            var input=(ushort)(identity.JobId+100);var before=enemy.Health;
            Assert.That(model.Press(job.GetProperty("probeAction").GetString()!,"actual",[target],deferNative:true,nativeSequence:input),Is.True,key);
            model.Advance(5);model.CompleteInput("actual");model.Advance(1);
            Assert.That(model.Faulted,Is.False,key+": "+model.Failure);Assert.That(enemy.Health,Is.LessThan(before),key);
            Assert.That(observed.Emitted.Count(e=>e.SourceSequence==input),Is.EqualTo(1),key);
        }
    }

    [Test] public void DelayedDragoonPullRetainsGcdAndSettlesFirstHitBeforeTheNextCombo()
    {
        fake.BattleCharas.Player.ClassJob=22;
        transport.TryBind(game.Player!,out var token);NpcCombatPresets.TryGet(22,out var preset);
        var observed=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,
            "delayed-drg","DRG",token!,preset!.Profile,preset.Action.Formula,
            new{skillSpeed=529,spellSpeed=400},localPlayer:true);
        model.Advance(30,false);model.Advance(28.162836,false);
        var before=enemy.Health;
        Assert.That(model.Press("TRUE_THRUST","first",[target],deferNative:true,nativeSequence:1),Is.True);
        Assert.That(model.CompleteInput("first"),Is.True);
        model.Advance(.498415,false);
        var gcd=model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD");
        Assert.That(gcd.GetProperty("nextStack").GetDouble(),Is.EqualTo(2.4833333333333334-.498415).Within(.00001));
        Assert.That(enemy.Health,Is.EqualTo(before),"The first hit has not reached its application delay");
        Assert.That(model.Press("TRUE_THRUST","early",[target],deferNative:true,nativeSequence:2),Is.False);
        model.Advance(.3,false);
        Assert.That(enemy.Health,Is.LessThan(before));
        Assert.That(observed.Emitted.Count(e=>e.SourceSequence==1),Is.EqualTo(1));
        model.Advance(1.7,false);
        var afterFirst=enemy.Health;
        Assert.That(model.Press("VORPAL_THRUST","combo",[target],deferNative:true,nativeSequence:3),Is.True);
        Assert.That(model.CompleteInput("combo"),Is.True);model.Advance(2,false);
        Assert.That(enemy.Health,Is.LessThan(afterFirst));
        Assert.That(observed.Emitted.Count(e=>e.SourceSequence==3),Is.EqualTo(1));
        Assert.That(observed.Emitted.Any(e=>e.SourceSequence==2),Is.False);
        Assert.That(model.Faulted,Is.False,model.Failure);
    }

    [Test] public void EveryStandardDeniedPlayerInputAcknowledgesItsSequenceWithoutDamageOrSourceFault()
    {
        transport.TryBind(game.Player!,out var token);
        transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"Missing encounter permit","test-denied");
        foreach(var job in engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray())
        {
            var key=job.GetProperty("job").GetString()!;var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==key);
            fake.BattleCharas.Player.ClassJob=(byte)identity.JobId;NpcCombatPresets.TryGet(identity.JobId,out var preset);
            var observed=new ObserveTransport(transport);results.Clear();
            using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"denied-"+key,key,token!,preset!.Profile,preset.Action.Formula,localPlayer:true);
            var sequence=(ushort)(identity.JobId+200);var before=enemy.Health;
            Assert.That(model.Press(job.GetProperty("probeAction").GetString()!,"denied",[target],deferNative:true,nativeSequence:sequence),Is.True,key);
            model.Advance(5);model.CompleteInput("denied");model.Advance(1);model.CompleteInput("denied");
            Assert.That(model.Faulted,Is.False,key+": "+model.Failure);Assert.That(enemy.Health,Is.EqualTo(before),key);
            Assert.That(observed.Emitted.Count(e=>e.SourceSequence==sequence),Is.EqualTo(1),key);
            Assert.That(observed.Emitted.SelectMany(e=>e.Targets!).SelectMany(t=>t.Effects!).Any(e=>e.Type==3),Is.False,key);
            Assert.That(results.Any(r=>r.State=="denied"&&r.GlobalSequence>0&&r.AppliedDelta==0),Is.True,key);
            Assert.That(model.DeniedDamageTargets,Is.GreaterThan(0),key);
        }
    }

    [Test] public void DamagePermissionDoesNotRemoveAnExistingNonDamageHostileDebuffMechanism()
    {
        transport.TryBind(game.Player!,out var token);fake.BattleCharas.Player.ClassJob=28;NpcCombatPresets.TryGet(28,out var preset);
        transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"Damage denied","non-damage-preserved");
        var observed=new ObserveTransport(transport);var data=CombatJobNativeData.LoadEmbedded();
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,5),results.Add,"non-damage","SCH",token!,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);
        Assert.That(model.Press("CHAIN_STRATAGEM","chain",[target],deferNative:true,nativeSequence:84),Is.True);
        model.Advance(1);model.CompleteInput("chain");model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.ConfirmedGrants().Any(g=>g.Scope=="enemy"),Is.True);
        var grant=model.ConfirmedGrants().Single(g=>g.Scope=="enemy");
        Assert.That(grant.StatusId,Is.GreaterThan(0));Assert.That(grant.Sequence,Is.EqualTo("chain"));Assert.That(grant.Recipients,Does.Contain(target));
        Assert.That(model.DeniedDamageTargets,Is.Zero);
    }
    [Test] public void MixedAreaResponseAcknowledgesOnceAndOnlyDamagesThePermittedTarget()
    {
        transport.TryBind(game.Player!,out var token);fake.BattleCharas.Player.ClassJob=24;NpcCombatPresets.TryGet(24,out var preset);
        var other=game.World.Children.OfType<SimEnemy>().First(e=>e.Targetable&&e!=enemy);transport.TryBind(other,out var second);
        transport.DamageAdmissionPolicy=(_,to,_,_)=>ReferenceEquals(to,enemy)?new(CombatDamageAdmissionState.Denied,"First eye denied","first"):CombatDamageAdmissionDecision.Allowed;
        var observed=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,5),results.Add,"area-permit","WHM",token!,preset!.Profile,preset.Action.Formula,localPlayer:true);
        var before=enemy.Health;var otherBefore=other.Health;
        Assert.That(model.Press("HOLY_III","area",[target,second!],deferNative:true,nativeSequence:81),Is.True);
        model.Advance(4);model.CompleteInput("area");model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(other.Health,Is.LessThan(otherBefore));
        Assert.That(observed.Emitted,Has.Count.EqualTo(1));Assert.That(observed.Emitted.Single().SourceSequence,Is.EqualTo(81));
        Assert.That(observed.Emitted.Single().Targets,Has.Count.EqualTo(2));
        Assert.That(results.Count(r=>r.State=="denied"),Is.EqualTo(1));Assert.That(results.Count(r=>r.State=="applied"),Is.EqualTo(1));
    }

    [TestCase("WHM",24u,"DIA")][TestCase("AST",33u,"COMBUST_III")]
    public void UnresolvedPeriodicPermissionDoesNotMirrorOrTickADebuffButAcknowledgesOriginalInput(string key,uint job,string action)
    {
        transport.TryBind(game.Player!,out var token);fake.BattleCharas.Player.ClassJob=(byte)job;NpcCombatPresets.TryGet(job,out var preset);
        transport.DamageAdmissionPolicy=(_,_,_,category)=>category is CombatDamageCategory.PeriodicApplication or CombatDamageCategory.PeriodicTick
            ?new(CombatDamageAdmissionState.Unresolved,"Unknown periodic snapshot semantics","periodic"):CombatDamageAdmissionDecision.Allowed;
        var observed=new ObserveTransport(transport);var data=CombatJobNativeData.LoadEmbedded();
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,5),results.Add,"periodic-"+key,key,token!,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);
        Assert.That(model.Press(action,"periodic",[target],deferNative:true,nativeSequence:82),Is.True);
        model.Advance(1);model.CompleteInput("periodic");model.Advance(1);var afterInitial=enemy.Health;model.Advance(15);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemy.Health,Is.EqualTo(afterInitial));
        Assert.That(observed.Emitted.Count(e=>e.SourceSequence==82),Is.EqualTo(1));Assert.That(enemy.ActiveStatuses,Is.Empty);
        Assert.That(model.UnresolvedDamageTargets,Is.GreaterThan(0));Assert.That(model.ConfirmedGrants().Where(g=>g.Scope=="enemy"),Is.Empty);
    }

    [Test] public void ChangedPermissionAfterEmissionStopsBeforeHpAndNeverReplays()
    {
        transport.TryBind(game.Player!,out var token);NpcCombatPresets.TryGet(25,out var preset);var allowed=true;
        transport.DamageAdmissionPolicy=(_,_,_,_)=>allowed?CombatDamageAdmissionDecision.Allowed:new(CombatDamageAdmissionState.Denied,"Permit removed","after-emit");
        var observed=new ObserveTransport(transport){AfterEmit=()=>allowed=false};
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"permit-race","BLM",token!,preset!.Profile,preset.Action.Formula,localPlayer:true);
        var before=enemy.Health;model.Press("BLIZZARD","race",[target],deferNative:true,nativeSequence:83);model.Advance(3);model.CompleteInput("race");
        Assert.That(model.Faulted,Is.True);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
        Assert.That(results.Any(r=>r.State=="partial"&&r.ResponseEmissionStarted),Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("race"));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
    }

    [TestCase(40u,"PNEUMA",true)]
    [TestCase(24u,"ASSIZE",true)]
    public void MixedDamageAndHealingKeepHostileInputSeparateFromFrozenFriendlyRecipients(uint job,string key,bool aoeFlag)
    {
        fake.BattleCharas.Player.ClassJob=(byte)job;fake.BattleCharas.Player.MaxHealth=100000;fake.BattleCharas.Player.Health=1000;
        var friend=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        var nativeFriend=fake.BattleCharas.ActorAt(friend.Proxy!.Slot)!;nativeFriend.MaxHealth=100000;nativeFriend.Health=1000;
        transport.TryBind(game.Player!,out var from);transport.TryBind(friend,out var to);NpcCombatPresets.TryGet(job,out var preset);
        var data=CombatJobNativeData.LoadEmbedded();var observed=new ObserveTransport(transport);
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row?row with{Range=100}:null;
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,Metadata,results.Add,"mixed-"+job,CombatJobCatalog.Find(job)!.Key,
            from!,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);
        var action=model.Actions().Single(a=>a.Key==key);Assert.That(action.DamagePotency,Is.GreaterThan(0));Assert.That(action.HealingPotency,Is.GreaterThan(0));Assert.That(action.AoeHeal,Is.EqualTo(aoeFlag));
        model.SetFriendlyParty([from!,to!]);
        Assert.Throws<InvalidOperationException>(()=>model.Press(key,"wrong-target-kind",[from!,to!],false,true,[from!,to!],71),
            "An AoE-healing flag cannot turn a hostile damage input into friendly input targets");
        var enemyBefore=enemy.Health;
        Assert.That(model.Press(key,"mixed",[target],false,true,[from!,to!],72),Is.True);
        model.Advance(5);Assert.That(enemy.Health,Is.EqualTo(enemyBefore));Assert.That(nativeFriend.Health,Is.EqualTo(1000));
        Assert.That(model.CompleteInput("mixed"),Is.True,model.Failure);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemy.Health,Is.LessThan(enemyBefore));
        Assert.That(game.Player!.Health,Is.GreaterThan(1000));Assert.That(nativeFriend.Health,Is.GreaterThan(1000));
        var effects=results.Where(r=>r.State=="applied"&&r.ActionId==action.ActionId).ToArray();
        Assert.That(effects.Where(r=>r.HealthAfter<r.HealthBefore).Select(r=>r.TargetEntityId),Is.EqualTo(new[]{target.EntityId}));
        Assert.That(effects.Where(r=>r.HealthAfter>r.HealthBefore).Select(r=>r.TargetEntityId).Distinct(),Is.EquivalentTo(new[]{from!.EntityId,to!.EntityId}),
            "Original secondary healing such as Kardia can add an event, but cannot change the friendly target set");
        Assert.That(observed.Emitted.Count(e=>e.SourceSequence==72),Is.EqualTo(1));
        var count=results.Count;model.CompleteInput("mixed");model.Advance(1);Assert.That(results,Has.Count.EqualTo(count));
    }

    [Test]public void PureAoeHealingUsesFriendlyInputTargetsAndNeverAdmitsAHarmlessEnemySlot()
    {
        fake.BattleCharas.Player.ClassJob=24;transport.TryBind(game.Player!,out var source);NpcCombatPresets.TryGet(24,out var preset);
        var members=game.World.Party.AllMembers().OfType<SimPartyNpc>().Take(2).ToArray();
        var friends=members.Select(member=>{var native=fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;native.MaxHealth=100000;native.Health=1000;transport.TryBind(member,out var token);return token!;}).ToArray();
        var data=CombatJobNativeData.LoadEmbedded();var observed=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>data.Action(id) is{} row?row with{Range=100}:null,results.Add,
            "pure-healing","WHM",source!,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);
        var action=model.Actions().Single(a=>a.Key=="MEDICA");Assert.That(action.AoeHeal,Is.True);Assert.That(action.DamagePotency,Is.Zero);
        model.SetFriendlyParty(friends);var before=enemy.Health;
        Assert.That(model.Press("MEDICA","party",friends,true,true,friends,73),Is.True);model.Advance(5);Assert.That(model.CompleteInput("party"),Is.True);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(enemy.Health,Is.EqualTo(before));
        Assert.That(results.Where(r=>r.State=="applied").Select(r=>r.TargetEntityId),Is.EquivalentTo(friends.Select(t=>t.EntityId)));
        Assert.That(results.All(r=>r.HealthAfter>r.HealthBefore),Is.True);Assert.That(observed.Emitted.Count(e=>e.SourceSequence==73),Is.EqualTo(1));
    }

    [Test] public void LocalStatusInputReleasesOnceWithoutInventingHpDamage()
    {
        Assert.That(transport.TryBind(game.Player!,out var token),Is.True);NpcCombatPresets.TryGet(25,out var preset);var observed=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"status-player","BLM",token!,preset!.Profile,preset.Action.Formula,localPlayer:true);
        var health=game.Player!.Health;Assert.That(model.Press("LEY_LINES","status",[token!],true,true,nativeSequence:31),Is.True);
        model.CompleteInput("status");model.CompleteInput("status");model.Advance(1);Assert.That(observed.Emitted.Count(e=>e.SourceSequence==31),Is.EqualTo(1));
        Assert.That(game.Player.Health,Is.EqualTo(health));Assert.That(model.Resource("LEY_LINES"),Is.GreaterThan(0));
    }

    [Test] public void SourceAutoUsesActualWeaponStatsAndCancelsOutsideItsOwnRange()
    {
        var actor=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==21);
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Position=enemy.Proxy!.Position;
        transport.TryBind(actor,out var token);NpcCombatPresets.TryGet(21,out var preset);var observed=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"auto-war","WAR",token!,preset!.Profile,preset.Action.Formula,autoAttack:CombatAutoAttackProfiles.Find(21));
        Assert.That(model.Press("HEAVY_SWING","engage",[target]),Is.True);model.Advance(10);
        Assert.That(observed.Emitted.Any(e=>e.ActionId==7),Is.True);Assert.That(model.DeferredAutoAttacks,Is.Zero);
        var count=observed.Emitted.Count(e=>e.ActionId==7);fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.Position+=new System.Numerics.Vector3(100,0,0);model.Advance(10);
        Assert.That(observed.Emitted.Count(e=>e.ActionId==7),Is.EqualTo(count));Assert.That(model.Faulted,Is.False);
        var caster=CombatAutoAttackProfiles.Find(25)!;NpcCombatPresets.TryGet(25,out var mage);
        Assert.That(caster.Baseline(90,mage!.Profile),Is.EqualTo(caster.Baseline(90,mage.Profile with{MainStat=99999,TraitMultiplier=9})));
        Assert.That(caster.MainStat,Is.LessThan(mage.Profile.MainStat));
    }

    [Test] public void EarlySourceCastCancellationDoesNotReleaseOrSpendMana()
    {
        var bridge=Bridge(24);var before=enemy.Health;
        Assert.That(bridge.Press("GLARE_III","cancelled",[target],deferNative:true),Is.True);
        bridge.Advance(.25);Assert.That(bridge.CancelInput("cancelled"),Is.True);bridge.Advance(4);
        Assert.That(bridge.CompleteInput("cancelled"), Is.False, "A late response cannot confirm an interrupted cast");
        Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(bridge.Resource("MANA"),Is.EqualTo(10000));
        Assert.That(bridge.Press("GLARE_III","replacement",[target],deferNative:true),Is.True);
        bridge.Advance(2);bridge.CompleteInput("replacement");bridge.Advance(2);
        Assert.That(enemy.Health,Is.LessThan(before));Assert.That(bridge.Faulted,Is.False);
    }

    [Test] public void ConditionalHotbarReplacementCannotBypassSourcePrerequisites()
    {
        var actor=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();transport.TryBind(actor,out var source);NpcCombatPresets.TryGet(20,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>new(id,100,1),results.Add,"mnk-legality","MNK",source!,preset!.Profile,preset.Action.Formula);
        var rush=model.Actions().Single(a=>a.Key=="PHANTOM_RUSH");Assert.That(rush.Ready,Is.False);Assert.That(rush.ResolvedKey,Is.EqualTo("MASTERFUL_BLITZ"));
        Assert.That(model.Press("PHANTOM_RUSH","illegal",[target]),Is.False);
        var sourceReceipt=engine.Dispatch(new{op="press",id="mnk-legality",action="PHANTOM_RUSH",sequence="raw-illegal"});
        Assert.That(sourceReceipt.GetProperty("accepted").GetBoolean(),Is.False);Assert.That(sourceReceipt.GetProperty("replacedBy").GetString(),Is.EqualTo("MASTERFUL_BLITZ"));
        var selected=CombatJobActionPolicy.Select("MNK",model,target,id=>new(id,100,1));Assert.That(selected?.Key,Is.Not.EqualTo("PHANTOM_RUSH"));
    }

    // A held action (Dragonsong's burst windows) is passed over for the next in the priority. The
    // Scholar's Chain Stratagem recasts in 120s, its full recast, which the hold reads.
    [Test] public void AHeldActionIsPassedOver()
    {
        var model=Bridge(28);
        Assert.That(model.Actions().Single(a=>a.Key=="CHAIN_STRATAGEM").RecastSeconds,Is.EqualTo(120f));
        Assert.That(CombatJobActionPolicy.Select("SCH",model,target,id=>new(id,100,1))?.Key,Is.EqualTo("CHAIN_STRATAGEM"));
        var next=CombatJobActionPolicy.Select("SCH",model,target,id=>new(id,100,1),held:a=>a.Key=="CHAIN_STRATAGEM");
        Assert.That(next,Is.Not.Null);Assert.That(next!.Key,Is.Not.EqualTo("CHAIN_STRATAGEM"));
    }

    [Test] public void SourceComboContinuationIsEncodedInTheNativeRelease()
    {
        var observed=new ObserveTransport(transport);var model=Bridge(21,observed);
        model.Press("HEAVY_SWING","start",[target]);model.Advance(3);model.Press("MAIM","continue",[target]);model.Advance(3);
        var start=observed.Emitted.First(e=>e.ActionId==31).Targets!.SelectMany(t=>t.Effects!).Single(e=>e.Type==0x1B);
        var continuation=observed.Emitted.First(e=>e.ActionId==37).Targets!.SelectMany(t=>t.Effects!).Single(e=>e.Type==0x1B);
        Assert.That(start.Param0,Is.Zero);Assert.That(continuation.Param0,Is.EqualTo(1));
    }

    [Test] public void ZeroPotencySelfReleaseUsesFrozenFriendlyTargetAfterAnEnemyWasBound()
    {
        var actor=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();transport.TryBind(actor,out var source);NpcCombatPresets.TryGet(32,out var preset);var observed=new ObserveTransport(transport);
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"drk-friendly","DRK",source!,preset!.Profile,preset.Action.Formula);
        model.Press("HARD_SLASH","opponent",[target]);model.Advance(3);model.Press("LIVING_SHADOW","pet",[source!],true,true);model.CompleteInput("pet");model.Advance(2);
        Assert.That(observed.Emitted.Where(e=>e.ActionId==16472).SelectMany(e=>e.Targets!).All(t=>t.Id.Id==source!.GameObjectId),Is.True);
        Assert.That(observed.Emitted.Any(e=>e.ActionId==16472),Is.True);Assert.That(model.Faulted,Is.False,model.Failure);
    }

    [TestCase(false,false)] [TestCase(true,false)] [TestCase(true,true)]
    public void ConfirmedSourceHealingAndBarrierUseTheSameCriticalAndEmergencyResult(bool critical,bool emergency)
    {
        var healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==28);
        var recipient=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==21);transport.TryBind(healer,out var source);transport.TryBind(recipient,out var to);
        NpcCombatPresets.TryGet(28,out var preset);var applied=new List<CombatResolutionResult>();
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>new(id,100,1),applied.Add,"paired-"+critical+emergency,"SCH",source!,preset!.Profile,preset.Action.Formula,new{procMode=critical?"Always":"Never",criticalHit=400});
        if(emergency){Assert.That(model.Press("EMERGENCY_TACTICS","et",[source!],true,true),Is.True);model.CompleteInput("et");model.Advance(1);}
        Assert.That(model.Press("ADLOQUIUM","adlo",[to!],true,true),Is.True);model.Advance(3);model.CompleteInput("adlo");
        var receipt=applied.Single(r=>r.ActionId==185&&r.State=="applied");
        var ordinary=Level90HealingCandidate.Calculate(300,preset.Profile).Baseline;
        var nominal=(uint)decimal.Floor(ordinary*(critical?1.4m:1));
        Assert.That(receipt.NominalAmount,Is.EqualTo(emergency?nominal+nominal*180/100*2:nominal));
        Assert.That(model.Resource("MANA"),Is.EqualTo(9100));Assert.That(model.Faulted,Is.False,model.Failure);
        var shields=transport.CaptureExactShields();
        Assert.That(model.AppliedBarriers,Is.EqualTo(emergency?0:critical?2:1));Assert.That(model.RejectedBarriers,Is.Zero,model.BarrierReason);
        Assert.That(recipient.FindStatus(297,healer.GameObjectId)!=null,Is.EqualTo(!emergency));
        Assert.That(recipient.FindStatus(1918,healer.GameObjectId)!=null,Is.EqualTo(critical&&!emergency));
        var count=applied.Count;model.CompleteInput("adlo");Assert.That(applied,Has.Count.EqualTo(count));
    }

    [Test] public void SourceGroupShieldUsesTheActualFrozenFriendlyRoster()
    {
        var healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==28);
        var recipients=game.World.Party.AllMembers().OfType<SimPartyNpc>().Where(a=>a.ClassJob is 19 or 21).ToArray();
        transport.TryBind(healer,out var source);var targets=recipients.Select(a=>{transport.TryBind(a,out var t);return t!;}).ToArray();NpcCombatPresets.TryGet(28,out var preset);
        var data=CombatJobNativeData.LoadEmbedded();var applied=new List<CombatResolutionResult>();
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>data.Action(id) is{} row?row with{Range=100}:null,applied.Add,"group-shield","SCH",source!,preset!.Profile,preset.Action.Formula,new{procMode="Always",criticalHit=400});
        model.SetFriendlyParty(targets);Assert.That(model.Actions().Single(a=>a.Key=="SUCCOR").AoeHeal,Is.True);
        model.Press("SUCCOR","group",targets,true,true,targets);model.Advance(3);model.CompleteInput("group");
        Assert.That(applied.Count(r=>r.ActionId==186&&r.State=="applied"),Is.EqualTo(2));Assert.That(model.AppliedBarriers,Is.EqualTo(2));
        Assert.That(recipients.All(a=>a.FindStatus(297,healer.GameObjectId)!=null),Is.True);Assert.That(model.Faulted,Is.False,model.Failure);
    }

    [TestCase(false, 28, "SUCCOR", 186u)] [TestCase(true, 28, "SUCCOR", 186u)]
    [TestCase(false, 24, "MEDICA_II", 133u)] [TestCase(true, 24, "MEDICA_II", 133u)]
    [TestCase(true, 24, "MEDICA", 124u)] [TestCase(true, 24, "AFFLATUS_RAPTURE", 16534u)]
    [TestCase(true, 33, "HELIOS", 3600u)] [TestCase(true, 33, "ASPECTED_HELIOS", 3601u)]
    [TestCase(true, 33, "CELESTIAL_OPPOSITION", 16553u)]
    [TestCase(true, 40, "PROGNOSIS", 24286u)] [TestCase(true, 40, "IXOCHOLE", 24299u)]
    public void SelfCenteredGroupSpellSurvivesOutOfRangePartyMembers(bool local, byte job, string key, uint actionId)
    {
        fake.BattleCharas.Player.ClassJob = local ? job : (byte)25;
        SimCharacter caster = local ? game.Player! : game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(n => n.ClassJob == job);
        var close = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(n => n.ClassJob == 21);
        var far = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(n => n.ClassJob == 19);
        close.SetPosition(new Placement(caster.Position + new System.Numerics.Vector3(2, 0, 0), 0));
        far.SetPosition(new Placement(caster.Position + new System.Numerics.Vector3(29, 0, 0), 0));
        transport.TryBind(caster, out var source);
        var targets = new[] { caster, close, far }.Select(member => { transport.TryBind(member, out var token); return token!; }).ToArray();
        NpcCombatPresets.TryGet(job, out var preset);
        var data = CombatJobNativeData.LoadEmbedded();
        using var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, results.Add, "split-group", CombatJobCatalog.Find(job)!.Key,
            source!, preset!.Profile, preset.Action.Formula, new { procMode = "Never" }, localPlayer: local);
        model.SetFriendlyParty(targets);
        Assert.That(model.Press(key, "split", targets, true, true, targets, nativeSequence: local ? (ushort)13 : (ushort)0), Is.True);
        model.Advance(3);
        model.CompleteInput("split");
        Assert.That(results.Where(r => r.ActionId == actionId && r.State == "applied").Select(r => r.TargetEntityId),
            Is.EquivalentTo(new[] { caster.EntityId, close.EntityId }));
        Assert.That(far.FindStatus(297, caster.GameObjectId), Is.Null);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test] public void SourceOwnedPlayerCanDeliverItsOwnAdloquiumShield()
    {
        fake.BattleCharas.Player.ClassJob=28;transport.TryBind(game.Player!,out var source);NpcCombatPresets.TryGet(28,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>new(id,100,1),results.Add,"self-shield","SCH",source!,preset!.Profile,preset.Action.Formula,new{procMode="Never"},localPlayer:true);
        model.Press("ADLOQUIUM","self",[source!],true,true,nativeSequence:57);model.Advance(3);model.CompleteInput("self");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedBarriers,Is.EqualTo(1),model.BarrierReason);
        Assert.That(game.Player!.FindStatus(297,game.Player.GameObjectId),Is.Not.Null);
    }

    [TestCase(false)] [TestCase(true)]
    public void SourceSageShieldUsesPerTargetCriticalHealingAndExistingNativeRules(bool group)
    {
        var healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==28);fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob=40;
        var recipients=game.World.Party.AllMembers().OfType<SimPartyNpc>().Where(a=>a.ClassJob is 19 or 21).Take(group?2:1).ToArray();
        transport.TryBind(healer,out var source);var targets=recipients.Select(a=>{transport.TryBind(a,out var t);return t!;}).ToArray();NpcCombatPresets.TryGet(40,out var preset);
        var data=CombatJobNativeData.LoadEmbedded();var applied=new List<CombatResolutionResult>();
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>data.Action(id) is{} row?row with{Range=100}:null,applied.Add,"sage-shield","SGE",source!,preset!.Profile,preset.Action.Formula,new{procMode="Always",criticalHit=400});
        model.SetFriendlyParty(targets);model.Press("EUKRASIA","euk",[source!],true,true);model.CompleteInput("euk");model.Advance(1.5);
        var action=group?"EUKRASIAN_PROGNOSIS":"EUKRASIAN_DIAGNOSIS";
        Assert.That(model.Press(action,"shield",targets,true,true,targets),Is.True);model.Advance(2);model.CompleteInput("shield");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.AppliedBarriers,Is.EqualTo(2),model.BarrierReason);
        var id=group?24292u:24291u;var receipts=applied.Where(r=>r.ActionId==id&&r.State=="applied").ToArray();Assert.That(receipts,Has.Length.EqualTo(group?2:1));
        Assert.That(receipts.All(r=>r.CalculationSteps!["sourceCritical"]==1&&r.ShieldRemaining>0),Is.True);
        Assert.That(recipients.All(a=>a.FindStatus(group?(ushort)2609:(ushort)2607,healer.GameObjectId)!=null),Is.True);
        if(!group)Assert.That(recipients[0].FindStatus(2608,healer.GameObjectId),Is.Not.Null);
        Assert.That(model.Resource("MANA"),Is.EqualTo(9200));
    }

    [Test] public void UncertainSourceHealingCannotCommitOrReplayItsShield()
    {
        var healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==28);var recipient=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==21);
        transport.TryBind(healer,out var source);transport.TryBind(recipient,out var target);NpcCombatPresets.TryGet(28,out var preset);var observed=new ObserveTransport(transport){FailConfirm=true};
        using var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"uncertain-shield","SCH",source!,preset!.Profile,preset.Action.Formula,new{procMode="Never"});
        model.Press("ADLOQUIUM","once",[target!],true,true);model.Advance(3);model.CompleteInput("once");
        Assert.That(model.Faulted,Is.True);Assert.That(model.AppliedBarriers,Is.Zero);Assert.That(recipient.FindStatus(297,healer.GameObjectId),Is.Null);
        Assert.That(observed.Emitted.Count(e=>e.ActionId==185),Is.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("once"));
    }

    [Test] public void TwoJobsUseTheSameSourceComboClockAndNativeHpExecutor()
    {
        var warrior = Bridge(21); var paladin = Bridge(19);
        var before = enemy.Health;
        Assert.That(warrior.Press("HEAVY_SWING", "war-a", [target]), Is.True);
        Assert.That(paladin.Press("FAST_BLADE", "pld-a", [target]), Is.True);
        Assert.That(enemy.Health, Is.EqualTo(before), "Source application delay must precede native HP writes.");
        warrior.Advance(3); paladin.Advance(3);
        Assert.That(results.Count, Is.EqualTo(2), warrior.Failure + "; " + paladin.Failure); Assert.That(results.All(r => r.State == "applied"), Is.True);
        Assert.That(enemy.Health, Is.LessThan(before));
        Assert.That(Resource(warrior, "STORM_COMBO"), Is.EqualTo(1));
        Assert.That(Resource(paladin, "PLD_COMBO_TRACKER"), Is.EqualTo(1));
        Assert.That(warrior.Press("MAIM", "war-b", [target]), Is.True);
        Assert.That(paladin.Press("RIOT_BLADE", "pld-b", [target]), Is.True);
        warrior.Advance(3); paladin.Advance(3);
        Assert.That(Resource(warrior, "BEAST_GAUGE"), Is.EqualTo(10));
        Assert.That(Resource(paladin, "PLD_COMBO_TRACKER"), Is.EqualTo(2));
        Assert.That(warrior.Press("STORMS_EYE", "war-c", [target]), Is.True);
        Assert.That(paladin.Press("ROYAL_AUTHORITY", "pld-c", [target]), Is.True);
        warrior.Advance(3); paladin.Advance(3);
        Assert.That(Resource(warrior, "SURGING_TEMPEST"), Is.EqualTo(1));
        Assert.That(Resource(paladin, "ATONEMENT_READY"), Is.EqualTo(1));
        Assert.That(results.Count, Is.EqualTo(6));
        Assert.That(results.All(r => r.State == "applied" && r.FormulaRevision == CombatJobModelBridge.Revision), Is.True);
        var hp = enemy.Health;
        Assert.That(warrior.Press("STORMS_EYE", "war-c", [target]), Is.True);
        warrior.Advance(1); Assert.That(enemy.Health, Is.EqualTo(hp));
        Assert.Throws<InvalidOperationException>(() => warrior.Press("MAIM", "war-c", [target]));
    }

    [Test] public void SourceHotAndDotShareTheExecutorAndFriendlyRosterIsFrozen()
    {
        var bridge = Bridge(24);
        var injured = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == 21);
        Assert.That(transport.TryBind(injured, out var friend), Is.True);
        injured.ApplyDamage(10000, 1);
        Assert.That(bridge.Press("REGEN", "regen", [friend!], healing: true), Is.True);
        bridge.Advance(6);
        Assert.That(results.Any(r => r.ActionId == 137 && r.State == "applied" && r.AppliedDelta > 0), Is.True, bridge.Failure);
        var initial = enemy.Health;
        Assert.That(bridge.Press("DIA", "dia", [target]), Is.True);
        bridge.Advance(6);
        Assert.That(results.Count(r => r.ActionId == 16532 && r.State == "applied"), Is.GreaterThanOrEqualTo(2), bridge.Failure);
        Assert.That(enemy.Health, Is.LessThan(initial)); Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(true, false)] [TestCase(true, true)] [TestCase(false, false)]
    public void SelectedP7ConfirmedDirectHitRetainsTargetAfterRangeOrTargetabilityChanges(bool selected, bool untargetable)
    {
        var model = Bridge(21);
        if (selected) model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        var hp = enemy.Health;
        Assert.That(model.Press("HEAVY_SWING", "snapshot-movement", [target]), Is.True);
        enemy.SetPosition(new System.Numerics.Vector3(300, 0, 300));
        if (untargetable) enemy.SetTargetable(false);
        model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(enemy.Health < hp, Is.EqualTo(selected));
        Assert.That(results.Count(r => r.ActionId == 31 && r.State == "applied"), Is.EqualTo(selected ? 1 : 0));
    }

    [Test]
    public void SelectedP7SnapshotDoesNotReviveDespawnedOrCancelledTargets()
    {
        var model = Bridge(21); model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        Assert.That(model.Press("HEAVY_SWING", "snapshot-retired", [target], deferNative:true), Is.True);
        Assert.That(model.CancelInput("snapshot-retired"), Is.True);
        enemy.Despawn(); model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(results.Any(r => r.State == "applied"), Is.False);
    }

    [Test]
    public void SelectedP7ConfirmedTargetStillRejectsActualDespawn()
    {
        var model = Bridge(21); model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase:"P7"));
        Assert.That(model.Press("HEAVY_SWING", "retired-confirmed", [target]), Is.True);
        enemy.Despawn(); model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(results.Single().State, Is.EqualTo("cancelled"));
    }

    [Test]
    public void SelectedP7CastCannotAcquireSnapshotAfterTargetLeavesBeforeConfirmation()
    {
        var model = Bridge(24); model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase:"P7"));
        var hp = enemy.Health;
        Assert.That(model.Press("GLARE_III", "unconfirmed-cast", [target], deferNative:true), Is.True);
        enemy.SetPosition(new System.Numerics.Vector3(300, 0, 300));
        model.Advance(1.6, false); model.CompleteInput("unconfirmed-cast"); model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(enemy.Health, Is.EqualTo(hp));
    }

    [Test]
    public void SelectedP7CastSnapshotsAtConfirmationRatherThanCastStart()
    {
        var model = Bridge(24); model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7"));
        var hp = enemy.Health;
        Assert.That(model.Press("GLARE_III", "snapshot-cast", [target], deferNative:true), Is.True);
        model.Advance(1.6, false);
        Assert.That(model.CompleteInput("snapshot-cast"), Is.True);
        enemy.SetPosition(new System.Numerics.Vector3(300, 0, 300));
        model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(enemy.Health, Is.LessThan(hp));
    }

    [Test] public void LostTargetCancelsOnlyItsEventAndKeepsTheSourceSessionUsable()
    {
        var bridge = Bridge(21);
        Assert.That(bridge.Press("HEAVY_SWING", "accepted", [target]), Is.True);
        enemy.Despawn(); bridge.Advance(1);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        bridge.Advance(2);
        Assert.That(results.Single().State, Is.EqualTo("cancelled"));
        Assert.That(bridge.CancelledTargets, Is.EqualTo(1));
        var next = game.World.Children.OfType<SimEnemy>().First(a => a.SpawnConfig.IsHostile && a.IsActive && !a.Dead && a.Targetable);
        transport.TryBind(next, out var newTarget);
        Assert.That(bridge.Press("MAIM", "next-target", [newTarget!]), Is.True);
        bridge.Advance(3);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(results.Last().State, Is.EqualTo("applied"));
    }

    [Test] public void GroupHealingUsesOneResponseAndIndependentTargetConfirmations()
    {
        var observed = new ObserveTransport(transport); var bridge = Bridge(24, observed);
        var members = game.World.Party.AllMembers().OfType<SimPartyNpc>().Take(2).ToArray();
        var targets = members.Select(member => { member.ApplyDamage(10000, 1); transport.TryBind(member, out var token); return token!; }).ToArray();
        Assert.That(bridge.Press("MEDICA", "group", targets, healing: true), Is.True);
        bridge.Advance(5);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(observed.Emitted.Count, Is.EqualTo(1));
        Assert.That(observed.Emitted[0].Targets!.Count, Is.EqualTo(2));
        Assert.That(observed.Indices, Is.EqualTo(new byte[] { 0, 1 }));
        Assert.That(results.Count, Is.EqualTo(2)); Assert.That(results.All(r => r.AppliedDelta > 0), Is.True);
        Assert.That(results.Select(r => r.GlobalSequence).Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public void LaterConfirmationFailureKeepsTheEarlierReceiptAndNeverReplaysTheGroup()
    {
        var observed = new ObserveTransport(transport) { FailAtIndex = 1 };
        var bridge = Bridge(24, observed);
        var members = game.World.Party.AllMembers().OfType<SimPartyNpc>().Take(2).ToArray();
        var recipients = members.Select(member =>
        {
            member.ApplyDamage(10000, 1);
            Assert.That(transport.TryBind(member, out var recipient), Is.True);
            return recipient!;
        }).ToArray();
        Assert.That(bridge.Press("MEDICA", "late-failure", recipients, healing: true), Is.True);
        bridge.Advance(5);

        Assert.That(bridge.Faulted, Is.True);
        Assert.That(observed.Indices, Is.EqualTo(new byte[] { 0 }));
        Assert.That(results.Select(r => r.State), Is.EqualTo(new[] { "applied", "partial" }));
        Assert.That(results.Select(r => r.TargetEntityId), Is.EqualTo(recipients.Select(t => t.EntityId)));
        Assert.That(results.Select(r => r.ExecutionId).Distinct().Count(), Is.EqualTo(2));
        Assert.That(results[1].GlobalSequence, Is.EqualTo(results[0].GlobalSequence).And.Not.Zero);
        var health = members.Select(m => m.Health).ToArray();
        Assert.Throws<InvalidOperationException>(() => bridge.Advance(1));
        Assert.That(members.Select(m => m.Health), Is.EqualTo(health));
        Assert.That(observed.Emitted, Has.Count.EqualTo(1));
    }

    [Test] public void PostEmissionFailureCannotReplayOrFallBackToAnotherExecutor()
    {
        var observed = new ObserveTransport(transport) { FailConfirm = true }; var bridge = Bridge(21, observed);
        Assert.That(bridge.Press("HEAVY_SWING", "once", [target]), Is.True);
        bridge.Advance(1); var hp = enemy.Health;
        Assert.That(bridge.Faulted, Is.True); Assert.That(results.Single().State, Is.EqualTo("partial"));
        Assert.That(observed.Emitted.Count, Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(() => bridge.Press("HEAVY_SWING", "once", [target]));
        Assert.Throws<InvalidOperationException>(() => bridge.Advance(1));
        Assert.That(enemy.Health, Is.EqualTo(hp)); Assert.That(observed.Emitted.Count, Is.EqualTo(1));
    }

    [Test] public void RaidTargetAdmissionRetriesTheOriginalAndDropsOnlyUnreachableSecondaries()
    {
        var model = Bridge(21);
        var source = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(npc => npc.ClassJob == 21);
        var sourceProxy = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
        var targetProxy = fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;
        var other = game.World.Children.OfType<SimEnemy>().First(e => e != enemy && e.Targetable && e.SpawnConfig.IsHostile);
        Assert.That(transport.TryBind(other, out var second), Is.True);
        var otherProxy = fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;
        var action = new CombatJobActionMetadata(31, 3, 1);
        var far = new System.Numerics.Vector3(100, 0, 100);
        sourceProxy.Position = System.Numerics.Vector3.Zero;
        targetProxy.Position = far;
        otherProxy.Position = sourceProxy.Position;
        Assert.That(model.ReachableHostileTargets(target, [target, second!], action, out var reason), Is.Empty);
        Assert.That(reason, Does.Contain("range"));
        targetProxy.Position = sourceProxy.Position;
        otherProxy.Position = far;
        Assert.That(model.ReachableHostileTargets(target, [target, second!], action, out _), Is.EqualTo(new[] { target }));
        var invalid = target with { Generation = target.Generation + 1 };
        Assert.That(model.ReachableHostileTargets(invalid, [invalid], action, out reason), Is.Empty);
        Assert.That(reason, Does.Contain("generation"));
    }

    [Test] public void AttachedPeriodicEffectsContinueOutsideTheOriginalCastRange()
    {
        var bridge = Bridge(24);
        var actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == 24);
        Assert.That(bridge.Press("DIA", "attached", [target]), Is.True);
        bridge.Advance(2);
        var initial = enemy.Health;
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Position += new System.Numerics.Vector3(500, 0, 0);
        bridge.Advance(6);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(enemy.Health, Is.LessThan(initial)); Assert.That(bridge.CancelledTargets, Is.Zero);
    }
}
