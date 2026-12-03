#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private OwnedWorldCombatTransport? incomingFeedbackTransport;
    private readonly Queue<(CombatConfirmedIncomingDamage Receipt,bool SelectedPlayerQueued)> incomingFeedbackQueue = [];
    private readonly Queue<CombatConfirmedIncomingDamage> selectedIncomingFeedbackQueue = [];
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
            if (receipt.DamageBasis == OwnedWorldCombatTransport.EncounterHealthDamageBasis)
                AdvanceEncounterIncomingOwner(model, receipt.WorldTime);
            var sourceTime = ModelSourceEventTime(model,receipt.WorldTime);
            var conditional = model.ObserveConditionalIncomingDamage(receipt,sourceTime);
            if (model.ObserveIncomingDamage(receipt,sourceTime) || conditional) incomingFeedbackObserved++;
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
            var (receipt,selectedPlayerQueued) = incomingFeedbackQueue.Dequeue();
            var models=liveJobModels.Values.Where(candidate=>candidate.OwnsIncomingRecipient(receipt.Target)).ToList();
            if(!selectedPlayerQueued&&playerModel?.OwnsIncomingRecipient(receipt.Target)==true)models.Add(playerModel);
            if(models.Count==0){if(!selectedPlayerQueued)incomingFeedbackIgnored++;continue;}
            foreach(var model in models)
                if(!ProcessIncomingFeedback(model,receipt))return;
        }
    }
}
