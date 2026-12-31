using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules=AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;
public sealed class CombatMeleeArmsLengthTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge bridge=null!;
    private SimPartyNpc owner=null!;private CombatActorToken source=null!;
    private void Start(string job,int level=90)
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())member.AiEnabled=false;
        owner=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();owner.SetPosition(new Vector3(0,0,1));
        var jobId=CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId;fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=(byte)jobId;
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(owner,out var token);source=token!;engine=new();
        NpcCombatPresets.TryGet(jobId,out var p);var data=CombatJobNativeData.LoadEmbedded();
        bridge=new(engine.Dispatch,transport,data.Action,_=>{},"arms",job,source,p!.Profile with{Level=level},p.Action.Formula,nativeData:data);
    }
    [TearDown] public void Stop(){bridge?.Dispose();engine?.Dispose();game?.Dispose();}
    private void Apply()
    {
        Assert.That(bridge.Press("ARMS_LENGTH","arms",[source],true,true),Is.True);
        Assert.That(bridge.CompleteInput("arms"),Is.True);bridge.Advance(.63);fake.Frame(0,game.World.Tick);
        Assert.That(bridge.Faulted,Is.False,bridge.Failure);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.True);
    }
    private void AdvanceTogether(double seconds)
    {
        while(seconds>1e-8)
        {
            var step=Math.Min(.05,seconds);fake.Frame((float)step,game.Tick);
            // FakeCharacter advances casts/carries but does not tick native StatusManager timers.
            var actor=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;
            foreach(var key in actor.Statuses.Keys.Where(k=>k.StatusId==1209).ToArray())
                actor.Statuses[key]=actor.Statuses[key] with{RemainingTime=Math.Max(0,actor.Statuses[key].RemainingTime-(float)step)};
            bridge.Advance(step);fake.Frame(0,game.World.Tick);seconds-=step;
        }
    }
    [TestCase("MNK")][TestCase("DRG")][TestCase("NIN")][TestCase("SAM")][TestCase("RPR")][TestCase("VPR")]
    public void EveryMeleeUsesConfirmedSelfGrantForSixSeconds(string job)
    {
        Start(job);Assert.That(bridge.Press("ARMS_LENGTH","arms",[source],true,true),Is.True);Assert.That(bridge.CompleteInput("arms"),Is.True);
        AdvanceTogether(.61);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);
        AdvanceTogether(.02);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.True);
        var grant=bridge.ConfirmedGrants().Single(g=>g.SourceKey=="ARMS_LENGTH");Assert.That(grant.Remaining,Is.EqualTo(5.99).Within(.001));
        AdvanceTogether(5.98);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.True);
        AdvanceTogether(.02);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);
        Assert.That(owner.FindStatus(1209,owner.GameObjectId),Is.Null);
    }
    [TestCase(70)][TestCase(80)][TestCase(100)] public void UtilityProfileIsIndependentOfDamageLevelCalibration(int level)
    {Start("MNK",level);Apply();Assert.That(bridge.ConfirmedGrants().Single(g=>g.SourceKey=="ARMS_LENGTH").SourceLevel,Is.EqualTo(level));}
    [Test] public void PendingNativeInputCannotAuthorizeMovementImmunity()
    {
        Start("MNK");Assert.That(bridge.Press("ARMS_LENGTH","pending",[source],true,true),Is.True);bridge.Advance(1);fake.Frame(0,game.World.Tick);
        Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);Assert.That(owner.FindStatus(1209,owner.GameObjectId),Is.Null);
    }
    [TestCase("remove")][TestCase("replace")][TestCase("refresh")][TestCase("native")][TestCase("job")][TestCase("dispose")]
    public void LostOrChangedOriginalGrantCannotBeReauthorized(string mode)
    {
        Start("MNK");Apply();var status=owner.FindStatus(1209,owner.GameObjectId)!;
        if(mode is "remove" or "replace")owner.RemoveStatus(1209,owner.GameObjectId);
        if(mode=="replace")owner.AddStatus(1209,5,sourceObject:owner.GameObjectId);
        if(mode=="refresh")status.Reapply(5,0);
        if(mode=="job")fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=21;
        if(mode=="dispose")bridge.Dispose();
        fake.Frame(0,game.World.Tick);
        if(mode=="native")
        {var actor=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;var key=actor.Statuses.Keys.Single(k=>k.StatusId==1209);actor.Statuses[key]=actor.Statuses[key] with{SourceEntityId=123456};}
        Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);
        if(mode is "remove" or "replace" or "refresh"){bridge.Advance(0);fake.Frame(0,game.World.Tick);Assert.That(owner.HasConfirmedKnockbackImmunity,Is.False);}
    }
    [TestCase(KnockbackResistance.Resistible,false)][TestCase(KnockbackResistance.Piercing,true)][TestCase(KnockbackResistance.Unreviewed,true)]
    public void SharedEnemyEffectSuppressesOnlyReviewedResistibleMovement(KnockbackResistance resistance,bool moves)
    {
        Start("MNK");Apply();var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);enemy.SetPosition(Vector3.Zero);
        var before=owner.Position;var action=new EnemyAction(25308){Effects=[EnemyActionEffects.Push(4,8,resistance:resistance)],Area=new(){AdjustTargets=(_,_)=>new[]{owner}},Timing=new(){DamageDelay=0}};
        Assert.That(enemy.TryResolveAndReleaseNow(action,enemy),Is.True);fake.Frame(.6f,game.World.Tick);
        Assert.That(Vector3.Distance(owner.Position,before)>1,Is.EqualTo(moves));
    }
    [TestCase(true, false, KnockbackResistance.Resistible, true)]
    [TestCase(false, false, KnockbackResistance.Resistible, true)]
    [TestCase(true, true, KnockbackResistance.Resistible, false)]
    [TestCase(false, true, KnockbackResistance.Piercing, true)]
    public void SurvivingLethalDamageDoesNotCancelTheSameHitsPush(bool practice, bool arms, KnockbackResistance resistance, bool moves)
    {
        Start("MNK");
        if (arms) Apply();
        game.GodMode = practice;
        if (!practice) owner.AddStatus(82, 10, sourceObject: owner.GameObjectId);
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile && e.Targetable);
        enemy.SetPosition(Vector3.Zero);
        var before = owner.Position;
        var action = new EnemyAction(25308)
        {
            Effects = [EnemyActionEffects.Damage(Severity.Lethal), EnemyActionEffects.Push(4, 8, resistance: resistance)],
            Area = new() { AdjustTargets = (_, _) => new[] { owner } },
            Timing = new() { DamageDelay = 0 },
        };
        Assert.That(enemy.TryResolveAndReleaseNow(action, enemy), Is.True);
        fake.Frame(.6f, game.World.Tick);
        Assert.That(owner.Dead, Is.False);
        Assert.That(Vector3.Distance(owner.Position, before) > 1, Is.EqualTo(moves));
    }
    [TestCase(25308,true)][TestCase(12345,false)]
    public void DsrResolverUsesConfirmedImmunityOnlyForReviewedFaithUnmoving(int actionId,bool immune)
    {
        Start("MNK");Apply();var encounter=new Rules.DsrEncounter(7){ProtectedPractice=true,TrainingAssist=true,EnableNominalAutoAttacks=false,ConfirmedKnockbackImmunity=slot=>slot==0&&owner.HasConfirmedKnockbackImmunity};
        encounter.SelectPhase(Rules.Phase.P1Knights);encounter.Timeline.Clear();encounter.Hazards.Clear();encounter.SetPaused(false);
        foreach(var member in encounter.Party)member.Position=new(0,1);
        encounter.Hazards.Add(new Rules.Hazard{Shape=Rules.Shape.Knockback,ActionId=actionId,Resolve=.05f,Origin=new(0,0),KnockbackDistance=4,Label="Explicit synthetic knockback"});
        encounter.Advance(.1f);Assert.That(encounter.Party[0].Position.Y,Is.EqualTo(immune?1:5).Within(.001));Assert.That(encounter.Party[1].Position.Y,Is.EqualTo(5).Within(.001));
    }
    [Test] public void RawMetadataAndOriginalSourceWindowsRemainSeparate()
    {
        Start("MNK");Assert.That(CombatJobNativeData.LoadEmbedded().Status("MNK","ARMS_LENGTH"),Is.Null);
        engine.Dispatch(new{op="create",id="legacy",job="MNK",level=100});engine.Dispatch(new{op="press",id="legacy",action="ARMS_LENGTH",sequence="legacy"});
        var state=engine.Dispatch(new{op="advance",id="legacy",seconds=1});var r=state.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="ARMS_LENGTH");
        Assert.That(r.GetProperty("remaining").GetDouble(),Is.EqualTo(6.12).Within(.001));
    }
}
