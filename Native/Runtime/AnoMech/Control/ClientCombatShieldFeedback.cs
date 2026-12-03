#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private OwnedWorldCombatTransport? shieldFeedbackTransport;
    private readonly Queue<CombatConfirmedShieldBreak> shieldFeedbackQueue=[];
    private string? shieldFeedbackFailure;
    private int shieldFeedbackProcessed,shieldFeedbackUnsupported;
    private object ShieldFeedbackSnapshot=>new{Pending=shieldFeedbackQueue.Count,Processed=shieldFeedbackProcessed,
        Unsupported=shieldFeedbackUnsupported,Failure=shieldFeedbackFailure};
    private void ConfigureShieldFeedback(OwnedWorldCombatTransport? next)
    {
        if(ReferenceEquals(shieldFeedbackTransport,next))return;
        if(shieldFeedbackTransport!=null)shieldFeedbackTransport.ShieldBroken-=QueueShieldFeedback;
        shieldFeedbackTransport=next;shieldFeedbackQueue.Clear();shieldFeedbackFailure=null;
        shieldFeedbackProcessed=0;shieldFeedbackUnsupported=0;
        if(next!=null)next.ShieldBroken+=QueueShieldFeedback;
    }
    private void QueueShieldFeedback(CombatConfirmedShieldBreak receipt)
    {
        if(receipt.StatusId is 2612 or 2613)
        {
            ProcessShieldFeedback(receipt,true);
            return;
        }
        if(shieldFeedbackQueue.Count>=8192){shieldFeedbackFailure="Native shield feedback capacity reached; no speculative resource grant was issued.";return;}
        shieldFeedbackQueue.Enqueue(receipt);
    }
    private void TickShieldFeedback()
    {
        var count=shieldFeedbackQueue.Count;
        for(var index=0;index<count;index++)
        {
            var receipt=shieldFeedbackQueue.Dequeue();
            ProcessShieldFeedback(receipt,false);
        }
    }
    private void ProcessShieldFeedback(CombatConfirmedShieldBreak receipt,bool synchronousLayer)
    {
        var model=liveJobModels.Values.FirstOrDefault(candidate=>candidate.SourceActor==receipt.Source);
        if(model==null&&playerModel?.SourceActor==receipt.Source)model=playerModel;
        if(model==null||model.Faulted){shieldFeedbackUnsupported++;return;}
        try
        {
            double? sourceTime=null;
            if(synchronousLayer)
            {
                if(!double.IsFinite(receipt.WorldTime))throw new InvalidOperationException("A layered shield break requires its confirmed world event time.");
                sourceTime=ModelSourceEventTime(model,receipt.WorldTime);
                if(!double.IsFinite(sourceTime.Value))throw new InvalidOperationException("The layered shield event cannot be mapped to the source clock.");
            }
            model.ObserveShieldBroken(receipt,sourceTime);shieldFeedbackProcessed++;
            if(ReferenceEquals(model,playerModel))SynchronizePlayerModel();
        }
        catch(Exception error){shieldFeedbackFailure=error.Message;}
    }
}
