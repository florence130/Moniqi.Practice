#nullable enable
using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed record PlayerManaSnapshot(CombatActorToken Source, uint Mana, uint MaxMana, bool Ready, uint? ContextualCost = null);
public sealed record PlayerManaWriteResult(bool WriteStarted, bool Confirmed, string Reason);
public sealed record PlayerManaResult(string State, string Reason, bool WriteStarted, uint Before, uint? After,
    uint Cost, ushort SourceSequence);

public sealed class PlayerManaQuote
{
    internal PlayerManaQuote(object owner, CombatActorToken source, ushort sequence, uint baselineCost,
        uint contextualCost, uint mana, uint maxMana)
    { Owner = owner; Source = source; SourceSequence = sequence; BaselineCost = baselineCost; Cost = contextualCost; Mana = mana; MaxMana = maxMana; }
    internal object Owner { get; }
    public CombatActorToken Source { get; }
    public ushort SourceSequence { get; }
    public uint BaselineCost { get; }
    public uint Cost { get; }
    public uint Mana { get; }
    public uint MaxMana { get; }
}

public sealed class PlayerManaSettlement
{
    private readonly object owner = new();
    private readonly CombatActorToken source;
    private readonly Dictionary<ushort, PlayerManaQuote> quotes = [];
    private readonly Dictionary<ushort, PlayerManaResult> results = [];
    private bool uncertain;
    private bool writing;
    public const int Capacity = 16384;

    public PlayerManaSettlement(CombatActorToken source)
    {
        if (source.WorldId == Guid.Empty || source.InstanceId == Guid.Empty || source.Generation < 0 ||
            source.EntityId is 0 or 0xE0000000 || source.GameObjectId is 0 or 0xE0000000)
            throw new ArgumentException("A complete owned player identity is required.", nameof(source));
        this.source = source;
    }

    public PlayerManaQuote? Prepare(ushort sequence, uint baselineCost, uint contextualCost, uint mana, uint maxMana, out string reason)
    {
        reason = "Mana cost or owned sequence is invalid.";
        if (uncertain || writing) { reason = "A mana write is pending or uncertain; no additional quote is admitted."; return null; }
        if (sequence == 0 || maxMana == 0 || mana > maxMana || baselineCost > maxMana || contextualCost > mana) return null;
        if (quotes.TryGetValue(sequence, out var existing))
        {
            if (existing.BaselineCost != baselineCost || existing.Cost != contextualCost || existing.Mana != mana || existing.MaxMana != maxMana)
            { reason = "The source sequence already has a different frozen mana quote."; return null; }
            reason = "The retained quote is reused without creating another debit.";
            return existing;
        }
        if (quotes.Count >= Capacity) { reason = "The mana sequence ledger is full; no retained sequence is evicted."; return null; }
        var quote = new PlayerManaQuote(owner, source, sequence, baselineCost, contextualCost, mana, maxMana);
        quotes.Add(sequence, quote);
        reason = "Native baseline and contextual costs are frozen before status handlers run.";
        return quote;
    }

    public PlayerManaResult Commit(PlayerManaQuote quote, PlayerManaSnapshot current, Func<PlayerManaQuote, PlayerManaWriteResult> writer)
    {
        PlayerManaResult Refuse(string reason) => new("rejected", reason, false, quote.Mana, null, quote.Cost, quote.SourceSequence);
        if (!ReferenceEquals(quote.Owner, owner) || quote.Source != source ||
            !quotes.TryGetValue(quote.SourceSequence, out var retained) || !ReferenceEquals(retained, quote))
            return Refuse("The quote belongs to another world, source or settlement owner.");
        if (results.TryGetValue(quote.SourceSequence, out var prior)) return prior;
        PlayerManaResult Finish(PlayerManaResult result) { results[quote.SourceSequence] = result; return result; }
        if (uncertain || writing) return Finish(Refuse("An earlier native mana write is pending or uncertain."));
        var cost = current.ContextualCost ?? quote.Cost;
        if (!current.Ready || current.Source != source || current.MaxMana != quote.MaxMana || current.Mana > current.MaxMana ||
            cost > quote.BaselineCost || current.Mana < cost)
            return Finish(Refuse("Owner readiness, identity, maximum MP or available resolution-time MP/cost is invalid."));
        var debit = new PlayerManaQuote(owner, source, quote.SourceSequence, quote.BaselineCost, cost, current.Mana, current.MaxMana);
        if (cost == 0)
            return Finish(new("applied", "The contextual cost is zero; no native mana write was issued.", false,
                debit.Mana, debit.Mana, 0, quote.SourceSequence));
        PlayerManaWriteResult attempt;
        results.Add(quote.SourceSequence, new("uncertain", "The native write is in progress; a reentrant call cannot repeat it.",
            true, debit.Mana, null, cost, quote.SourceSequence));
        writing = true;
        try { attempt = writer(debit); }
        catch (Exception error)
        {
            uncertain = true;
            return Finish(new("uncertain", "The write callback threw; no retry is permitted: " + error.GetType().Name,
                true, debit.Mana, null, cost, quote.SourceSequence));
        }
        finally { writing = false; }
        if (!attempt.WriteStarted && !attempt.Confirmed)
            return Finish(Refuse(attempt.Reason));
        if (!attempt.WriteStarted || !attempt.Confirmed)
        {
            uncertain = true;
            return Finish(new("uncertain", attempt.Reason, true, debit.Mana, null, cost, quote.SourceSequence));
        }
        return Finish(new("applied", attempt.Reason, true, debit.Mana, debit.Mana - cost, cost, quote.SourceSequence));
    }
}
