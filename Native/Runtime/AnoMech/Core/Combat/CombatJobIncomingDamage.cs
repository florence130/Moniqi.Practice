#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<Guid,CombatConfirmedIncomingDamage> observedIncomingDamage=[];
    public string? IncomingDamageFeedbackReason{get;private set;}
    internal bool HasIncomingReaction(CombatActorToken target) => HasConditionalRecipient(target) || cosmos?.Damage.ContainsKey(target) == true ||
        source == target && (MnkEarthEnabled || groundPlacements.ContainsKey("LITURGY_OF_THE_BELL") ||
            job == "SAM");

    private string? DelayedTengentsu(CombatConfirmedIncomingDamage receipt, double sourceTime, out double? snapshotTime)
    {
        snapshotTime = null;
        if (receipt.ResolvedAt is not { } resolved || resolved > receipt.WorldTime || SourceDeathStateReason != null) return null;
        var time = sourceTime - (receipt.WorldTime - resolved);
        foreach (var resource in snapshot.GetProperty("resources").EnumerateArray())
        {
            if (!resource.GetProperty("key").ValueEquals("TENGENTSU") ||
                !resource.TryGetProperty("grant", out var grant) || grant.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !grant.TryGetProperty("eyeStart", out var start) || !grant.TryGetProperty("eyeEnd", out var end) ||
                !(time >= start.GetDouble() && time < end.GetDouble() && sourceTime >= end.GetDouble()) ||
                grant.TryGetProperty("eyeConsumed", out var used) && used.GetBoolean() ||
                grant.GetProperty("sequence").GetString() is not { } origin || !confirmedInputs.Contains(origin) ||
                previousLifeInputs.Contains(origin) || cancelledInputs.Contains(origin) || pendingInputs.Contains(origin)) continue;
            snapshotTime = time;
            return origin;
        }
        return null;
    }

    internal bool ObserveConfirmedDamage(CombatConfirmedIncomingDamage receipt, double sourceEventTime)
    {
        var accumulated = ObserveCosmosDamage(receipt, sourceEventTime);
        var conditional = ObserveConditionalIncomingDamage(receipt, sourceEventTime);
        return ObserveIncomingDamage(receipt, sourceEventTime) || conditional || accumulated;
    }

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
        double? eyeSnapshot = null;
        var delayedEye = job == "SAM" ? DelayedTengentsu(receipt, sourceEventTime, out eyeSnapshot) : null;
        if (job == "SAM" && (delayedEye != null || Resource("TENGENTSU") > 0 || Resource("THIRD_EYE") > 0))
        {
            if (!transport.TryRead(source, out var samurai, out _) || samurai is not { Alive: true })
            { IncomingDamageFeedbackReason = "No living owner is available."; return false; }
            var samOrigin = "incoming:" + receipt.ReceiptId.ToString("N");
            try
            {
                if (SamuraiRecovery90)
                {
                    var originSequence = delayedEye ?? ConfirmedGrants().SingleOrDefault(g => g.SourceKey == "TENGENTSU")?.Sequence;
                    if (originSequence == null || !confirmedInputs.Contains(originSequence) || receipt.HealthAfter == 0) return false;
                    ObserveReceivedHealing(sourceEventTime);
                    friendlyEffects["TENGENTSUS_FORESIGHT"] = [source];
                    SetFriendlySequence(originSequence, [source]);
                }
                var response = dispatch(new { op = "confirmedDamage", id, sequence = samOrigin, time = sourceEventTime,
                    healthDamage = receipt.HealthDamage, incomingAction = receipt.ActionId, @protected = receipt.Protected, healTargetCount = 0, eyeSnapshot });
                ReadState(response.GetProperty("state"));
                SynchronizeJobState();
                var queued = response.TryGetProperty("queued", out var pending) && pending.GetBoolean();
                var triggered = response.GetProperty("triggered").GetBoolean();
                IncomingDamageFeedbackReason = queued ? "Confirmed health damage queued on the original source event scheduler." :
                    triggered ? "Original Samurai defensive reaction granted Kenki." : "The original source reaction was not eligible.";
                return queued || triggered;
            }
            catch (Exception error) { Faulted = true; Failure = error.Message; throw; }
        }
        if(!groundPlacements.TryGetValue("LITURGY_OF_THE_BELL", out var placement) ||
            !GroundOwnerCurrent(placement) || !GroundResourceActive(placement))
        {IncomingDamageFeedbackReason="No living owner and confirmed ground instance are available.";return false;}
        var origin="incoming:"+receipt.ReceiptId.ToString("N");
        placement.IncomingOrigins.Add(origin);
        var recipients=GroundRecipients(placement);
        SetFriendlySequence(origin, recipients);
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
