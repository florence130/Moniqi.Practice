#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private OwnedWorldCombatTransport? resurrectionFeedbackTransport;
    private string? resurrectionFeedbackFailure;
    private int resurrectionFeedbackObserved,resurrectionFeedbackUnmodelled;
    private object ResurrectionFeedbackSnapshot=>new{Observed=resurrectionFeedbackObserved,Unmodelled=resurrectionFeedbackUnmodelled,Failure=resurrectionFeedbackFailure};

    private void ConfigureResurrectionFeedback(OwnedWorldCombatTransport? next)
    {
        if(ReferenceEquals(resurrectionFeedbackTransport,next))return;
        if(resurrectionFeedbackTransport!=null)resurrectionFeedbackTransport.ResurrectionConfirmed-=ObserveResurrectionFeedback;
        resurrectionFeedbackTransport=next;
        resurrectionFeedbackFailure=null;resurrectionFeedbackObserved=resurrectionFeedbackUnmodelled=0;
        if(next!=null)next.ResurrectionConfirmed+=ObserveResurrectionFeedback;
    }
    private void ObserveResurrectionFeedback(CombatConfirmedResurrection receipt)
    {
        try
        {
            var models=liveJobModels.Values.ToList();if(playerModel!=null)models.Add(playerModel);
            var matching=models.Where(model=>model.SourceActor==receipt.Target).ToArray();
            if(matching.Length>1)throw new InvalidOperationException("Confirmed resurrection has multiple retained source models.");
            if(matching.Length==0){resurrectionFeedbackUnmodelled++;return;}
            matching[0].ObserveResurrection(receipt);resurrectionFeedbackObserved++;
        }
        catch(Exception error){resurrectionFeedbackFailure=error.Message;throw;}
    }
}
