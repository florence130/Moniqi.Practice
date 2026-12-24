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
    private bool HasSelfRecoveryModelStatus(CombatActorToken target,ushort sid,string? resource=null)
    {
        var actor=Get(target).Actor;
        var status=actor.FindStatus(sid,actor.GameObjectId);
        if(status is not {IsActive:true})return false;
        if(resource!=null)return modelStatuses.TryGetValue((target,target,resource),out var tracked)&&tracked.Id==sid&&ReferenceEquals(tracked.Status,status);
        return modelStatuses.Values.Any(m=>m.Source==target&&m.Target==target&&m.Id==sid&&ReferenceEquals(m.Status,status));
    }

    private bool OwnedNeutralHitStatus(CombatActorToken target,ushort sid,uint provider)
    {
        if(sid is 1457 or 2680)return shieldOwners.TryGetValue(target,out var shields)&&shields.Any(s=>s.Source.EntityId==provider&&
            s.Key.StatusId==sid&&s.Status.IsActive&&s.Status.Revision==s.StatusRevision&&TryRead(s.Source,out _,out _)&&
            ReferenceEquals(Get(target).Actor.FindStatus(sid,Get(s.Source).Actor.GameObjectId),s.Status));
        if(sid==50 && provider==0)return Get(target).Actor.HasStatus(50);
        if(provider!=target.EntityId)return false;
        if (sid == CombatMedicineProfile.StatusId) return HasSelfRecoveryModelStatus(target, sid, "TINCTURE");
        if(sid==CombatMeleeArmsLengthRules.Rule.StatusId)return HasConfirmedArmsLength(target);
        var job=Get(target).Proxy.ClassJob;
        if(job==22&&sid==786)return IsConfirmedPartyEffect(target,target,sid);
        if(job==21&&sid is (2681 or 2108))return PeriodicStatusState(target,target,sid)==CombatPeriodicStatusState.Active;
        // Only reviewed personal combat effects can coexist with hit recovery. Healing modifiers use their own rules.
        var neutral=job switch
        {
            21=>sid is 89 or 2677 or 1897 or 1177 or 2663 or 3832 or 3833 or 3901 or 3834,
            20=>sid==1250,
            22=>sid is 1250 or 1243 or 3177 or 1863 or 3844 or 3845 or 3846 or 2720 or 116 or 1864 or 1870,
            30=>sid is 1250 or 488 or 496 or 497 or 3851 or 1186 or 3848 or 1954 or 2723 or 2689 or 2690 or 3850,
            34=>sid is 1250 or 1233 or 1298 or 1299 or 3855 or 3856 or 2959 or 1232 or 3853 or 3854 or 1236 or 1231 or 3852 or 4216 or 4217 or 4218,
            39=>sid is 1250 or 2587 or 2588 or 2589 or 3858 or 2593 or 3857 or 2590 or 2591 or 3905 or 3859 or 3860 or 2592 or 2594 or 2595 or 2597 or 2598 or 2599 or 2845 or 2600 or 2972,
            41=>sid is 1250 or 3668 or 3669 or 3672 or 3772 or (>=3645 and <=3650) or 3657 or 3658 or 3665 or 3666 or 3659 or 3660 or 3671 or 3670,
            _=>false
        };
        return neutral&&HasSelfRecoveryModelStatus(target,sid);
    }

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
        var bloodbath=originatingStatus==84&&baseChannel==CombatDerivedRecoveryChannel.ConfirmedPhysicalHit;
        bool Allowed(ushort status,uint provider)=>CombatDerivedRecoveryContexts.Embedded.Allows(baseChannel,status)||mnk&&CombatMnkHitRecoveryContexts.Embedded.Allows(status)||
            mnk100&&CombatMnk100Profile.Rule.NeutralReadinessStatuses.Contains(status)||
            bloodbath&&OwnedNeutralHitStatus(target,status,provider);
        var foreignNative=statuses.Where(s=>s.StatusId!=originatingStatus&&!Allowed(s.StatusId,s.SourceEntityId)).Select(s=>s.StatusId).Distinct().Order().ToArray();
        var foreignLogical=Get(target).Actor.ActiveStatuses.Where(s=>s.IsActive&&s.StatusId!=originatingStatus&&!Allowed(s.StatusId,(uint)s.SourceObject.Id)).Select(s=>s.StatusId).Distinct().Order().ToArray();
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
        var channel=SelectedMnk100?CombatDerivedRecoveryChannel.ConfirmedMnk100PhysicalHit:job=="MNK"&&profile.Level is >=70 and <=90?CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit:CombatDerivedRecoveryChannel.ConfirmedPhysicalHit;
        if(!native.HasNeutralRecoveryContext(source,hit.GetProperty("statusId").GetUInt16(),channel,out var reason)){HitRecoveryReason=reason;return;}
        if(damage.SourceEntityId!=source.EntityId||damage.TargetEntityId!=target.EntityId||damage.ActionId!=potency.GetProperty("actionId").GetUInt32()||
            !enemyNumbers.TryGetValue(target,out var number)||hit.GetProperty("origin").GetString()!=OriginOf(potency)||
            hit.GetProperty("time").GetDouble()!=potency.GetProperty("applicationTime").GetDouble())
            throw new InvalidOperationException("Confirmed-hit recovery lost its original hostile application.");
        var response=dispatch(new{op="confirmedHitRecovery",id,profile=hit.GetProperty("profile").GetString(),instance=hit.GetProperty("instance").GetString(),
            origin=OriginOf(potency),grant,time=potency.GetProperty("applicationTime").GetDouble(),target=number,receipt=damage.ExecutionId.ToString("N"),
            healthDamage=damage.AppliedDelta,nominalDamage=damage.NominalAmount,attackType});
        HitRecoveryReason=response.GetProperty("reason").GetString();
        if(!response.GetProperty("supported").GetBoolean()||response.TryGetProperty("duplicate",out var duplicate)&&duplicate.GetBoolean())return;
        if(ApplyDerivedSelfRecovery(damage,BonusForInput(OriginOf(potency)).Healing(response.GetProperty("amount").GetUInt32()),native,"source-hit-ratio-reference-unvalidated",
            "A confirmed direct physical hit produced source-owned self recovery without replaying the action."))AppliedHitRecoveries++;
    }
}
