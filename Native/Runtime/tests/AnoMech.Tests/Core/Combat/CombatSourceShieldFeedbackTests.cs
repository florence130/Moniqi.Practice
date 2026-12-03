using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatSourceShieldFeedbackTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc sage=null!,first=null!,second=null!;
    private CombatActorToken source=null!,one=null!,two=null!,enemy=null!;
    private readonly List<CombatResolutionResult> applied=[];
    private readonly List<CombatConfirmedShieldBreak> breaks=[];
    [SetUp] public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        sage=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(p=>p.ClassJob==28);
        first=(SimPartyNpc)game.World.Party.Get(0)!;second=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(sage.Proxy!.Slot)!.ClassJob=40;
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(sage,out var a);source=a!;transport.TryBind(first,out var b);one=b!;transport.TryBind(second,out var c);two=c!;
        var boss=game.World.Children.OfType<SimEnemy>().First(p=>p.SpawnConfig.IsHostile&&p.Targetable);
        fake.BattleCharas.ActorAt(boss.Proxy!.Slot)!.MaxHealth=fake.BattleCharas.ActorAt(boss.Proxy.Slot)!.Health=10000000;
        transport.TryBind(boss,out var d);enemy=d!;
        engine=new();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(40,out var preset);
        CombatJobActionMetadata? Metadata(uint id)=>data.Action(id) is{} row?row with{Range=100,AttackType=row.AttackType is >=1 and <=6?row.AttackType:(byte)1}:null;
        model=new(engine.Dispatch,transport,Metadata,applied.Add,"sage","SGE",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"});
        model.SetFriendlyParty([source,one,two]);
        transport.ShieldBroken+=receipt=>{breaks.Add(receipt);model.ObserveShieldBroken(receipt);};
        for(var i=0;i<3;i++){Assert.That(model.Press("TOXIKON_II","spend"+i,[enemy]),Is.True);model.Advance(3);}
        Assert.That(model.Resource("ADDERSTING"),Is.Zero);
    }
    [TearDown] public void End(){model.Dispose();engine.Dispose();game.Dispose();applied.Clear();breaks.Clear();}
    private uint Shield(string sequence,CombatActorToken recipient,bool group=false)
    {
        Assert.That(model.Press("EUKRASIA","euk"+sequence,[source],true,true),Is.True);model.CompleteInput("euk"+sequence);model.Advance(1.1);
        var targets=group?new[]{source,one,two}:new[]{recipient};var action=group?"EUKRASIAN_PROGNOSIS":"EUKRASIAN_DIAGNOSIS";
        Assert.That(model.Press(action,sequence,targets,true,true,targets),Is.True);model.CompleteInput(sequence);model.Advance(2);
        Assert.That(model.Faulted,Is.False,model.Failure);
        return applied.Last(r=>r.State=="applied"&&r.ActionId==(group?24292u:24291u)&&r.TargetEntityId==recipient.EntityId).ShieldRemaining;
    }
    private (CombatResolutionService Service,CombatResolutionRequest Request) Hit(CombatActorToken target,uint shield,bool partial=false)
    {
        var fixture=IncomingDamageCalculatorTests.Fixture(target.EntityId,target.GameObjectId);
        var input=fixture with{Base=fixture.Base! with{AmountBeforeTargetDefense=partial?shield*3:shield*8+1000},ShieldAmount=shield,ShieldSource="Actual source-produced registered native healer shield"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,target,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming presentation"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        return (new(new CombatActionCatalog([]),transport),request);
    }
    [Test] public void TwoNativeDiagnosisInstancesEachGrantOnceOnlyAfterConfirmedFullConsumption()
    {
        var firstShield=Shield("first",one);var secondShield=Shield("second",two);
        var partial=Hit(one,firstShield,true);var part=partial.Service.Resolve(partial.Request);
        Assert.That(part.State,Is.EqualTo("applied"),part.Reason);Assert.That(part.ShieldRemaining,Is.GreaterThan(0));
        Assert.That(model.Resource("ADDERSTING"),Is.Zero);Assert.That(breaks,Is.Empty);
        var firstHit=Hit(one,part.ShieldRemaining);var result=firstHit.Service.Resolve(firstHit.Request);
        Assert.That(result.State,Is.EqualTo("applied"),result.Reason);Assert.That(model.Resource("ADDERSTING"),Is.EqualTo(1));
        Assert.That(model.Resource("EUKRASIAN_DIAGNOSIS"),Is.EqualTo(1),"The other native recipient remains shielded");
        firstHit.Service.Resolve(firstHit.Request);model.ObserveShieldBroken(breaks[0]);Assert.That(model.Resource("ADDERSTING"),Is.EqualTo(1));
        var otherHit=Hit(two,secondShield);var other=otherHit.Service.Resolve(otherHit.Request);
        Assert.That(other.State,Is.EqualTo("applied"),other.Reason);Assert.That(model.Resource("ADDERSTING"),Is.EqualTo(2));
        Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(2));Assert.That(breaks.Select(r=>r.OriginalBarrierExecution).Distinct().Count(),Is.EqualTo(2));
    }
    [Test] public void NativePrognosisOnlyGrantsAdderstingForTheCasterShield()
    {
        var size=Shield("group",one,true);
        var friendHit=Hit(one,size);var friend=friendHit.Service.Resolve(friendHit.Request);
        Assert.That(friend.State,Is.EqualTo("applied"),friend.Reason);Assert.That(model.Resource("ADDERSTING"),Is.Zero);
        var selfSize=applied.Last(r=>r.State=="applied"&&r.ActionId==24292&&r.TargetEntityId==source.EntityId).ShieldRemaining;
        var selfHit=Hit(source,selfSize);var self=selfHit.Service.Resolve(selfHit.Request);
        Assert.That(self.State,Is.EqualTo("applied"),self.Reason);Assert.That(model.Resource("ADDERSTING"),Is.EqualTo(1));
        Assert.That(model.ConfirmedShieldBreaks,Is.EqualTo(2));Assert.That(model.ShieldResourceCallbacks,Is.EqualTo(1));
    }
}
