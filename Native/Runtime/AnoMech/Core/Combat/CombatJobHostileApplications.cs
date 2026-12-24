#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatJobHostileApplication(string InputSequence,uint ActionId,CombatActorToken Target,string Category,
    string State,uint GlobalSequence,double ApplicationTime,string? StatusKey=null,ushort StatusId=0);

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<(string Input,CombatActorToken Target,string Category),CombatJobHostileApplication> hostileApplications=[];
    public IReadOnlyList<CombatJobHostileApplication> HostileApplications=>hostileApplications.Values.ToArray();
    private bool SuccessfulHostileApplication(string sequence,uint action)=>hostileApplications.Values.Any(a=>a.InputSequence==sequence&&a.ActionId==action&&a.State=="applied"&&a.GlobalSequence>0);
    private void RecordHostileApplication(JsonElement potency,CombatActorToken target,uint nativeSequence,CombatDamageAdmissionState state,bool periodic,bool initialStatus=false)
    {
        if(periodic||OriginOf(potency) is not{} origin||!hostileDamageInputs.Contains(origin))return;
        var category=initialStatus?"periodic-application":"direct";
        var identity=(origin,target,category);
        var outcome=state==CombatDamageAdmissionState.Allowed?initialStatus?"pending-status":"applied":state==CombatDamageAdmissionState.Denied?"denied":"unresolved";
        hostileApplications.TryAdd(identity,new(origin,potency.GetProperty("actionId").GetUInt32(),target,category,outcome,nativeSequence,potency.GetProperty("applicationTime").GetDouble()));
        if(outcome=="applied")ApplyDeathRecovery(potency,target,nativeSequence);
    }
    private static string? OriginOf(JsonElement potency)=>potency.TryGetProperty("originSequence",out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    private bool OriginalHostileGrantBlocked(JsonElement resource)
    {
        if(!resource.TryGetProperty("grant",out var grant)||grant.ValueKind!=JsonValueKind.Object||grant.GetProperty("sequence").GetString() is not{} sequence||
            !enemies.TryGetValue(resource.GetProperty("target").GetInt32(),out var target))return false;
        return hostileApplications.TryGetValue((sequence,target,"periodic-application"),out var original)&&original.State is "denied" or "unresolved";
    }
    private bool OriginalPeriodicApplicationFailed(JsonElement potency,CombatActorToken target)
    {
        var origin=OriginOf(potency);
        if (origin == null || !hostileApplications.TryGetValue((origin, target, "periodic-application"), out var original)) return false;
        return original.State is "denied" or "unresolved" ||
            original.StatusKey is { } key && transport is OwnedWorldCombatTransport owned &&
            (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules) && owned.HostileGrantRemoved(source, target, key, origin);
    }
    private void ConfirmHostileStatusApplications(JsonElement potency)
    {
        if(OriginOf(potency) is not{} sequence||!periodicDamageInputs.Contains(sequence))return;
        foreach(var (key,application) in hostileApplications.Where(pair=>pair.Key.Input==sequence&&pair.Key.Category=="periodic-application"&&pair.Value.State=="pending-status").ToArray())
        {
            foreach(var effect in snapshot.GetProperty("debuffs").EnumerateArray())
            {
                if(!effect.TryGetProperty("grant",out var grant)||grant.ValueKind!=JsonValueKind.Object||grant.GetProperty("sequence").GetString()!=sequence||
                    !enemies.TryGetValue(effect.GetProperty("target").GetInt32(),out var target)||target!=application.Target||
                    nativeData?.Status(job,effect.GetProperty("key").GetString()!) is not{} status||
                    transport is not ICombatHostileStatusApplicationTransport native||!native.HostileStatusApplied(source,target,effect.GetProperty("key").GetString()!,status))continue;
                hostileApplications[key]=application with{State="applied",StatusKey=effect.GetProperty("key").GetString(),StatusId=status};ApplyDeathRecovery(potency,target,application.GlobalSequence);break;
            }
        }
    }
}
