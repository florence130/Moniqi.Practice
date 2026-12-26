#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record AreaHealingInput(CombatHealingPayloadRule Rule,string Instance,ImmutableArray<CombatActorToken> Targets)
    {
        public HashSet<CombatActorToken> Confirmed{get;}=[];
        public HashSet<CombatActorToken> Retired{get;}=[];
        public HashSet<CombatActorToken> Shielded{get;}=[];
    }
    private readonly Dictionary<string,AreaHealingInput> areaHealingInputs=[];
    private bool HealingPayloadPartyArea(CombatJobModelAction skill)=>healingPayloadRules.Any(r=>r.ActionId==skill.ActionId&&r.Target=="party-area");
    private object PrepareAreaHealingPayload(CombatJobModelAction skill,CombatHealingPayloadRule rule,string sequence,bool healing,IReadOnlyList<CombatActorToken> targets)
    {
        if(!healing||targets.Count is <1 or >8||transport is not ICombatHealingPayloadTransport native||
            metadata(skill.ActionId) is not{CanTargetSelf:true,Range:0,CastType:2,EffectRange:>0}||targets.Any(t=>!friendlyParty.Contains(t)||
                !transport.TryRead(t,out var actor,out _)||actor is not{Alive:true,PartyMember:true,Hostile:false}))
            throw new InvalidOperationException("Area recovery needs its actual frozen self/party roster and native recipient modifiers.");
        var instance=Guid.NewGuid().ToString("N");var input=new AreaHealingInput(rule,instance,targets.ToImmutableArray());areaHealingInputs.Add(sequence,input);
        return new{instance,recipients=targets.Select(t=>{var mods=native.ReadHealingPayloadModifiers(t);return new{target=t.InstanceId.ToString("N"),krasis=mods.Krasis,autophysis=mods.Autophysis};}).ToArray()};
    }
    private AreaHealingInput AreaHealingIdentity(string? origin,JsonElement payload,uint action)
    {
        if(origin==null||!areaHealingInputs.TryGetValue(origin,out var input)||input.Rule.ActionId!=action||
            payload.GetProperty("profile").GetString()!=CombatHealingPayloadRules.Profile||payload.GetProperty("instance").GetString()!=input.Instance||
            !payload.GetProperty("targets").EnumerateArray().Select(t=>t.GetString()).SequenceEqual(input.Targets.Select(t=>t.InstanceId.ToString("N"))))
            throw new InvalidOperationException("Area recovery lost its frozen original input or recipient identities.");
        return input;
    }
    private ImmutableArray<CombatActorToken> AreaHealingRecipients(JsonElement potency)
    {
        var input=AreaHealingIdentity(OriginOf(potency),potency.GetProperty("healingPayload"),potency.GetProperty("actionId").GetUInt32());
        return input.Targets;
    }
    private bool AreaHealingRecipientRetired(JsonElement potency,CombatActorToken target)=>potency.TryGetProperty("healingPayload",out var payload)&&
        payload.ValueKind==JsonValueKind.Object&&payload.TryGetProperty("area",out var area)&&area.GetBoolean()&&
        AreaHealingIdentity(OriginOf(potency),payload,potency.GetProperty("actionId").GetUInt32()).Retired.Contains(target);
    private CombatResolutionResult ConfirmAreaHealingRecipient(JsonElement potency,CombatActorToken target,CombatResolutionResult receipt)
    {
        if(potency.TryGetProperty("healingPayload",out var payload)&&payload.ValueKind==JsonValueKind.Object&&payload.TryGetProperty("area",out var area)&&area.GetBoolean())
        {
            var input=AreaHealingIdentity(OriginOf(potency),payload,potency.GetProperty("actionId").GetUInt32());
            input.Confirmed.Add(target);
            if (DivineVeil90Profile != null && input.Rule.ActionId == 3540 && !input.Shielded.Contains(target))
            {
                if (transport is not OwnedWorldCombatTransport party || payload.GetProperty("kind").GetString() != "direct")
                    throw new InvalidOperationException("Divine Veil requires its original direct recovery.");
                var plan = party.PrepareDivineVeil90(source, target, receipt.ExecutionId, out var reason);
                if (plan == null) return DeclineAreaShield(receipt, reason);
                var result = party.CommitPercentBarrier(plan, receipt);
                if (result.State != "registered") throw new InvalidOperationException(result.Reason);
                input.Shielded.Add(target);
                AppliedBarriers++;
                RegisterSourceShield(plan.Execution, target, plan.StatusId, result.Amount, 30, OriginOf(potency)!, input.Instance);
                receipt = receipt with { ShieldRemaining = result.Amount, Reason = result.Reason };
            }
            if(DsrShakeProfile!=null&&input.Rule.ActionId==7388&&potency.TryGetProperty("dsrShake",out var shake)&&shake.ValueKind==JsonValueKind.Object&&!input.Shielded.Contains(target))
            {
                var consumed=shake.GetProperty("consumed").EnumerateArray().Select(v=>v.GetString()).ToArray();
                var percent=shake.GetProperty("percent").GetInt32();var remaining=shake.GetProperty("remaining").GetDouble();
                if(shake.GetProperty("profile").GetString()!=DsrShakeProfile||consumed.Distinct().Count()!=consumed.Length||
                    consumed.Any(k=>k is not("THRILL_OF_BATTLE" or "VENGEANCE" or "BLOODWHETTING"))||percent!=15+2*consumed.Length||
                    transport is not ICombatDsrShakeTransport shield||transport is not ICombatPercentBarrierTransport native)
                    throw new InvalidOperationException("Shake lost its confirmed original resource consumption.");
                var plan=shield.PrepareDsrShake(source,target,DsrShakeProfile,profile.Level,percent,remaining,receipt.ExecutionId,out var reason);
                if(plan==null)return DeclineAreaShield(receipt, reason);
                var result=native.CommitPercentBarrier(plan,receipt);
                if(result.State!="registered")throw new InvalidOperationException(result.Reason);
                input.Shielded.Add(target);AppliedBarriers++;
                RegisterSourceShield(plan.Execution,target,1457,result.Amount,remaining,OriginOf(potency)!);
                receipt=receipt with{ShieldRemaining=result.Amount,Reason=result.Reason};
            }
        }
        return receipt;
    }
    private CombatResolutionResult DeclineAreaShield(CombatResolutionResult receipt, string reason)
    {
        if (transport is not OwnedWorldCombatTransport owner || !owner.JobSync.IsSynchronized())
            throw new InvalidOperationException(reason);
        RejectedBarriers++;
        BarrierReason = reason;
        return receipt with { Reason = $"Recovery confirmed without a new barrier on this recipient. {reason}" };
    }
    private void AttachAreaHealingStatuses(JsonElement row,AreaHealingInput input,string origin)
    {
        if(transport is not ICombatHealingPayloadTransport native)return;
        var latest=snapshot.GetProperty("healingPayloads").EnumerateArray().FirstOrDefault(r=>r.GetProperty("instance").GetString()==input.Instance);
        if(latest.ValueKind==JsonValueKind.Object)row=latest;
        foreach(var target in input.Confirmed.Except(input.Retired))
            if(SameRecipientLife(origin,target)&&transport.TryRead(target,out var actor,out _)&&actor is{Alive:true,Hostile:false,PartyMember:true})
                AttachHealingPayloadStatuses(row,new(input.Rule,target,input.Instance),native);
    }
    private bool ApplyAreaHealingApplication(JsonElement emitted)
    {
        var p=emitted.GetProperty("args")[0];var row=p.GetProperty("healingPayload");
        var input=AreaHealingIdentity(Origin(emitted),row,p.GetProperty("actionId").GetUInt32());
        if(cancelledInputs.Contains(Origin(emitted)!)||retiredHealingPayloads.Contains(input.Instance))return false;
        AttachAreaHealingStatuses(row,input,Origin(emitted)!);return input.Confirmed.Count>0;
    }
    private void SynchronizeAreaHealingStatuses(JsonElement row)
    {
        var input=AreaHealingIdentity(row.GetProperty("origin").GetString(),row,row.GetProperty("actionId").GetUInt32());
        if(!row.GetProperty("retired").GetBoolean()&&!retiredHealingPayloads.Contains(input.Instance))
            AttachAreaHealingStatuses(row,input,row.GetProperty("origin").GetString()!);
    }
    private void ValidateAreaHealingTargets()
    {
        var ownerAlive=transport.TryRead(source,out var owner,out _)&&owner is{Alive:true};
        foreach(var (origin,input) in areaHealingInputs)
        {
            foreach(var target in input.Targets)
                if(!SameRecipientLife(origin,target)||!ownerAlive&&input.Confirmed.Count==0||!transport.TryRead(target,out var actor,out _)||actor is not{Alive:true,Hostile:false,PartyMember:true})
                {
                    input.Retired.Add(target);
                    foreach(var status in healingPayloadStatuses.Where(p=>p.Key.Target==target&&p.Value==input.Instance).Select(p=>p.Key).ToArray())
                    {if(transport is ICombatPeriodicTransport native)native.RemovePeriodicStatus(source,target,status.Status);healingPayloadStatuses.Remove(status);}
                }
            if(input.Retired.Count==input.Targets.Length)RetireHealingPayload(input.Instance);
        }
    }
}
