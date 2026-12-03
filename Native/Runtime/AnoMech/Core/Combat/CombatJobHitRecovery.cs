#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public interface ICombatHitRecoveryTransport:ICombatPeriodicTransport
{
    bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,out string reason);
    bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,CombatDerivedRecoveryChannel channel,out string reason)
        =>HasNeutralRecoveryContext(target,originatingStatus,out reason);
}

public sealed partial class OwnedWorldCombatTransport:ICombatHitRecoveryTransport
{
    public bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,out string reason)
        =>HasNeutralRecoveryContext(target,originatingStatus,CombatDerivedRecoveryChannel.Strict,out reason);
    public bool HasNeutralRecoveryContext(CombatActorToken target,ushort originatingStatus,CombatDerivedRecoveryChannel channel,out string reason)
    {
        reason="Neutral recovery requires ready Framework ownership and its versioned status context.";
        if(!IsFrameworkThread||!Ready)return false;
        if(!TryRead(target,out var actor,out var ownership)||actor is not{Alive:true,Hostile:false})
        {reason="Neutral recovery owned receiver unavailable or not living/friendly: "+ownership;return false;}
        if(Get(target).Proxy is not ICombatStatusReadback read)
        {reason="Neutral recovery native status readback is unavailable: the receiver has no readback interface.";return false;}
        if(read.ReadCombatStatuses() is not{} statuses)
        {reason="Neutral recovery native status readback is unavailable: the receiver returned null.";return false;}
        var mnk100=channel==CombatDerivedRecoveryChannel.ConfirmedMnk100PhysicalHit;
        var mnk=channel==CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit||mnk100;
        if(mnk&&(originatingStatus!=84||Get(target).Proxy.ClassJob!=20))
        {reason="MNK hit recovery requires its actual MNK receiver and Bloodbath origin.";return false;}
        var baseChannel=mnk?CombatDerivedRecoveryChannel.ConfirmedPhysicalHit:channel;
        var armsLength=originatingStatus==84&&baseChannel==CombatDerivedRecoveryChannel.ConfirmedPhysicalHit&&HasOwnedArmsLength(target);
        bool Allowed(ushort status)=>CombatDerivedRecoveryContexts.Embedded.Allows(baseChannel,status)||mnk&&CombatMnkHitRecoveryContexts.Embedded.Allows(status)||
            mnk100&&CombatMnk100Profile.Rule.NeutralReadinessStatuses.Contains(status)||
            armsLength&&status==CombatMeleeArmsLengthRules.Rule.StatusId;
        var foreignNative=statuses.Where(s=>s.StatusId!=originatingStatus&&!Allowed(s.StatusId)).Select(s=>s.StatusId).Distinct().Order().ToArray();
        var foreignLogical=Get(target).Actor.ActiveStatuses.Where(s=>s.IsActive&&s.StatusId!=originatingStatus&&!Allowed(s.StatusId)).Select(s=>s.StatusId).Distinct().Order().ToArray();
        if(foreignNative.Length>0||foreignLogical.Length>0)
        {reason=$"Unsupported neutral recovery context: native foreign status IDs [{string.Join(',',foreignNative)}]; logical foreign status IDs [{string.Join(',',foreignLogical)}]; permitted origin status {originatingStatus}; context {channel}.";return false;}
        reason="The actual owned receiver has no unreviewed modifier in the selected derived recovery context.";return true;
    }
}

public sealed partial class CombatJobModelBridge
{
    public string? HitRecoveryReason{get;private set;}
    public int AppliedHitRecoveries{get;private set;}
    private void ApplyConfirmedHitRecovery(JsonElement potency,CombatResolutionResult damage,byte attackType,CombatActorToken target)
    {
        if(!potency.TryGetProperty("hitRecovery",out var hit)||hit.ValueKind!=JsonValueKind.Object)return;
        if(hit.TryGetProperty("unsupported",out var unsupported)){HitRecoveryReason=unsupported.GetString();return;}
        var grant=hit.GetProperty("grant").GetString()!;
        HitRecoveryReason="A confirmed original recovery grant and successful hostile receipt are required.";
        if(damage.State!="applied"||damage.GlobalSequence==0||damage.AppliedDelta==0||
            !confirmedInputs.Contains(grant)||cancelledInputs.Contains(grant)||
            !transport.TryRead(source,out var owner,out _)||owner is not{Alive:true,Hostile:false})return;
        if(transport is not ICombatHitRecoveryTransport native){HitRecoveryReason="Native confirmed-hit recovery transport is unavailable.";return;}
        var channel=Mnk100Enabled?CombatDerivedRecoveryChannel.ConfirmedMnk100PhysicalHit:job=="MNK"&&profile.Level is >=70 and <=90?CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit:CombatDerivedRecoveryChannel.ConfirmedPhysicalHit;
        if(!native.HasNeutralRecoveryContext(source,hit.GetProperty("statusId").GetUInt16(),channel,out var reason)){HitRecoveryReason=reason;return;}
        if(!enemyNumbers.TryGetValue(target,out var number)||hit.GetProperty("origin").GetString()!=OriginOf(potency)||
            hit.GetProperty("time").GetDouble()!=potency.GetProperty("applicationTime").GetDouble())
            throw new InvalidOperationException("Confirmed-hit recovery lost its original hostile application.");
        var response=dispatch(new{op="confirmedHitRecovery",id,profile=hit.GetProperty("profile").GetString(),instance=hit.GetProperty("instance").GetString(),
            origin=OriginOf(potency),grant,time=potency.GetProperty("applicationTime").GetDouble(),target=number,receipt=damage.ExecutionId.ToString("N"),
            healthDamage=damage.AppliedDelta,nominalDamage=damage.NominalAmount,attackType});
        HitRecoveryReason=response.GetProperty("reason").GetString();
        if(!response.GetProperty("supported").GetBoolean()||response.TryGetProperty("duplicate",out var duplicate)&&duplicate.GetBoolean())return;
        if(ApplyDerivedSelfRecovery(damage,response.GetProperty("amount").GetUInt32(),native,"source-hit-ratio-reference-unvalidated",
            "A confirmed direct physical hit produced source-owned self recovery without replaying the action."))AppliedHitRecoveries++;
    }
}
