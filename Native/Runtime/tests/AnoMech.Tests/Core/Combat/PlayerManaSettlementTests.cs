using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class PlayerManaSettlementTests
{
    private static CombatActorToken Source() => new(Guid.NewGuid(), 4, Guid.NewGuid(), 123, 123);

    [Test]
    public void FrozenContextualCostIsCommittedOnlyOnceForTheNativeSequence()
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(12, 1000, 400, 9000, 10000, out _)!;
        var writes = 0;
        PlayerManaWriteResult Write(PlayerManaQuote q)
        {
            writes++;
            Assert.That((q.Source, q.SourceSequence, q.BaselineCost, q.Cost, q.Mana), Is.EqualTo((source, (ushort)12, 1000u, 400u, 9000u)));
            return new(true, true, "Native compare/spend and readback confirmed.");
        }
        var result = ledger.Commit(quote, new(source, 9000, 10000, true), Write);
        Assert.That((result.State, result.WriteStarted, result.After), Is.EqualTo(("applied", true, (uint?)8600)));
        Assert.That(ledger.Prepare(12, 1000, 400, 9000, 10000, out _), Is.SameAs(quote));
        Assert.That(ledger.Commit(quote, new(source, 8600, 10000, true), Write), Is.SameAs(result));
        Assert.That(writes, Is.EqualTo(1));
        Assert.That(ledger.Prepare(12, 1000, 0, 9000, 10000, out _), Is.Null);
    }

    [TestCase("world")]
    [TestCase("generation")]
    [TestCase("instance")]
    [TestCase("entity")]
    [TestCase("object")]
    [TestCase("mana")]
    [TestCase("max")]
    [TestCase("ready")]
    public void StaleOrUnknownObservationRefusesBeforeAnyWrite(string changed)
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 400, 400, 9000, 10000, out _)!;
        var current = new PlayerManaSnapshot(source, 9000, 10000, true);
        current = changed switch
        {
            "world" => current with { Source = source with { WorldId = Guid.NewGuid() } },
            "generation" => current with { Source = source with { Generation = 5 } },
            "instance" => current with { Source = source with { InstanceId = Guid.NewGuid() } },
            "entity" => current with { Source = source with { EntityId = 124 } },
            "object" => current with { Source = source with { GameObjectId = 124 } },
            "mana" => current with { Mana = 300 },
            "max" => current with { MaxMana = 11000 },
            _ => current with { Ready = false }
        };
        var result = ledger.Commit(quote, current, _ => throw new AssertionException("Writer must not run."));
        Assert.That((result.State, result.WriteStarted), Is.EqualTo(("rejected", false)));
        Assert.That(ledger.Commit(quote, new(source, 9000, 10000, true), _ => throw new AssertionException("Refused sequence cannot be retried.")), Is.SameAs(result));
    }

    [Test]
    public void ZeroCostNeverCallsTheNativeWriter()
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 1000, 0, 10000, 10000, out _)!;
        var result = ledger.Commit(quote, new(source, 10000, 10000, true), _ => throw new AssertionException("Free cost must not write."));
        Assert.That((result.State, result.WriteStarted, result.After, quote.BaselineCost), Is.EqualTo(("applied", false, (uint?)10000, 1000u)));
    }

    [TestCase(9500u, 9100u)]
    [TestCase(8000u, 7600u)]
    public void ManaChangesDuringTheCastArePreservedAndDebitUsesTheCurrentBalance(uint currentMana, uint expected)
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 400, 400, 9000, 10000, out _)!;
        var writes = 0;
        var result = ledger.Commit(quote, new(source, currentMana, 10000, true, 400), debit =>
        {
            writes++;
            Assert.That((debit.Mana, debit.Cost), Is.EqualTo((currentMana, 400u)));
            return new(true, true, "Current balance spent.");
        });
        Assert.That((result.State, result.Before, result.After), Is.EqualTo(("applied", currentMana, (uint?)expected)));
        Assert.That(ledger.Commit(quote, new(source, expected + 200, 10000, true, 400), _ => throw new AssertionException("Duplicate debit.")), Is.SameAs(result));
        Assert.That(writes, Is.EqualTo(1));
    }

    [TestCase(0u, 1000u)]
    [TestCase(1000u, 0u)]
    public void CostIsRecheckedAtResolutionBeforeTheModifierIsConsumed(uint acceptedCost, uint resolvedCost)
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 1000, acceptedCost, 9000, 10000, out _)!;
        var writes = 0;
        var result = ledger.Commit(quote, new(source, 9200, 10000, true, resolvedCost), debit =>
        {
            writes++;
            Assert.That((debit.Cost, debit.Mana), Is.EqualTo((resolvedCost, 9200u)));
            return new(true, true, "Resolution quote confirmed.");
        });
        Assert.That((result.State, result.Cost, result.After, writes), Is.EqualTo(("applied", resolvedCost, (uint?)(9200 - resolvedCost), resolvedCost == 0 ? 0 : 1)));
    }

    [TestCase(200u, 1000u)]
    [TestCase(9000u, 1001u)]
    [TestCase(10001u, 400u)]
    public void UnaffordableOrInvalidResolutionCannotWrite(uint mana, uint cost)
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 1000, 0, 9000, 10000, out _)!;
        Assert.That(ledger.Commit(quote, new(source, mana, 10000, true, cost), _ => throw new AssertionException("Invalid balance/cost." )).State, Is.EqualTo("rejected"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StartedUncertaintyAndCallbackExceptionNeverRetryOrSpendFurther(bool throws)
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 400, 400, 9000, 10000, out _)!;
        var next = ledger.Prepare(2, 400, 400, 9000, 10000, out _)!;
        var calls = 0;
        var result = ledger.Commit(quote, new(source, 9000, 10000, true), _ =>
        {
            calls++;
            if (throws) throw new InvalidOperationException();
            return new(true, false, "Native result did not confirm.");
        });
        Assert.That((result.State, result.WriteStarted, result.After), Is.EqualTo(("uncertain", true, (uint?)null)));
        Assert.That(ledger.Commit(quote, new(source, 9000, 10000, true), _ => throw new AssertionException("Must not retry.")), Is.SameAs(result));
        Assert.That(ledger.Commit(next, new(source, 9000, 10000, true), _ => throw new AssertionException("Must not continue.")).State, Is.EqualTo("rejected"));
        Assert.That(ledger.Prepare(3, 0, 0, 9000, 10000, out _), Is.Null);
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void NativePrewriteRefusalDoesNotPoisonAnotherSequence()
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 400, 400, 9000, 10000, out _)!;
        var result = ledger.Commit(quote, new(source, 9000, 10000, true), _ => new(false, false, "Owner changed before native write."));
        Assert.That((result.State, result.WriteStarted), Is.EqualTo(("rejected", false)));
        Assert.That(ledger.Prepare(2, 400, 400, 9000, 10000, out _), Is.Not.Null);
    }

    [Test]
    public void QuoteFromAnotherOwnerIsRejectedEvenWithIdenticalNativeIdentity()
    {
        var source = Source(); var first = new PlayerManaSettlement(source); var nextRun = new PlayerManaSettlement(source);
        var quote = first.Prepare(1, 400, 400, 9000, 10000, out _)!;
        Assert.That(nextRun.Commit(quote, new(source, 9000, 10000, true), _ => throw new AssertionException("Foreign quote must not write.")).State, Is.EqualTo("rejected"));
    }

    [Test]
    public void ReentrantNativeCallbackCannotRepeatTheDebit()
    {
        var source = Source(); var ledger = new PlayerManaSettlement(source);
        var quote = ledger.Prepare(1, 400, 400, 9000, 10000, out _)!;
        var current = new PlayerManaSnapshot(source, 9000, 10000, true);
        var calls = 0;
        var result = ledger.Commit(quote, current, submitted =>
        {
            calls++;
            Assert.That(ledger.Commit(quote, current, _ => throw new AssertionException("Reentrant duplicate." )).State, Is.EqualTo("uncertain"));
            Assert.That(ledger.Prepare(2, 400, 400, 9000, 10000, out _), Is.Null);
            return new(true, true, "Confirmed.");
        });
        Assert.That(result.State, Is.EqualTo("applied"));
        Assert.That(calls, Is.EqualTo(1));
    }

    [TestCase(0, 400u, 400u, 9000u, 10000u)]
    [TestCase(1, 400u, 400u, 300u, 10000u)]
    [TestCase(1, 400u, 400u, 11000u, 10000u)]
    [TestCase(1, 11000u, 400u, 9000u, 10000u)]
    [TestCase(1, 0u, 0u, 0u, 0u)]
    public void InvalidCostsOrObservationsCannotProduceAQuote(int sequence, uint baseline, uint contextual, uint mana, uint maximum)
    {
        Assert.That(new PlayerManaSettlement(Source()).Prepare((ushort)sequence, baseline, contextual, mana, maximum, out _), Is.Null);
    }
}
