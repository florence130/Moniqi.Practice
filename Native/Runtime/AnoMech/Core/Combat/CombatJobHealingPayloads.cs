#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal const string HolySheltron100 = "fru-100-holy-sheltron-v1";
    private string? SheltronProfile100 { get; }
    private sealed record HealingPayloadInput(CombatHealingPayloadRule Rule,CombatActorToken Target,string Instance);
    private readonly List<CombatHealingPayloadRule> healingPayloadRules=[];
    private readonly Dictionary<string,HealingPayloadInput> healingPayloadInputs=[];
    private readonly HashSet<string> retiredHealingPayloads=[];
    private readonly Dictionary<(CombatActorToken Target,ushort Status),string> healingPayloadStatuses=[];
    private readonly HashSet<(string Instance,CombatActorToken Target,ushort Status)> refusedHealingPayloadStatuses=[];
    public string? HealingPayloadReason{get;private set;}
    public IReadOnlyList<CombatHealingPayloadRule> HealingPayloadRules=>healingPayloadRules;
    private void InitializeHealingPayloadBindings()=>healingPayloadRules.AddRange(new CombatHealingPayloadRules(dispatch(new{op="healingPayloadCatalog",edenSheltronProfile=SheltronProfile100,dsrShakeProfile=DsrShakeProfile,divineVeil90Profile=DivineVeil90Profile})).Rules.Where(r=>r.Job==job&&profile.Level>=r.MinimumLevel));
    private object? PrepareHealingPayload(CombatJobModelAction skill,string sequence,bool healing,IReadOnlyList<CombatActorToken> targets)
    {
        var rule=healingPayloadRules.SingleOrDefault(r=>r.ActionId==skill.ActionId);if(rule==null)return null;
        if(rule.Target=="party-area")return PrepareAreaHealingPayload(skill,rule,sequence,healing,targets);
        if(!healing||targets.Count!=1||rule.Target=="self"&&targets[0]!=source||!transport.TryRead(targets[0],out var recipient,out _)||
            recipient is not{Alive:true,Hostile:false}||rule.PartyOnly&&!recipient.PartyMember||transport is not ICombatHealingPayloadTransport native)
            throw new InvalidOperationException("Versioned recovery requires its actual permitted single friendly target and native modifier context.");
        var mods=native.ReadHealingPayloadModifiers(targets[0]);var instance=Guid.NewGuid().ToString("N");
        healingPayloadInputs.Add(sequence,new(rule,targets[0],instance));
        return new{instance,target=targets[0].InstanceId.ToString("N"),krasis=mods.Krasis,autophysis=mods.Autophysis,partyMember=recipient.PartyMember,selfTarget=targets[0]==source};
    }
    private bool ApplyHealingPayloadApplication(JsonElement emitted)
    {
        var origin=Origin(emitted);var p=emitted.GetProperty("args")[0];
        if(p.GetProperty("healingPayload").TryGetProperty("area",out var area)&&area.GetBoolean())return ApplyAreaHealingApplication(emitted);
        if(origin==null||!healingPayloadInputs.TryGetValue(origin,out var input)||
            p.GetProperty("healingPayload").GetProperty("profile").GetString()!=CombatHealingPayloadRules.Profile||
            p.GetProperty("healingPayload").GetProperty("instance").GetString()!=input.Instance||p.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId||
            p.GetProperty("healingPayload").GetProperty("target").GetString()!=input.Target.InstanceId.ToString("N"))
            throw new InvalidOperationException("A recovery application lost its frozen source version or selected recipient.");
        if(cancelledInputs.Contains(origin)||retiredHealingPayloads.Contains(input.Instance))return false;
        if (!SameRecipientLife(origin,input.Target)) { RetireHealingPayload(input.Instance); return false; }
        if(!confirmedInputs.Contains(origin)&&!releasedSequences.Contains(origin)&&!ReleaseStatusInput(origin,input.Rule.ActionId,input.Target))return false;
        if(transport is not ICombatHealingPayloadTransport native)throw new InvalidOperationException("Native recovery status projection is unavailable.");
        AttachHealingPayloadStatuses(p.GetProperty("healingPayload"),input,native);return !Faulted;
    }
    private void RetireHealingPayload(string instance)
    {
        if(!retiredHealingPayloads.Add(instance))return;
        dispatch(new{op="retireHealingPayload",id,instance});
        foreach(var (identity,current) in healingPayloadStatuses.Where(p=>p.Value==instance).ToArray())
        {if(transport is ICombatPeriodicTransport periodic)periodic.RemovePeriodicStatus(source,identity.Target,identity.Status);healingPayloadStatuses.Remove(identity);}
    }
    private void ValidateHealingPayloadTargets()
    {
        var alive=transport.TryRead(source,out var owner,out _)&&owner is{Alive:true};
        foreach(var (origin,input) in healingPayloadInputs)
            if(!alive||!SameRecipientLife(origin,input.Target)||!transport.TryRead(input.Target,out var target,out _)||target is not{Alive:true,Hostile:false})RetireHealingPayload(input.Instance);
        ValidateAreaHealingTargets();
    }
    private void SynchronizeHealingPayloadStatuses()
    {
        if(Faulted||transport is not ICombatHealingPayloadTransport native||!snapshot.TryGetProperty("healingPayloads",out var values))return;
        foreach(var row in values.EnumerateArray())
        {
            if(row.TryGetProperty("area",out var area)&&area.GetBoolean()){SynchronizeAreaHealingStatuses(row);continue;}
            var instance=row.GetProperty("instance").GetString()!;var origin=row.GetProperty("origin").GetString()!;
            if(!healingPayloadInputs.TryGetValue(origin,out var input)||input.Instance!=instance)throw new InvalidOperationException("Recovery state references another source lifetime.");
            if(row.GetProperty("retired").GetBoolean()||!SameRecipientLife(origin,input.Target)) {RetireHealingPayload(instance);continue;}
            if(!row.GetProperty("applied").GetBoolean()||pendingInputs.Contains(origin)||!confirmedInputs.Contains(origin)||retiredHealingPayloads.Contains(instance))continue;
            AttachHealingPayloadStatuses(row,input,native);
        }
    }
    private void AttachHealingPayloadStatuses(JsonElement row,HealingPayloadInput input,ICombatHealingPayloadTransport native)
    {
        var instance=input.Instance;var statuses=row.GetProperty("companions").EnumerateArray().ToList();
        if(row.GetProperty("hot").ValueKind==JsonValueKind.Object)statuses.Add(row.GetProperty("hot"));
        foreach(var status in statuses)
        {
                var id=status.GetProperty("statusId").GetUInt16();var remaining=status.GetProperty("remaining").GetDouble();var identity=(input.Target,id);
                var companion=input.Rule.Companions.SingleOrDefault(c=>c.StatusId==id);var hot=input.Rule.Hot?.StatusId==id?input.Rule.Hot:null;
                var resource=companion?.Resource??hot?.Resource;var maximum=companion?.MaximumDuration??hot?.MaximumDuration??0;
                if(resource==null||status.GetProperty("resource").GetString()!=resource||!double.IsFinite(remaining)||remaining>maximum+.001)
                    throw new InvalidOperationException("Recovery status identity or duration differs from its reviewed version profile.");
                if(remaining<=0||status.GetProperty("value").GetDecimal()<=0)
                {if(healingPayloadStatuses.TryGetValue(identity,out var old)&&old==instance){native.RemovePeriodicStatus(source,input.Target,id);healingPayloadStatuses.Remove(identity);}continue;}
                var recipientStatus = (instance, input.Target, id);
                if(refusedHealingPayloadStatuses.Contains(recipientStatus))continue;
                if(healingPayloadStatuses.TryGetValue(identity,out var current)&&current==instance)
                {
                    if (native.PeriodicStatusState(source,input.Target,id) == CombatPeriodicStatusState.Active) continue;
                    if (input.Rule.Target != "party-area") { RetireHealingPayload(instance); return; }
                    // The source instance is shared by the party. Losing a single
                    // companion status must neither remove nor refresh another seat.
                    healingPayloadStatuses.Remove(identity);
                    refusedHealingPayloadStatuses.Add(recipientStatus);
                    continue;
                }
                var conflicts=companion?.ConflictingStatuses??[];
                if(!native.CanAttachPayloadStatus(source,input.Target,id,conflicts,out var reason))
                {refusedHealingPayloadStatuses.Add(recipientStatus);HealingPayloadReason=reason;continue;}
                if(!native.AddPeriodicStatus(source,input.Target,id,(float)remaining))
                {
                    if (input.Rule.Target != "party-area") throw new InvalidOperationException("Recovery status application was not readable.");
                    refusedHealingPayloadStatuses.Add(recipientStatus);
                    HealingPayloadReason = "The area recovery status was not readable on this recipient.";
                    continue;
                }
                healingPayloadStatuses[identity]=instance;HealingPayloadReason="The original recovery application attached its actual recipient status.";
        }
    }
    private ImmutableArray<CombatActorToken>? HealingPayloadRecipient(JsonElement potency)
    {
        if(!potency.TryGetProperty("healingPayload",out var effect)||effect.ValueKind!=JsonValueKind.Object)return null;
        if(effect.TryGetProperty("area",out var area)&&area.GetBoolean())return AreaHealingRecipients(potency);
        var origin=OriginOf(potency);var instance=effect.GetProperty("instance").GetString();
        if(effect.GetProperty("profile").GetString()!=CombatHealingPayloadRules.Profile||origin==null||
            !healingPayloadInputs.TryGetValue(origin,out var input)||instance!=input.Instance||effect.GetProperty("target").GetString()!=input.Target.InstanceId.ToString("N")||potency.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId)
            throw new InvalidOperationException("The recovery potency lost its original selected-recipient identity.");
        if(retiredHealingPayloads.Contains(instance!))return ImmutableArray<CombatActorToken>.Empty;
        if(effect.GetProperty("kind").GetString()=="hot")
        {
            if(input.Rule.Hot is not{} hot||!healingPayloadStatuses.TryGetValue((input.Target,hot.StatusId),out var active)||active!=instance||
                transport is not ICombatPeriodicTransport periodic||periodic.PeriodicStatusState(source,input.Target,hot.StatusId)!=CombatPeriodicStatusState.Active)
                return ImmutableArray<CombatActorToken>.Empty;
        }
        return [input.Target];
    }
    private bool HealingPayloadEffectActive(CombatJobModelAction action,CombatActorToken target)=>
        healingPayloadRules.SingleOrDefault(r=>r.ActionId==action.ActionId)?.Hot is{} hot&&healingPayloadStatuses.TryGetValue((target,hot.StatusId),out var instance)&&
        !retiredHealingPayloads.Contains(instance)&&transport is ICombatPeriodicTransport native&&native.PeriodicStatusState(source,target,hot.StatusId)==CombatPeriodicStatusState.Active;
    private void ClearHealingPayloads()
    {
        foreach(var instance in healingPayloadInputs.Values.Select(i=>i.Instance).Distinct())RetireHealingPayload(instance);
        foreach(var input in areaHealingInputs.Values)RetireHealingPayload(input.Instance);
    }
}
