using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class CombatShieldLedgerTests
{
    private readonly Guid world=Guid.NewGuid();
    private CombatShieldLedger ledger=null!;
    private CombatShieldActor actor;
    private CombatShieldKey key;
    [SetUp] public void Setup(){ledger=new();ledger.Reset(world,1);actor=new(world,1,Guid.NewGuid(),1);key=new(actor,Guid.NewGuid(),297);}
    private void Add(CombatShieldKey k,uint hp=100,double at=0,double expiry=10)=>Assert.That(ledger.Register(k,hp,at,expiry,CombatShieldReplacement.RejectExisting,"explicit synthetic HP fixture"),Is.True);
    private CombatShieldPreview Quote(CombatShieldActor target,uint damage,params CombatShieldKey[] keys)
    {var quote=ledger.Preview(target,damage,0,new(true,keys,"fixture complete census"),keys,"fixture supplied order",out var reason);Assert.That(quote,Is.Not.Null,reason);return quote!;}
    [Test] public void AbsoluteHpOrderedSourcesConsumeOnceWithoutPercentageInference()
    {
        var other=key with{SourceInstanceId=Guid.NewGuid()};Add(key,100);Add(other,200);
        var preview=Quote(actor,250,key,other);Assert.That(preview.Absorbed,Is.EqualTo(250));Assert.That(ledger.Snapshot(actor).Sum(s=>s.RemainingHp),Is.EqualTo(300));
        var id=Guid.NewGuid();var result=ledger.Consume(id,preview);Assert.That(result.State,Is.EqualTo("consumed"));Assert.That(result.RemainingDamage,Is.Zero);
        Assert.That(ledger.Snapshot(actor).Single().Key,Is.EqualTo(other));Assert.That(ledger.Snapshot(actor).Single().RemainingHp,Is.EqualTo(50));
        Assert.That(ledger.Consume(id,preview),Is.EqualTo(result));Assert.That(ledger.Consume(Guid.NewGuid(),preview).State,Is.EqualTo("rejected"));
    }
    [Test]
    public void EmptyReconciliationKeepsUncertainExecutionsRetired()
    {
        Add(key);
        var quote = Quote(actor, 25, key);
        var execution = Guid.NewGuid();
        ledger.Consume(execution, quote);
        ledger.MarkUncertain(execution, quote);
        Assert.That(ledger.RecoverEmpty(actor), Is.False);
        Assert.That(ledger.Dispel(key), Is.True);
        Assert.That(ledger.RecoverEmpty(actor), Is.True);
        Assert.That(ledger.Consume(execution, quote).State, Is.EqualTo("uncertain"));
        Add(key);
        Assert.That(ledger.Consume(Guid.NewGuid(), Quote(actor, 25, key)).Absorbed, Is.EqualTo(25));
    }

    [Test] public void ActorRevisionsAllowIndependentPreflightQuotesInOneBatch()
    {
        var second=actor with{InstanceId=Guid.NewGuid(),EntityId=2};var other=key with{Target=second};Add(key);Add(other);
        var firstQuote=Quote(actor,150,key);var secondQuote=Quote(second,80,other);var execution=Guid.NewGuid();
        Assert.That(ledger.Consume(execution,firstQuote).RemainingDamage,Is.EqualTo(50));Assert.That(ledger.IsCurrent(secondQuote),Is.True);
        Assert.That(ledger.Consume(execution,secondQuote).Absorbed,Is.EqualTo(80));
    }
    [Test] public void UnregisteredUnknownOrAmbiguousOrderRejectsEvenWhenSomeShieldIsKnown()
    {
        Add(key);var foreign=key with{SourceInstanceId=Guid.NewGuid()};
        Assert.That(ledger.Preview(actor,10,0,new(false,new[]{key},"unknown"),new[]{key},"order",out _),Is.Null);
        Assert.That(ledger.Preview(actor,10,0,new(true,new[]{key,foreign},"native extra"),new[]{key},"order",out _),Is.Null);
        Assert.That(ledger.Preview(actor,10,0,new(true,new[]{key},"known"),Array.Empty<CombatShieldKey>(),"order",out _),Is.Null);
    }
    [Test] public void ExplicitReplacementDispelExpiryAndWorldResetInvalidateQuotes()
    {
        Add(key);var old=Quote(actor,10,key);
        Assert.That(ledger.Register(key,300,0,10,CombatShieldReplacement.RejectExisting,"reject duplicate"),Is.False);
        Assert.That(ledger.Register(key,300,0,10,CombatShieldReplacement.ReplaceSameKey,"explicit replace"),Is.True);
        Assert.That(ledger.IsCurrent(old),Is.False);var replaced=Quote(actor,10,key);Assert.That(ledger.Dispel(key),Is.True);Assert.That(ledger.IsCurrent(replaced),Is.False);
        Add(key);var expiring=Quote(actor,10,key);ledger.Expire(10);Assert.That(ledger.IsCurrent(expiring),Is.False);Assert.That(ledger.Snapshot(actor),Is.Empty);
        ledger.Reset(world,1);Add(key);var previousRun=Quote(actor,10,key);ledger.Reset(world,1);Add(key);Assert.That(ledger.IsCurrent(previousRun),Is.False);
        ledger.Reset(Guid.NewGuid(),2);Assert.That(ledger.Register(key,100,0,10,CombatShieldReplacement.ReplaceSameKey,"old ownership"),Is.False);
    }
    [Test] public void UncertainAfterConsumptionBlocksNewExecutionsAndRegistrationsUntilReset()
    {
        Add(key);var quote=Quote(actor,10,key);var id=Guid.NewGuid();ledger.Consume(id,quote);
        Assert.That(ledger.MarkUncertain(id,quote).State,Is.EqualTo("uncertain"));Assert.That(ledger.Consume(id,quote).State,Is.EqualTo("uncertain"));
        Assert.That(ledger.Preview(actor,10,0,new(true,new[]{key},"known"),new[]{key},"order",out _),Is.Null);
        Assert.That(ledger.Register(key,90,0,10,CombatShieldReplacement.ReplaceSameKey,"cannot casually reconcile"),Is.False);
        ledger.Reset(world,2);var fresh=key with{Target=actor with{Generation=2}};Add(fresh);
    }
    [TestCase(false)] [TestCase(true)]
    public void StaleUnconsumedPreviewStillBlocksCurrentActorAfterUnknownNativeOutcome(bool replace)
    {
        Add(key);var stale=Quote(actor,10,key);
        if(replace)Assert.That(ledger.Register(key,200,0,10,CombatShieldReplacement.ReplaceSameKey,"explicit replacement"),Is.True);
        else ledger.Consume(Guid.NewGuid(),Quote(actor,20,key));
        Assert.That(ledger.IsCurrent(stale),Is.False);
        Assert.That(ledger.MarkUncertain(Guid.NewGuid(),stale).State,Is.EqualTo("uncertain"));
        Assert.That(ledger.Preview(actor,10,0,new(true,new[]{key},"complete"),new[]{key},"order",out _),Is.Null);
        Assert.That(ledger.Register(key,100,0,10,CombatShieldReplacement.ReplaceSameKey,"new ID cannot reconcile"),Is.False);
    }
    [Test] public void OldRunAndForeignOwnerCannotPoisonCurrentActorEvenWithIdenticalIdentity()
    {
        Add(key);var old=Quote(actor,10,key);ledger.Reset(world,1);Add(key);
        Assert.That(ledger.MarkUncertain(Guid.NewGuid(),old).State,Is.EqualTo("rejected"));
        Assert.That(Quote(actor,10,key),Is.Not.Null);
        var other=new CombatShieldLedger();other.Reset(world,1);
        other.Register(key,100,0,10,CombatShieldReplacement.RejectExisting,"fixture");
        var foreign=other.Preview(actor,10,0,new(true,new[]{key},"complete"),new[]{key},"order",out _)!;
        Assert.That(ledger.MarkUncertain(Guid.NewGuid(),foreign).State,Is.EqualTo("rejected"));
        Assert.That(Quote(actor,10,key),Is.Not.Null);
    }
    [Test] public void InvalidAmountsTimingCapacityAndEmptyKnownContextAreExplicit()
    {
        ledger=new(1,1);ledger.Reset(world,1);
        Assert.That(ledger.Register(key,0,0,10,CombatShieldReplacement.RejectExisting,"zero"),Is.False);
        Assert.That(ledger.Register(key,1,0,double.NaN,CombatShieldReplacement.RejectExisting,"nan"),Is.False);
        Add(key);Assert.That(ledger.Register(key with{StatusId=298},1,0,10,CombatShieldReplacement.RejectExisting,"capacity"),Is.False);
        var q=Quote(actor,10,key);ledger.Consume(Guid.NewGuid(),q);var next=Quote(actor,10,key);
        Assert.That(ledger.Consume(Guid.NewGuid(),next).State,Is.EqualTo("rejected"));
        ledger.Reset(world,2);var empty=actor with{Generation=2};Assert.That(Quote(empty,50).RemainingDamage,Is.EqualTo(50));
        ledger.Expire(2);Assert.Throws<ArgumentOutOfRangeException>(()=>ledger.Expire(1));
    }
    [Test] public void ApplicationTimeAndOrderSurviveConsumptionAndRefresh()
    {
        var later=key with{SourceInstanceId=Guid.NewGuid()};Add(key,100,1,11);Add(later,200,2,12);
        var rows=ledger.Snapshot(actor);
        Assert.That(rows.Select(row=>row.Key),Is.EqualTo(new[]{key,later}));
        Assert.That(rows.Select(row=>row.AppliedAt),Is.EqualTo(new[]{1d,2d}));
        Assert.That(rows[0].ApplicationOrder,Is.LessThan(rows[1].ApplicationOrder));
        var quote=ledger.Preview(actor,150,3,new(true,new[]{key,later},"fixture complete census"),new[]{key,later},"fixture supplied order",out var reason);
        Assert.That(quote,Is.Not.Null,reason);ledger.Consume(Guid.NewGuid(),quote!);
        var remaining=ledger.Snapshot(actor).Single();
        Assert.That(remaining.Key,Is.EqualTo(later));Assert.That(remaining.AppliedAt,Is.EqualTo(2));
        Assert.That(ledger.Register(later,200,4,15,CombatShieldReplacement.ReplaceSameKey,"refresh"),Is.True);
        var refreshed=ledger.Snapshot(actor).Single();
        Assert.That(refreshed.AppliedAt,Is.EqualTo(4));
        Assert.That(refreshed.ApplicationOrder,Is.GreaterThan(rows[1].ApplicationOrder));
    }
}
