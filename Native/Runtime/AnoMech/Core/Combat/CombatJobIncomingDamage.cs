#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<Guid,CombatConfirmedIncomingDamage> observedIncomingDamage=[];
    public string? IncomingDamageFeedbackReason{get;private set;}
    public bool ObserveIncomingDamage(CombatConfirmedIncomingDamage receipt,double sourceEventTime)
    {
        Guard();
        if(receipt.Target!=source||receipt.ReceiptId==Guid.Empty||receipt.ExecutionId==Guid.Empty||receipt.GlobalSequence==0||
            !double.IsFinite(sourceEventTime)||sourceEventTime<snapshot.GetProperty("time").GetDouble()||sourceEventTime>snapshot.GetProperty("time").GetDouble()+30)
        {IncomingDamageFeedbackReason="The confirmed incoming receipt is not current for this source model.";return false;}
        if(observedIncomingDamage.TryGetValue(receipt.ReceiptId,out var prior))
        {if(prior!=receipt)throw new InvalidOperationException("An incoming receipt changed its frozen payload.");return false;}
        if(observedIncomingDamage.Count>=16384)throw new InvalidOperationException("Incoming source feedback capacity reached.");
        observedIncomingDamage.Add(receipt.ReceiptId,receipt);
        if(receipt.Protected||receipt.HealthDamage==0)
        {IncomingDamageFeedbackReason="Only positive confirmed health damage is admitted; shield-only triggers remain uncalibrated.";return false;}
        if(MnkEarthEnabled)return ObserveMnkEarthIncoming(receipt,sourceEventTime);
        if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true}||groundPlacements.Values.FirstOrDefault() is not{} placement)
        {IncomingDamageFeedbackReason="No living owner and confirmed ground instance are available.";return false;}
        var origin="incoming:"+receipt.ReceiptId.ToString("N");
        var recipients=GroundRecipients(placement);friendlySequences[origin]=recipients;
        try
        {
            var response=dispatch(new{op="confirmedDamage",id,sequence=origin,time=sourceEventTime,healthDamage=receipt.HealthDamage,incomingAction=receipt.ActionId,
                @protected=receipt.Protected,groundInstance=placement.Instance,healTargetCount=recipients.Length});
            ReadState(response.GetProperty("state"));
            var queued=response.TryGetProperty("queued",out var pending)&&pending.GetBoolean();
            var triggered=response.GetProperty("triggered").GetBoolean();
            IncomingDamageFeedbackReason=queued?"Confirmed health damage queued on the original source event scheduler.":
                triggered?"Original source reaction consumed its own stack and helper cooldown.":"The original source reaction was not eligible.";
            return queued||triggered;
        }
        catch(Exception error){Faulted=true;Failure=error.Message;throw;}
    }
}
