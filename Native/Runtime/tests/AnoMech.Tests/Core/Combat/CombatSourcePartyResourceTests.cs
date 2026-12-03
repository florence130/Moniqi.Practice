using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatSourcePartyResourceTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge war=null!,receiver=null!;
    private CombatActorToken from=null!,to=null!;private CombatActorToken[] enemies=[];
    private SimPartyNpc member=null!;private readonly List<CombatJobConfirmedAction> actions=[];
    private readonly List<CombatResolutionResult> hits=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var caster=(SimPartyNpc)game.World.Party.Get(0)!;member=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=21;
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(caster,out var a);from=a!;transport.TryBind(member,out var b);to=b!;
        enemies=game.World.Children.OfType<SimEnemy>().Where(p=>p.SpawnConfig.IsHostile&&p.Targetable&&p.Health>0).Take(2)
            .Select(actor=>{transport.TryBind(actor,out var token);return token!;}).ToArray();
        engine=new();war=Create(21,from,"war");war.ActionConfirmed+=actions.Add;
    }
    private CombatJobModelBridge Create(uint job,CombatActorToken token,string id)
    {
        var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(job,out var preset);
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row?row with{Range=100,AttackType=row.AttackType is >=1 and <=6?row.AttackType:(byte)1}:null;
        var result=new CombatJobModelBridge(engine.Dispatch,transport,Metadata,hits.Add,id,CombatJobCatalog.Find(job)!.Key,token,preset!.Profile,preset.Action.Formula,new{procMode="Always"},data);
        result.SetFriendlyParty([from,to]);return result;
    }
    private CombatJobPartyResourceGrant Prepare(uint job,string action,string resource)
    {
        fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.ClassJob=(byte)job;receiver=Create(job,to,"receiver");
        Assert.That(receiver.Press(action,"buff",[to],true,true),Is.True);Assert.That(receiver.CompleteInput("buff"),Is.True);
        receiver.Advance(1);Assert.That(receiver.Faulted,Is.False,receiver.Failure);
        transport.SynchronizePartyEffects(to,receiver.ConfirmedGrants(),CombatJobNativeData.LoadEmbedded().Action);fake.Frame(0,game.World.Tick);
        return receiver.ConfirmedPartyResourceGrants().Single(g=>g.Resource==resource);
    }
    private CombatJobConfirmedAction Hit(string sequence="attack",bool aoe=false)
    {
        Assert.That(war.Press(aoe?"OVERPOWER":"HEAVY_SWING",sequence,aoe?enemies:[enemies[0]],false,true),Is.True);
        Assert.That(war.CompleteInput(sequence),Is.True);war.Advance(1);Assert.That(war.Faulted,Is.False,war.Failure);
        return actions.Last();
    }
    [TearDown]public void End(){war.Dispose();receiver?.Dispose();engine.Dispose();game.Dispose();actions.Clear();hits.Clear();}
    [Test]public void NativeConfirmedAoePublishesOneLogicalInputWithOriginalConfirmAndApplicationTimes()
    {
        Assert.That(enemies,Has.Length.EqualTo(2));var receipt=Hit(aoe:true);
        Assert.That(actions,Has.Count.EqualTo(1));Assert.That(receipt.Kind,Is.EqualTo("weaponskill"));Assert.That(receipt.CasterJob,Is.EqualTo(21));
        Assert.That(receipt.InputConfirmTime,Is.LessThan(receipt.ApplicationTime));Assert.That(receipt.ApplicationTime,Is.LessThanOrEqualTo(receipt.SourceClock));
        Assert.That(receipt.DirectDamage,Is.True);Assert.That(receipt.DirectHealing,Is.False);
        Assert.That(hits.Count(r=>r.State=="applied"&&r.ActionId==41),Is.EqualTo(2));Assert.That(receipt.GlobalSequence,Is.GreaterThan(0));
        war.CompleteInput("attack");war.Advance(1);Assert.That(actions,Has.Count.EqualTo(1));
    }
    [Test]public void ActualWarHitRollsOriginalMonkReactionOnceWithFrozenParticipants()
    {
        var grant=Prepare(20,"BROTHERHOOD","MEDITATIVE_BROTHERHOOD");war.Advance(1);var receipt=Hit();receiver.Advance(1);
        Assert.That(receiver.Resource("CHAKRA"),Is.EqualTo(5));
        Assert.That(receiver.ObservePartyAction(receipt,grant,receipt.InputConfirmTime,receipt.ApplicationTime),Is.True);
        Assert.That(receiver.Resource("CHAKRA"),Is.EqualTo(6));
        Assert.That(receiver.ObservePartyAction(receipt,grant,receipt.InputConfirmTime,receipt.ApplicationTime),Is.False);
        Assert.That(receiver.Resource("CHAKRA"),Is.EqualTo(6));
        Assert.Throws<InvalidOperationException>(()=>receiver.ObservePartyAction(receipt with{ActionId=999},grant,receipt.InputConfirmTime,receipt.ApplicationTime));
    }
    [Test]public void NativeCircleKeepsOtherParticipantsAfterOwnerScalarConsumptionAndRejectsSameMemberTwice()
    {
        var grant=Prepare(39,"ARCANE_CIRCLE","CIRCLE_OF_SACRIFICE");war.Advance(1);var receipt=Hit();receiver.Advance(1);
        Assert.That(receiver.ObservePartyAction(receipt,grant,receipt.InputConfirmTime,receipt.ApplicationTime),Is.True);
        Assert.That(receiver.Resource("IMMORTAL_SACRIFICE"),Is.EqualTo(1));
        war.Advance(2);var again=Hit("second");receiver.Advance(3);
        Assert.That(receiver.ObservePartyAction(again,grant,again.InputConfirmTime,again.ApplicationTime),Is.False);
        Assert.That(receiver.Resource("IMMORTAL_SACRIFICE"),Is.EqualTo(1));
        Assert.That(receiver.ConfirmedPartyResourceGrants().Single(g=>g.Resource=="CIRCLE_OF_SACRIFICE").Revision,Is.EqualTo(grant.Revision));
    }
    [Test]public void ActualNativeBuffMustConfirmBeforeItsResourceWindowCanBeObserved()
    {
        fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.ClassJob=20;receiver=Create(20,to,"receiver");
        Assert.That(receiver.Press("BROTHERHOOD","buff",[to],true,true),Is.True);receiver.Advance(1);
        Assert.That(receiver.ConfirmedPartyResourceGrants(),Is.Empty);
        Assert.That(receiver.CompleteInput("buff"),Is.True);Assert.That(receiver.ConfirmedPartyResourceGrants().Count,Is.EqualTo(1));
    }
    [Test]public void DancerEspritWindowStartsAtNativeFinishConfirmationAndRetainsExactPartner()
    {
        fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.ClassJob=38;receiver=Create(38,to,"receiver");
        Assert.That(receiver.Press("CLOSED_POSITION","partner",[from],true,true),Is.True);Assert.That(receiver.CompleteInput("partner"),Is.True);receiver.Advance(1);
        foreach(var button in new[]{"STANDARD_STEP","EMBOITE","STANDARD_STEP"})
        {
            var action=receiver.Actions().Single(a=>a.Key==button).ResolvedKey!;
            var offensive=action.Contains("FINISH",StringComparison.Ordinal);
            var sequence=button+receiver.Snapshot.GetProperty("time").GetDouble();
            Assert.That(receiver.Press(action,sequence,offensive?[enemies[0]]:[to],!offensive,true),Is.True);
            Assert.That(receiver.CompleteInput(sequence),Is.True);receiver.Advance(2);
        }
        var grant=receiver.ConfirmedPartyResourceGrants().Single(g=>g.Resource=="ESPRIT_PARTNER");
        var finish=hits.Single(r=>r.SourceEntityId==to.EntityId&&r.ActionId==16191&&r.State=="applied");
        Assert.That(grant.Recipients,Is.EqualTo(new[]{from}));Assert.That(grant.Start,Is.GreaterThan(5.5));
        Assert.That(finish.GlobalSequence,Is.GreaterThan(0));
        var early=new CombatJobConfirmedAction(Guid.NewGuid(),from,"early",31,"weaponskill",21,grant.Start-.2,grant.Start-.1,grant.Start,1,true,false);
        Assert.That(receiver.ObservePartyAction(early,grant,early.InputConfirmTime,early.ApplicationTime),Is.False);
        var before=receiver.Resource("ESPRIT_GAUGE");
        var actual=early with{ReceiptId=Guid.NewGuid(),InputSequence="actual",InputConfirmTime=grant.Start+.1,ApplicationTime=grant.Start+.2};
        Assert.That(receiver.ObservePartyAction(actual,grant,actual.InputConfirmTime,actual.ApplicationTime),Is.True);
        Assert.That(receiver.Resource("ESPRIT_GAUGE"),Is.EqualTo(before+10));
    }
}
