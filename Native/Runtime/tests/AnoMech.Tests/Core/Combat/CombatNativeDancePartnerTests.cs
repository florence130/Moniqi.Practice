using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Native.Interfaces;
using System.Numerics;

namespace AnoMech.Tests;

public sealed class CombatNativeDancePartnerTests
{
    private sealed class FailedConfirmation(OwnedWorldCombatTransport native):ICombatResolutionTransport
    {
        public bool IsFrameworkThread=>native.IsFrameworkThread;public bool Ready=>native.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>native.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData action)=>native.Emit(source,action);
        public uint ApplyDamage(CombatActorToken target,uint amount,uint actionId)=>native.ApplyDamage(target,amount,actionId);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>native.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)=>throw new InvalidOperationException("Injected native confirmation failure");
    }
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport transport=null!;
    private SimPartyNpc dancer=null!,first=null!,second=null!;
    private CombatActorToken source=null!,one=null!,two=null!;
    private EmbeddedJobEngine engine=null!;private CombatJobNativeData data=null!;
    private readonly List<CombatJobModelBridge> models=[];
    [SetUp] public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var bots=game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();dancer=bots[0];first=bots[1];second=bots[2];
        fake.BattleCharas.ActorAt(dancer.Proxy!.Slot)!.ClassJob=38;
        dancer.SetPosition(Vector3.Zero);first.SetPosition(Vector3.Zero);second.SetPosition(Vector3.Zero);
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(dancer,out var a);source=a!;transport.TryBind(first,out var b);one=b!;transport.TryBind(second,out var c);two=c!;
        engine=new();data=CombatJobNativeData.LoadEmbedded();
    }
    [TearDown] public void End(){foreach(var model in models)model.Dispose();models.Clear();engine.Dispose();game.Dispose();}
    private CombatJobModelBridge Model(ICombatResolutionTransport? native=null)
    {
        NpcCombatPresets.TryGet(38,out var preset);
        CombatJobActionMetadata? Metadata(uint id)=>data.Action(id) is{} row?row with{AttackType=row.AttackType is >=1 and <=6?row.AttackType:(byte)1}:null;
        var model=new CombatJobModelBridge(engine.Dispatch,native??transport,Metadata,_=>{},"dnc","DNC",source,preset!.Profile,preset.Action.Formula,nativeData:data);
        model.SetFriendlyParty([source,one,two]);models.Add(model);return model;
    }
    private void Act(CombatJobModelBridge model,string key,string sequence,CombatActorToken target)
    {
        Assert.That(model.Press(key,sequence,[target],healing:true,deferNative:true,friendlyTargets:[target]),Is.True,key);
        Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);model.Advance(1.1);
        Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test] public void BindingDisplaysPermanentOwnedPairAndSwitchRemovesOnlyTheOldPair()
    {
        var unrelated=first.AddStatus(1824,sourceObject:second.GameObjectId)!;
        transport.SynchronizeDancePartner(source,one);
        Assert.That(dancer.FindStatus(1823,dancer.GameObjectId),Is.Not.Null);Assert.That(first.FindStatus(1824,dancer.GameObjectId),Is.Not.Null);
        transport.SynchronizeDancePartner(source,one);Assert.That(dancer.ActiveStatuses.Count(s=>s.StatusId==1823),Is.EqualTo(1));
        transport.SynchronizeDancePartner(source,two);
        Assert.That(first.FindStatus(1824,dancer.GameObjectId),Is.Null);Assert.That(unrelated.IsActive,Is.True);
        Assert.That(second.FindStatus(1824,dancer.GameObjectId),Is.Not.Null);
        transport.ClearDancePartner(source);
        Assert.That(dancer.FindStatus(1823,dancer.GameObjectId),Is.Null);Assert.That(second.FindStatus(1824,dancer.GameObjectId),Is.Null);
        Assert.That(unrelated.IsActive,Is.True);
    }
    [Test] public void UnselectedSessionAndRejectedSelfDoNotCreatePartnerStatus()
    {
        transport.SynchronizeDancePartner(source,null);
        Assert.That(dancer.FindStatus(1823,dancer.GameObjectId),Is.Null);
        Assert.Throws<InvalidOperationException>(()=>transport.SynchronizeDancePartner(source,source));
        Assert.That(dancer.FindStatus(1824,dancer.GameObjectId),Is.Null);
    }
    [Test] public void SourceDefaultPartnerIsDisabledAndClosedPositionBindsOnlyAfterNativeRelease()
    {
        var model=Model();
        Assert.That(model.Resource("CLOSED_POSITION"),Is.Zero);Assert.That(model.Resource("DANCE_PARTNER"),Is.Zero);
        Assert.That(model.Press("CLOSED_POSITION","closed",[one],true,true,[one]),Is.True);
        Assert.That(model.DancePartner,Is.Null);Assert.That(first.FindStatus(1824,dancer.GameObjectId),Is.Null);
        Assert.That(model.CompleteInput("closed"),Is.True,model.Failure);
        Assert.That(model.DancePartner,Is.EqualTo(one));Assert.That(first.FindStatus(1824,dancer.GameObjectId),Is.Not.Null);
        Assert.That(second.FindStatus(1824,dancer.GameObjectId),Is.Null);
        Assert.That(model.CompleteInput("closed"),Is.True);Assert.That(first.ActiveStatuses.Count(s=>s.StatusId==1824),Is.EqualTo(1));
    }
    [Test] public void ActualDevilmentBuffsOnlyTheConfirmedPartnerAndEndingRetiresTheirBuff()
    {
        var model=Model();Act(model,"CLOSED_POSITION","closed",one);model.Advance(30);Act(model,"DEVILMENT","devilment",source);
        transport.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(dancer.FindStatus(1825,dancer.GameObjectId),Is.Not.Null);Assert.That(first.FindStatus(1825,dancer.GameObjectId),Is.Not.Null);
        Assert.That(second.FindStatus(1825,dancer.GameObjectId),Is.Null);
        Act(model,"ENDING","ending",source);transport.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(model.DancePartner,Is.Null);Assert.That(first.FindStatus(1824,dancer.GameObjectId),Is.Null);
        Assert.That(first.FindStatus(1825,dancer.GameObjectId),Is.Null);Assert.That(dancer.FindStatus(1825,dancer.GameObjectId),Is.Not.Null);
        model.Advance(30);Act(model,"CLOSED_POSITION","changed",two);
        Assert.That(model.DancePartner,Is.EqualTo(two));Assert.That(model.ConfirmedGrants().Any(g=>g.Scope=="partner"&&g.Sequence=="devilment"),Is.False);
    }
    [Test] public void DevilmentWithoutAConfirmedBindingDoesNotBroadcastTheAbstractSourcePartner()
    {
        var model=Model();Act(model,"DEVILMENT","alone",source);
        transport.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(model.ConfirmedGrants().Any(g=>g.Scope=="partner"),Is.False);
        Assert.That(first.FindStatus(1825,dancer.GameObjectId),Is.Null);Assert.That(second.FindStatus(1825,dancer.GameObjectId),Is.Null);
    }
    [Test] public void FailedNativeClosedPositionCannotPublishAnActualPartner()
    {
        var model=Model(new FailedConfirmation(transport));
        Assert.That(model.Press("CLOSED_POSITION","failed",[one],true,true,[one]),Is.True);
        Assert.That(model.CompleteInput("failed"),Is.False);Assert.That(model.Faulted,Is.True);
        Assert.That(model.DancePartner,Is.Null);Assert.That(model.ConfirmedGrants(),Is.Empty);
        Assert.That(first.FindStatus(1824,dancer.GameObjectId),Is.Null);
    }
    [Test] public void LeavingPartnerRetiresBindingAndItsEffectsWithoutReplacingItsIdentity()
    {
        var model=Model();Act(model,"CLOSED_POSITION","closed",one);Act(model,"DEVILMENT","devilment",source);
        transport.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        first.Despawn();
        model.Advance(.1);transport.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(model.DancePartner,Is.Null);Assert.That(model.Resource("CLOSED_POSITION"),Is.Zero);
        Assert.That(model.Resource("DANCE_PARTNER"),Is.Zero);Assert.That(dancer.FindStatus(1823,dancer.GameObjectId),Is.Null);
        Assert.That(second.FindStatus(1825,dancer.GameObjectId),Is.Null);
    }
    [TestCase(1)]
    [TestCase(2)]
    public void StandardFinishCarriesSourceStepTierToOnlyItsActualPartner(int steps)
    {
        var model=Model();Act(model,"CLOSED_POSITION","closed",one);Act(model,"STANDARD_STEP","step",source);model.Advance(.5);
        foreach(var key in new[]{"EMBOITE","ENTRECHAT"}.Take(steps))Act(model,key,key,source);
        var boss=game.World.Children.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);boss.SetPosition(new Vector3(1,0,0));transport.TryBind(boss,out var enemy);
        var finish=steps==1?"SINGLE_STANDARD_FINISH":"DOUBLE_STANDARD_FINISH";
        Assert.That(model.Press(finish,"finish",[enemy!],deferNative:true),Is.True);
        Assert.That(model.CompleteInput("finish"),Is.True);model.Advance(2);
        var grants=model.ConfirmedGrants();var partner=grants.Single(g=>g.Scope=="partner"&&g.StatusId==2105);
        Assert.That(partner.Stacks,Is.EqualTo(steps));Assert.That(partner.Recipients,Is.EqualTo(new[]{one}));
        transport.SynchronizePartyEffects(source,grants,data.Action);
        Assert.That(dancer.FindStatus(1821,dancer.GameObjectId),Is.Not.Null);Assert.That(first.FindStatus(2105,dancer.GameObjectId)?.Stacks,Is.EqualTo(steps));
        Assert.That(second.FindStatus(2105,dancer.GameObjectId),Is.Null);
        Assert.That(model.ResolveBuff(2105,steps).GetProperty("info").GetProperty("damageFactor").GetDouble(),Is.EqualTo(steps==1?1.02:1.05));
    }
}
