#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private OwnedWorldCombatTransport? incomingFeedbackTransport;
    private readonly Queue<(CombatConfirmedIncomingDamage Receipt,bool SelectedPlayerQueued)> incomingFeedbackQueue = [];
    private readonly Queue<CombatConfirmedIncomingDamage> selectedIncomingFeedbackQueue = [];
    private readonly List<CombatJobModelBridge> feedbackOwners = new(8);
    private string? incomingFeedbackFailure;
    private int incomingFeedbackObserved, incomingFeedbackIgnored;
    private object IncomingFeedbackSnapshot => new { Pending = incomingFeedbackQueue.Count, SelectedPlayerPending = selectedIncomingFeedbackQueue.Count,
        Observed = incomingFeedbackObserved, Ignored = incomingFeedbackIgnored, Failure = incomingFeedbackFailure };

    private void ConfigureIncomingFeedback(OwnedWorldCombatTransport? next)
    {
        if (ReferenceEquals(incomingFeedbackTransport, next)) return;
        if (incomingFeedbackTransport != null)
        {
            incomingFeedbackTransport.IncomingDamageConfirmed -= QueueIncomingFeedback;
            game.World.EnemyDamageConfirmed -= ObserveEncounterDamage;
        }
        incomingFeedbackTransport = next;
        incomingFeedbackQueue.Clear();
        selectedIncomingFeedbackQueue.Clear();
        incomingFeedbackFailure = null;
        incomingFeedbackObserved = incomingFeedbackIgnored = 0;
        incomingModelWorldTimes.Clear();
        if (next != null)
        {
            next.IncomingDamageConfirmed += QueueIncomingFeedback;
            game.World.EnemyDamageConfirmed += ObserveEncounterDamage;
        }
    }

    private void QueueIncomingFeedback(CombatConfirmedIncomingDamage receipt)
    {
        if (incomingFeedbackFailure != null) return;
        if (incomingFeedbackQueue.Count >= 8192 || selectedIncomingFeedbackQueue.Count >= 8192)
        { incomingFeedbackFailure = "Confirmed incoming feedback capacity reached; source reactions stopped without replay."; return; }
        var selected = playerModelClock != null && playerModel?.OwnsIncomingRecipient(receipt.Target) == true;
        if (selected) selectedIncomingFeedbackQueue.Enqueue(receipt);
        incomingFeedbackQueue.Enqueue((receipt,selected));
    }

    private void TickSelectedIncomingFeedback()
    {
        if (incomingFeedbackFailure != null) return;
        var count = selectedIncomingFeedbackQueue.Count;
        for (var index = 0; index < count; index++)
        {
            var receipt = selectedIncomingFeedbackQueue.Dequeue();
            if (playerModel is not { Faulted:false } model || !model.OwnsIncomingRecipient(receipt.Target))
            { incomingFeedbackIgnored++; continue; }
            if (!ProcessIncomingFeedback(model,receipt)) return;
        }
    }

    private bool ProcessIncomingFeedback(CombatJobModelBridge model,CombatConfirmedIncomingDamage receipt)
    {
        if (model.Faulted) { incomingFeedbackIgnored++; return true; }
        try
        {
            if (receipt.DamageBasis is OwnedWorldCombatTransport.EncounterHealthDamageBasis or OwnedWorldCombatTransport.PeriodicHealthDamageBasis)
                AdvanceEncounterIncomingOwner(model, receipt.WorldTime);
            var sourceTime = ModelSourceEventTime(model,receipt.WorldTime);
            if (model.ObserveConfirmedDamage(receipt, sourceTime)) incomingFeedbackObserved++;
            else incomingFeedbackIgnored++;
            return true;
        }
        catch (Exception error) { incomingFeedbackFailure = error.Message; return false; }
    }

    private void TickIncomingFeedback()
    {
        if (incomingFeedbackFailure != null) return;
        var count = incomingFeedbackQueue.Count;
        for (var index = 0; index < count; index++)
        {
            var (receipt, selectedPlayerQueued) = incomingFeedbackQueue.Dequeue();
            // Snapshot recipients before a triggered action can change their bindings.
            // A nested confirmation must not overwrite its caller's remaining owners.
            var start = feedbackOwners.Count;
            try
            {
                foreach (var candidate in liveJobModels.Values)
                    if (candidate.OwnsIncomingRecipient(receipt.Target)) feedbackOwners.Add(candidate);
                if (!selectedPlayerQueued && playerModel?.OwnsIncomingRecipient(receipt.Target) == true)
                    feedbackOwners.Add(playerModel);
                if (feedbackOwners.Count == start && !selectedPlayerQueued) incomingFeedbackIgnored++;
                for (var i = start; i < feedbackOwners.Count; i++)
                    if (!ProcessIncomingFeedback(feedbackOwners[i], receipt)) return;
            }
            finally { feedbackOwners.RemoveRange(start, feedbackOwners.Count - start); }
        }
    }
}
