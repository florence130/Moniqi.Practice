using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatDsrTankStatusTests
{
    private sealed class FailConfirmation(OwnedWorldCombatTransport inner):ICombatResolutionTransport,ICombatJobStateTransport
    {
        public bool IsFrameworkThread=>inner.IsFrameworkThread;
        public bool Ready=>inner.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>inner.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData action)=>inner.Emit(source,action);
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>inner.ApplyDamage(target,amount,action);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>inner.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)=>throw new InvalidOperationException("Injected native status confirmation failure.");
        public void SynchronizeJobState(CombatActorToken source,string job,JsonElement state,CombatJobNativeData data,
            IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friendly)
            =>inner.SynchronizeJobState(source,job,state,data,enemies,friendly);
        public void ClearJobState(CombatActorToken source)=>inner.ClearJobState(source);
    }

    private FakeGame fake=null!;
    private Game game=null!;
    private OwnedWorldCombatTransport owned=null!;
    private EmbeddedJobEngine engine=null!;
    private CombatJobNativeData data=null!;
    private SimPartyNpc actor=null!;
    private CombatActorToken source=null!;
    private readonly List<CombatJobModelBridge> models=[];

    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var member in game.World.Party.AllMembers())
        {if(member is SimPartyNpc npc)npc.AiEnabled=false;member.SetPosition(Vector3.Zero);}
        actor=(SimPartyNpc)game.World.Party.Get(0)!;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(owned.TryBind(actor,out var bound),Is.True);source=bound!;
        engine=new();data=CombatJobNativeData.LoadEmbedded();
    }

    [TearDown]public void Stop()
    {foreach(var model in models)model.Dispose();models.Clear();engine.Dispose();game.Dispose();}

    private CombatJobModelBridge Model(string job,int level=90,string? selection=CombatDsrTankStatusRules.Profile90,ICombatResolutionTransport? transport=null,bool dsrRole=false)
    {
        var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==job);
        fake.BattleCharas.Find(actor.EntityId)!.ClassJob=(byte)identity.JobId;
        Assert.That(NpcCombatPresets.TryGet(identity.JobId,out var preset),Is.True);
        var model=new CombatJobModelBridge(engine.Dispatch,transport??owned,data.Action,_=>{},"tank-status-"+models.Count,
            job,source,preset!.Profile with{Level=level},preset.Action.Formula,nativeData:data,tankStatusProfile:selection,selectedDsrCaster:dsrRole);
        model.SetFriendlyParty([source]);models.Add(model);return model;
    }

    private void Step(CombatJobModelBridge model,double seconds)
    {
        for(var elapsed=0d;elapsed<seconds-1e-7;)
        {
            var dt=Math.Min(.05,seconds-elapsed);elapsed+=dt;
            fake.Frame((float)dt,d=>{game.Events.Advance(d);game.World.Tick(d);});model.Advance(dt);
        }
    }
    private bool Has(ushort status)=>actor.ActiveStatusSnapshot.Any(s=>s.StatusId==status);
    private static JsonElement Resource(CombatJobModelBridge model,string key)
        =>model.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key);
    private uint PlumeQuote()=>IncomingDamage.Taken(actor,DragonsongNumbers.Unmitigated("P6",27945)!.Value,
        DamageKind.Magic,new Rng(77),true,includeShields:false);
    private void Press(CombatJobModelBridge model,string action,string sequence="tank")
        =>Assert.That(model.Press(action,sequence,[source],true,true,[source]),Is.True,model.Failure);
    private int Emissions(uint action)=>fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==action);

    [TestCase(false)]
    [TestCase(true)]
    public void PlayerFeintReplacesNpcAcrossResyncAndOldExpiry(bool sameFrame)
    {
        var npc = Model("DRG", selection: null, dsrRole: true);
        var player = game.Player!;
        fake.BattleCharas.Player.ClassJob = 34;
        Assert.That(owned.TryBind(player, out var provider), Is.True);
        Assert.That(NpcCombatPresets.TryGet(34, out var preset), Is.True);
        var sam = new CombatJobModelBridge(engine.Dispatch, owned, data.Action, _ => { }, "player-feint",
            "SAM", provider!, preset!.Profile, preset.Action.Formula, nativeData: data, localPlayer: true, selectedDsrCaster: true);
        models.Add(sam);
        sam.SetFriendlyParty([provider!]);
        var boss = game.World.Children.OfType<SimEnemy>().First(e => e.Targetable && e.IsAlive());
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        void Release(CombatJobModelBridge model, string sequence)
        {
            model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P1"));
            Assert.That(model.Press("FEINT", sequence, [target!], false, true,
                nativeSequence: model == sam ? (ushort)71 : (ushort)0), Is.True, model.Failure);
            Assert.That(model.CompleteInput(sequence), Is.True, model.Failure);
        }
        Release(npc, "npc-feint");
        if (!sameFrame) Step(npc, 3);
        Release(sam, "player-feint");
        if (sameFrame) npc.Advance(.8);
        var original = boss.FindStatus(1195, actor.GameObjectId);
        Assert.That(original, Is.Not.Null);
        if (sameFrame) sam.Advance(.8);
        else Step(sam, .8);
        Assert.That(original!.IsActive, Is.False);
        var replacement = boss.FindStatus(1195, player.GameObjectId);
        Assert.That(replacement, Is.Not.Null);
        npc.Advance(.1);
        if (!sameFrame) Step(npc, 7.6);
        fake.Frame(0, game.World.Tick);
        Assert.That(boss.ActiveStatusSnapshot.Count(s => s.StatusId == 1195), Is.EqualTo(1));
        Assert.That(boss.FindStatus(1195, player.GameObjectId), Is.SameAs(replacement));
        var native = fake.BattleCharas.Find(boss.EntityId)!.Statuses.Values.Single(s => s.StatusId == 1195);
        Assert.That(native.SourceEntityId, Is.EqualTo(player.EntityId));
        Assert.That(native.RemainingTime, Is.Positive);
        Assert.That(npc.Faulted || sam.Faulted, Is.False, $"{npc.Failure} {sam.Failure}");
    }

    [TestCase("DRG", "P1")] [TestCase("SAM", "P1")]
    [TestCase("DRG", "P6")] [TestCase("SAM", "P6")]
    [TestCase("RPR", "P1")] [TestCase("NIN", "P1")] [TestCase("VPR", "P1")]
    [TestCase("RPR", "P6")] [TestCase("NIN", "P6")] [TestCase("VPR", "P6")]
    public void FeintReducesMagicOnlyFromItsConfirmedEnemy(string job, string phase)
    {
        var model = Model(job, selection: null, dsrRole: true);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        var enemies = game.World.Children.OfType<SimEnemy>().Where(e => e.Targetable && e.IsAlive()).Take(2).ToArray();
        Assert.That(enemies.Length, Is.EqualTo(2));
        Assert.That(owned.TryBind(enemies[0], out var target), Is.True);
        Assert.That(model.Press("FEINT", "opening", [target!], false, true), Is.True, model.Failure);
        Assert.That(enemies[0].FindStatus(1195, actor.GameObjectId), Is.Null);
        Assert.That(model.CompleteInput("opening"), Is.True);
        Step(model, .8);
        var status = enemies[0].FindStatus(1195, actor.GameObjectId);
        Assert.That(status?.RemainingTime, Is.InRange(8.9f, 10f));
        var reduction = AnoMech.Core.UserActions.Mitigation.Effective(enemies[0].ActiveStatusSnapshot.Select(s => s.StatusId), DamageKind.Magic);
        Assert.That(reduction, Is.EqualTo(.05f).Within(.0001f));
        Assert.That(enemies[1].FindStatus(1195, actor.GameObjectId), Is.Null);
        Assert.That(actor.FindStatus(1195, actor.GameObjectId), Is.Null);
        Step(model, 10.2);
        Assert.That(enemies[0].FindStatus(1195, actor.GameObjectId), Is.Null);
    }

    [TestCase("VPR", 16.4f, 19.458f, 24.49f)]
    [TestCase("NIN", 21.7f, 24.49f, 29.522f)]
    public void BrightwingHelperUsesOnlyConfirmedPrisonFeint(string job, float press, float first, float second)
    {
        var model = Model(job, selection: null, dsrRole: true);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P1.5"));
        var enemies = game.World.Children.OfType<SimEnemy>().Where(e => e.Targetable && e.IsAlive()).Take(2).ToArray();
        var boss = enemies[0];
        var helper = enemies[1];
        var fight = (DragonsongFight)DragonsongNumbers.For("P1.5")!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var wing = fight.Hit(DragonsongActions.Brightwing, helper)!.Value;
        var patient = game.World.Party.Get(PartyRole.RegenHealer)!;
        uint Quote() => IncomingDamage.Taken(patient, wing, DamageKind.Magic, new Rng(4025), true,
            ((IDutyNumbers)fight).EnemyDebuffs(helper), includeShields: false, numbers: fight);
        var bare = Quote();
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(model.Press("FEINT", "prison", [target!], false, true), Is.True, model.Failure);
        Assert.That(Quote(), Is.EqualTo(bare));
        Assert.That(model.CompleteInput("prison"), Is.True);
        fight.ConfirmPlannedAction(actor, DragonsongFight.Move.Feint, boss);
        Step(model, first - press);
        Assert.That(boss.FindStatus(1195, actor.GameObjectId), Is.Not.Null);
        Assert.That(helper.FindStatus(1195, actor.GameObjectId), Is.Null);
        Assert.That(Quote(), Is.EqualTo(bare * .95f).Within(1));
        Step(model, second - first);
        Assert.That(Quote(), Is.EqualTo(bare * .95f).Within(1));
        Step(model, 11f - (second - press));
        Assert.That(Quote(), Is.EqualTo(bare));
    }

    [Test]
    public void FurtherRuinRequiresEnergyDrainConfirmationAndIsConsumedByRuinIV()
    {
        var model = Model("SMN", selection: null, dsrRole: true);
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.Targetable && e.IsAlive());
        Assert.That(owned.TryBind(enemy, out var target), Is.True);
        Assert.That(model.Press("ENERGY_DRAIN", "drain", [target!], false, true), Is.True);
        Assert.That(Has(2701), Is.False);
        Assert.That(model.CompleteInput("drain"), Is.True);
        Step(model, 1.6);
        Assert.That(Has(2701), Is.True);
        Assert.That(model.Press("RUIN_IV", "ruin", [target!], false, true), Is.True);
        Assert.That(model.CompleteInput("ruin"), Is.True);
        Step(model, 1.6);
        Assert.That(Has(2701), Is.False);
    }

    [TestCase("PLD","HOLY_SHELTRON","HOLY_SHELTRON",(ushort)2674,8d,0d,.7225d,1d)]
    [TestCase("WAR","VENGEANCE","VENGEANCE",(ushort)89,15d,.62d,.7d,1d)]
    [TestCase("WAR","BLOODWHETTING","STEM_THE_FLOW",(ushort)2679,4d,.45d,.81d,.9d)]
    public void OriginalNativeConfirmedGrantChangesActualPlumeQuoteAndExpiresOnOriginalTimer(
        string job,string action,string resource,ushort status,double duration,double delay,double firstMultiplier,double expiredMultiplier)
    {
        var model=Model(job);var bare=PlumeQuote();
        Assert.That(Has(status),Is.False);Press(model,action);Step(model,.1);
        Assert.That(Has(status),Is.False,"A predicted source resource must not become native mitigation before input confirmation.");
        Assert.That(PlumeQuote(),Is.EqualTo(bare));
        Assert.That(model.CompleteInput("tank"),Is.True,model.Failure);Step(model,.6);
        Assert.That(Has(status),Is.True);
        var expectsShield=action=="BLOODWHETTING";
        Assert.That(Has(2680),Is.EqualTo(expectsShield));
        Assert.That(owned.HasConfirmedShield(source,source,2680,0),Is.EqualTo(expectsShield));
        Assert.That(Resource(model,resource).GetProperty("remaining").GetDouble(),Is.EqualTo(duration+delay-.7).Within(.001));
        Assert.That(model.ConfirmedGrants().Any(g=>g.StatusId==status&&g.SourceKey==resource&&g.Sequence=="tank"),Is.True);
        Assert.That(PlumeQuote(),Is.EqualTo(bare*firstMultiplier).Within(2));
        var remaining=Resource(model,resource).GetProperty("remaining").GetDouble();
        Step(model,remaining-.05);Assert.That(Has(status),Is.True);
        Step(model,.1);Assert.That(Has(status),Is.False);
        Assert.That(PlumeQuote(),Is.EqualTo(bare*expiredMultiplier).Within(2));
        Assert.That(model.Faulted,Is.False,model.Failure);
    }

    [TestCase("PLD","HOLY_SHELTRON",(ushort)2674,25746u,false)]
    [TestCase("PLD","HOLY_SHELTRON",(ushort)2674,25746u,true)]
    [TestCase("WAR","VENGEANCE",(ushort)89,44u,false)]
    [TestCase("WAR","VENGEANCE",(ushort)89,44u,true)]
    [TestCase("WAR","BLOODWHETTING",(ushort)2679,25751u,false)]
    [TestCase("WAR","BLOODWHETTING",(ushort)2679,25751u,true)]
    public void CancelBeforeNativeConfirmationKeepsSpentOriginalResourcesWithoutPublishingMitigation(
        string job,string action,ushort status,uint actionId,bool afterSourceApplication)
    {
        var model=Model(job);var bare=PlumeQuote();var oath=job=="PLD"?model.Resource("OATH_GAUGE"):0;
        Press(model,action);if(afterSourceApplication)Step(model,1);
        var cooldowns=model.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.That(model.CancelInput("tank"),Is.True);
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(cooldowns),"Cancelling an unconfirmed native packet must not refund original cooldowns.");
        if(job=="PLD")Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(oath-50));
        model.CompleteInput("tank");Step(model,1);
        Assert.That(Has(status),Is.False);Assert.That(PlumeQuote(),Is.EqualTo(bare));
        Assert.That(Emissions(actionId),Is.Zero);Assert.That(model.ConfirmedGrants(),Is.Empty);
        Assert.That(model.Actions(actionId).Single(a=>a.Key==action).Ready,Is.False);
    }

    [TestCase("PLD","HOLY_SHELTRON",(ushort)2674,25746u)]
    [TestCase("WAR","VENGEANCE",(ushort)89,44u)]
    [TestCase("WAR","BLOODWHETTING",(ushort)2679,25751u)]
    public void FailedNativeAcknowledgementCannotProjectOrReplayTheSourcePrediction(string job,string action,ushort status,uint actionId)
    {
        var model=Model(job,transport:new FailConfirmation(owned));var bare=PlumeQuote();Press(model,action);Step(model,1);
        Assert.That(model.CompleteInput("tank"),Is.False);Assert.That(model.Faulted,Is.True);
        Assert.That(Has(status),Is.False);Assert.That(PlumeQuote(),Is.EqualTo(bare));Assert.That(model.ConfirmedGrants(),Is.Empty);
        var emitted=Emissions(actionId);Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("tank"));Assert.That(Emissions(actionId),Is.EqualTo(emitted));
    }

    [TestCase("PLD","HOLY_SHELTRON",(ushort)2674)]
    [TestCase("WAR","VENGEANCE",(ushort)89)]
    [TestCase("WAR","BLOODWHETTING",(ushort)2679)]
    public void ActualSourceDeathRemovesItsConfirmedMitigationAndBlocksStaleProjection(string job,string action,ushort status)
    {
        var model=Model(job);Press(model,action);Assert.That(model.CompleteInput("tank"),Is.True);Step(model,1);
        Assert.That(Has(status),Is.True);var hp=actor.Health;
        Assert.That(owned.ApplyDamage(source,hp,27945),Is.EqualTo(hp));Assert.That(actor.Dead,Is.True);
        Step(model,.2);Assert.That(Has(status),Is.False);Assert.That(model.ConfirmedGrants(),Is.Empty);
        Assert.That(model.SourceDeathStateReason,Is.Not.Null);
    }

    [TestCase("PLD",70)] [TestCase("PLD",80)] [TestCase("PLD",100)]
    [TestCase("WAR",70)] [TestCase("WAR",80)] [TestCase("WAR",100)]
    [TestCase("DRK",90)] [TestCase("GNB",90)]
    public void ExplicitContractRejectsDifferentLevelOrJobBeforeCreatingSourceState(string job,int level)
        =>Assert.Throws<InvalidOperationException>(()=>Model(job,level));

    [Test]public void ExplicitContractRejectsAnotherVersion()
        =>Assert.Throws<InvalidOperationException>(()=>Model("WAR",selection:"cn-2026.10.06-dsr-tank-status90-v2"));

    [Test]public void StatusOverrideCopiesOnlyTheSelectedJobAndLeavesRawCatalogAndShieldUntouched()
    {
        var pld=data.WithDsrTankStatus90("PLD",90,CombatDsrTankStatusRules.Profile90);
        var war=data.WithDsrTankStatus90("WAR",90,CombatDsrTankStatusRules.Profile90);
        Assert.That(pld.Status("PLD","HOLY_SHELTRON"),Is.EqualTo(2674));
        Assert.That(war.Status("WAR","VENGEANCE"),Is.EqualTo(89));Assert.That(war.Status("WAR","STEM_THE_FLOW"),Is.EqualTo(2679));
        Assert.That(pld.Status("WAR","VENGEANCE"),Is.Null);Assert.That(war.Status("PLD","HOLY_SHELTRON"),Is.Null);
        foreach(var catalog in new[]{data,pld,war})Assert.That(catalog.Status("WAR","STEM_THE_TIDE"),Is.Null);
        Assert.That(data.Status("PLD","HOLY_SHELTRON"),Is.Null);Assert.That(data.Status("WAR","VENGEANCE"),Is.Null);Assert.That(data.Status("WAR","STEM_THE_FLOW"),Is.Null);
        Assert.That(pld.MappedStatuses,Is.EqualTo(data.MappedStatuses+1));Assert.That(war.MappedStatuses,Is.EqualTo(data.MappedStatuses+2));
    }

    [TestCase("PLD",70)] [TestCase("PLD",80)] [TestCase("PLD",90)] [TestCase("PLD",100)]
    [TestCase("WAR",70)] [TestCase("WAR",80)] [TestCase("WAR",90)] [TestCase("WAR",100)]
    public void DefaultUnselectedConstructorRetainsOriginalContract(string job,int level)
        =>Assert.That(Model(job,level,selection:null).TankStatusProfile,Is.Null);

    [TestCase("PLD","HOLY_SHELTRON",(ushort)2674,.85d)]
    [TestCase("WAR","VENGEANCE",(ushort)89,1d)]
    [TestCase("WAR","BLOODWHETTING",(ushort)2679,.9d)]
    public void Unselected90KeepsItsPreviousNativeMappingsAndIncomingQuote(string job,string action,ushort missing,double multiplier)
    {
        var model=Model(job,selection:null);var bare=PlumeQuote();Press(model,action);
        Assert.That(model.CompleteInput("tank"),Is.True);Step(model,1);
        Assert.That(Has(missing),Is.False);Assert.That(PlumeQuote(),Is.EqualTo(bare*multiplier).Within(2));
    }
}
