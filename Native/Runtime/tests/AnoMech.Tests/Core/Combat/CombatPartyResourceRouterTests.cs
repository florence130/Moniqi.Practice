using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatPartyResourceRouterTests
{
    private static readonly Guid World=Guid.NewGuid();
    private static CombatActorToken Actor(uint id,long generation=1)=>new(World,generation,Guid.NewGuid(),id,id);
    private readonly CombatActorToken receiver=Actor(1),caster=Actor(2),other=Actor(3);
    private CombatJobPartyResourceGrant Grant(string resource="CIRCLE_OF_SACRIFICE",long revision=1)=>
        new(receiver,"buff",resource,24405,revision,8,12,10,[caster,other]);
    private CombatJobConfirmedAction Action(double confirm=4,double application=4.5)=>
        new(Guid.NewGuid(),caster,"input",31,"weaponskill",21,confirm,application,5,37,true,false);
    [Test]public void DelayedDeliveryRetainsProducerTimeAndConvertsBothReceiverTimes()
    {
        var router=new CombatPartyResourceRouter();router.Observe(Grant(),100,[caster]);
        var action=Action();router.Enqueue(action,100);
        var routed=router.Drain(100.5,new Dictionary<CombatActorToken,double>{{receiver,10.5}}).Single();
        Assert.That(routed.InputConfirmTime,Is.EqualTo(9));Assert.That(routed.ApplicationTime,Is.EqualTo(9.5));
        Assert.That(routed.Action,Is.EqualTo(action));Assert.That(routed.Grant.Recipients,Is.EqualTo(new[]{caster}));
        router.Enqueue(action,110);Assert.That(router.Drain(110,new Dictionary<CombatActorToken,double>{{receiver,20}}),Is.Empty);
    }
    [Test]public void ConfirmAndHitStraddlingTheBoundaryRemainDistinctForSourcePolicy()
    {
        var router=new CombatPartyResourceRouter();router.Observe(Grant(),100,[caster]);
        router.Enqueue(Action(6.5,7.5),100);
        var routed=router.Drain(100,new Dictionary<CombatActorToken,double>{{receiver,10}}).Single();
        Assert.That(routed.InputConfirmTime,Is.EqualTo(11.5));Assert.That(routed.ApplicationTime,Is.EqualTo(12.5));
        Assert.That(routed.ApplicationTime,Is.GreaterThan(routed.Grant.End));
    }
    [Test]public void RecipientMovingIntoRangeAfterGrantCannotJoinTheFrozenWindow()
    {
        var router=new CombatPartyResourceRouter();var grant=Grant();router.Observe(grant,100,[caster]);
        router.Observe(grant with{SourceClock=11},101,[caster,other]);
        router.Enqueue(Action() with{Caster=other},100);
        Assert.That(router.Drain(101,new Dictionary<CombatActorToken,double>{{receiver,11}}),Is.Empty);
    }
    [Test]public void EarlierEligibleApplicationRemainsRoutableAfterTheWindowExpires()
    {
        var router=new CombatPartyResourceRouter();router.Observe(Grant(),100,[caster]);router.Enqueue(Action(),100);
        Assert.That(router.Drain(105,new Dictionary<CombatActorToken,double>{{receiver,15}}).Single().ApplicationTime,Is.EqualTo(9.5));
    }
    [Test]public void RecycledEntityWithAnotherActorInstanceCannotInheritParticipation()
    {
        var router=new CombatPartyResourceRouter();router.Observe(Grant(),100,[caster]);
        router.Enqueue(Action() with{Caster=Actor(caster.EntityId)},100);
        Assert.That(router.Drain(100,new Dictionary<CombatActorToken,double>{{receiver,10}}),Is.Empty);
    }
    [Test]public void ChangedReceiptOrGrantIdentityIsRejected()
    {
        var router=new CombatPartyResourceRouter();var grant=Grant();router.Observe(grant,100,[caster]);
        Assert.Throws<InvalidOperationException>(()=>router.Observe(grant with{End=13},100,[caster]));
        var action=Action();router.Enqueue(action,100);
        Assert.Throws<InvalidOperationException>(()=>router.Enqueue(action with{ActionId=32},100));
    }
    [Test]public void TechnicalEligibilityPrecedesPartnerWhileBothOriginalWindowsRemainAvailable()
    {
        var router=new CombatPartyResourceRouter();router.Observe(Grant("ESPRIT_PARTNER",1),100,[caster]);
        router.Observe(Grant("ESPRIT_TECHNICAL",2),100,[caster]);router.Enqueue(Action(),100);
        var routed=router.Drain(100,new Dictionary<CombatActorToken,double>{{receiver,10}});
        Assert.That(routed.Select(r=>r.Grant.Resource),Is.EqualTo(new[]{"ESPRIT_TECHNICAL","ESPRIT_PARTNER"}));
    }
}
