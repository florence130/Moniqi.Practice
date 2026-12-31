#nullable enable
using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed class CombatPartnerBinding(CombatActorToken owner, Func<CombatActorToken, bool> present)
{
    private sealed record Selection(CombatActorToken? Target);
    private sealed record Input(long Revision, CombatActorToken? Partner);
    private readonly Dictionary<string, Selection> confirmations = [];
    private readonly Dictionary<string, Input> inputs = [];
    public CombatActorToken? Partner
    {
        get; private set;
    }
    public long Revision
    {
        get; private set;
    }

    private bool Owned(CombatActorToken token) => token.WorldId == owner.WorldId && token.Generation == owner.Generation && token != owner;
    private static void Sequence(string sequence)
    {
        if (string.IsNullOrWhiteSpace(sequence) || sequence.Length > 128)
            throw new ArgumentException("Invalid partner input identity.");
    }
    public void ConfirmSelection(string sequence, CombatActorToken? target)
    {
        Sequence(sequence);
        if (confirmations.TryGetValue(sequence, out var prior))
        {
            if (prior.Target != target)
                throw new InvalidOperationException("A confirmed partner input changed its target.");
            return;
        }
        if (confirmations.Count >= 4096)
            throw new InvalidOperationException("Partner confirmation capacity reached.");
        if (target != null && (!Owned(target) || !present(target)))
            throw new InvalidOperationException("The confirmed partner is not an owned party actor.");
        confirmations.Add(sequence, new(target));
        if (Partner == target)
            return;
        Partner = target;
        Revision++;
    }
    public bool ValidatePresence()
    {
        if (Partner == null || present(Partner))
            return false;
        Partner = null;
        Revision++;
        return true;
    }
    public void CaptureInput(string sequence)
    {
        Sequence(sequence);
        ValidatePresence();
        if (inputs.ContainsKey(sequence))
            return;
        if (inputs.Count >= 4096)
            throw new InvalidOperationException("Partner input capacity reached.");
        inputs.Add(sequence, new(Revision, Partner));
    }
    internal void DiscardInput(string sequence) => inputs.Remove(sequence);

    public CombatActorToken? RecipientFor(string sequence)
    {
        ValidatePresence();
        return inputs.TryGetValue(sequence, out var input) && input.Revision == Revision ? input.Partner : null;
    }
}
