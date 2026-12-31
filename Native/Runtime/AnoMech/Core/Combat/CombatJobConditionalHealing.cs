#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record ConditionalBinding(CombatConditionalHealingRule Rule,string Origin,string Instance,CombatActorToken Target,double End)
    {
        public bool Finished { get; set; }
    }
    private readonly Dictionary<string,(CombatConditionalHealingRule Rule,CombatActorToken Target)> conditionalInputs=[];
    private readonly Dictionary<string,ConditionalBinding> conditionalBindings=[];
    private readonly HashSet<string> retiredConditionalBindings=[];
    private readonly Dictionary<(Guid Receipt,string Instance),CombatConfirmedIncomingDamage> conditionalReceipts=[];
    private readonly Dictionary<string,(CombatActorToken Target,ushort[] Statuses)> conditionalCompanions=[];
    private bool applyingConditionalHealing;
    public string? ConditionalHealingReason{get;private set;}
    public bool OwnsIncomingRecipient(CombatActorToken target) => source == target || HasConditionalRecipient(target) ||
        cosmos?.Damage.ContainsKey(target) == true;

    internal bool HasConditionalRecipient(CombatActorToken target)
    {
        foreach (var binding in conditionalBindings.Values)
            if (binding.Target == target && !retiredConditionalBindings.Contains(binding.Instance)) return true;
        return false;
    }
    internal bool AwaitingExcogitation(CombatActorToken target) => conditionalInputs.Any(input =>
        input.Value.Rule.ActionId == 7434 && input.Value.Target == target && !pendingInputs.Contains(input.Key));

    private void ApplyConditionalHealing()
    {
        if(applyingConditionalHealing||Faulted||!snapshot.TryGetProperty("conditionalHeals",out var effects))return;
        applyingConditionalHealing=true;
        try
        {
            foreach(var effect in effects.EnumerateArray().ToArray())
            {
                var origin=effect.GetProperty("origin").GetString()!;
                var instance=effect.GetProperty("instance").GetString()!;
                if(effect.GetProperty("retired").GetBoolean()||effect.GetProperty("finished").GetBoolean())
                {
                    if (conditionalBindings.TryGetValue(instance, out var prior))
                        CloseConditionalBinding(prior, effect.GetProperty("finished").GetBoolean() && !effect.GetProperty("retired").GetBoolean());
                    continue;
                }
                if(conditionalBindings.ContainsKey(instance)||!conditionalInputs.TryGetValue(origin,out var pending)||pendingInputs.Contains(origin))continue;
                if(transport is not ICombatConditionalHealingTransport status)throw new InvalidOperationException("Conditional healing requires owned native status and health presentation.");
                if(previousLifeInputs.Contains(origin)||!SameRecipientLife(origin,pending.Target)||
                    !transport.TryRead(source,out var owner,out _)||owner is not{Alive:true}||
                    !transport.TryRead(pending.Target,out var target,out _)||target is not{Alive:true,Hostile:false})
                {dispatch(new{op="retireConditionalHeal",id,instance,origin});conditionalInputs.Remove(origin);continue;}
                var end=effect.GetProperty("end").GetDouble();var remaining=end-snapshot.GetProperty("time").GetDouble();
                if(remaining<=0)throw new InvalidOperationException("Conditional source application expired before native release.");
                if(!status.CanAttachHealingStatus(source,pending.Target,pending.Rule.StatusId,out var reason))throw new InvalidOperationException(reason);
                var companions=effect.GetProperty("companions").EnumerateArray().Select(c=>(Status:c.GetProperty("statusId").GetUInt16(),End:c.GetProperty("end").GetDouble())).ToArray();
                foreach(var companion in companions)
                    if(pending.Rule.Companions?.Any(c=>c.StatusId==companion.Status)!=true||
                        !status.CanAttachHealingStatus(source,pending.Target,companion.Status,out reason))throw new InvalidOperationException(reason);
                if(!ReleaseStatusInput(origin,pending.Rule.ActionId,pending.Target))throw new InvalidOperationException(Failure??"Conditional input response failed.");
                if(!status.AttachHealingStatus(source,pending.Target,pending.Rule.StatusId,(float)remaining))throw new InvalidOperationException("Conditional native status was not registered.");
                conditionalCompanions.Add(instance,(pending.Target,companions.Select(c=>c.Status).ToArray()));
                foreach(var companion in companions)
                {
                    var duration=companion.End-snapshot.GetProperty("time").GetDouble();
                    if(duration>0&&!status.AttachHealingStatus(source,pending.Target,companion.Status,(float)duration))
                        throw new InvalidOperationException("Conditional companion status was not registered.");
                }
                conditionalBindings.Add(instance,new(pending.Rule,origin,instance,pending.Target,end));conditionalInputs.Remove(origin);
                if(!transport.TryRead(pending.Target,out target,out _)||target==null)throw new InvalidOperationException("Conditional target changed after native confirmation.");
                var confirmed=dispatch(new{op="confirmConditionalHeal",id,instance,origin,health=target.Health,maximum=target.MaxHealth});
                if(!confirmed.GetProperty("confirmed").GetBoolean())throw new InvalidOperationException("Conditional source confirmation failed.");
                ConditionalHealingReason="Attached to the native-confirmed selected target; original source clock owns trigger and expiry.";
                ReadState(confirmed.GetProperty("state"));
                if(confirmed.GetProperty("triggered").GetBoolean())
                    CloseConditionalBinding(conditionalBindings[instance], finished: true);
            }
        }
        catch(Exception error){Faulted=true;Failure=ConditionalHealingReason=error.Message;throw;}
        finally{applyingConditionalHealing=false;}
    }
    private void CloseConditionalBinding(ConditionalBinding binding, bool finished)
    {
        if (!retiredConditionalBindings.Add(binding.Instance)) return;
        binding.Finished = finished;
        if (SameRecipientLife(binding.Origin, binding.Target) && transport is ICombatPeriodicTransport statuses)
            statuses.RemovePeriodicStatus(source, binding.Target, binding.Rule.StatusId);
    }

    private void ValidateConditionalTargets()
    {
        foreach(var pair in conditionalInputs.ToArray())
            if(!SameRecipientLife(pair.Key,pair.Value.Target)||!transport.TryRead(pair.Value.Target,out var recipient,out _)||recipient is not{Alive:true,Hostile:false})
            {
                dispatch(new{op="retireConditionalInput",id,sequence=pair.Key});conditionalInputs.Remove(pair.Key);statusInputs.Remove(pair.Key);
                RetireUnreleasedInput(pair.Key);
            }
        foreach(var pair in conditionalCompanions.ToArray())
            if (conditionalBindings.TryGetValue(pair.Key, out var owner) && !SameRecipientLife(owner.Origin, pair.Value.Target))
                conditionalCompanions.Remove(pair.Key);
            else if(!transport.TryRead(pair.Value.Target,out var actor,out _)||actor is not{Alive:true})
            {
                if(transport is ICombatPeriodicTransport statuses)foreach(var status in pair.Value.Statuses)statuses.RemovePeriodicStatus(source,pair.Value.Target,status);
                conditionalCompanions.Remove(pair.Key);
            }
        foreach(var binding in conditionalBindings.Values.Where(b=>!retiredConditionalBindings.Contains(b.Instance)).ToArray())
        {
            var state=transport is ICombatPeriodicTransport statuses?statuses.PeriodicStatusState(source,binding.Target,binding.Rule.StatusId):CombatPeriodicStatusState.Missing;
            if(SameRecipientLife(binding.Origin,binding.Target)&&transport.TryRead(binding.Target,out var target,out _)&&target is{Alive:true}&&
                state is CombatPeriodicStatusState.Active or CombatPeriodicStatusState.Expired)continue;
            CloseConditionalBinding(binding, finished: false);
            dispatch(new{op="retireConditionalHeal",id,instance=binding.Instance,origin=binding.Origin});
        }
    }
    public bool ObserveConditionalIncomingDamage(CombatConfirmedIncomingDamage receipt,double sourceEventTime)
    {
        Guard();
        var clock=snapshot.GetProperty("time").GetDouble();
        if(receipt.Protected||receipt.HealthDamage==0||receipt.ReceiptId==Guid.Empty||receipt.ExecutionId==Guid.Empty||receipt.GlobalSequence==0||receipt.MaxHealth==0||
            receipt.Source.WorldId!=source.WorldId||receipt.Source.Generation!=source.Generation||
            !double.IsFinite(sourceEventTime)||sourceEventTime<clock||sourceEventTime>clock+30)return false;
        var accepted=false;
        foreach(var binding in conditionalBindings.Values.Where(b=>b.Target==receipt.Target&&!retiredConditionalBindings.Contains(b.Instance)).ToArray())
        {
            if(receipt.HealthAfter==0 || !SameRecipientLife(binding.Origin, binding.Target))
            {
                CloseConditionalBinding(binding, finished: false);
                dispatch(new{op="retireConditionalHeal",id,instance=binding.Instance,origin=binding.Origin});
                accepted=true;continue;
            }
            if(!transport.TryRead(binding.Target,out var current,out _)||current is not{Alive:true})continue;
            var key=(receipt.ReceiptId,binding.Instance);
            if(conditionalReceipts.TryGetValue(key,out var prior))
            {if(prior!=receipt)throw new InvalidOperationException("Conditional incoming receipt changed its frozen payload.");continue;}
            if(conditionalReceipts.Count>=16384)throw new InvalidOperationException("Conditional receipt retention capacity reached.");
            conditionalReceipts.Add(key,receipt);
            try
            {
                var result=dispatch(new{op="conditionalDamage",id,instance=binding.Instance,origin=binding.Origin,
                    receipt=receipt.ReceiptId.ToString("N"),time=sourceEventTime,health=receipt.HealthAfter,maximum=receipt.MaxHealth});
                accepted|=result.GetProperty("observed").GetBoolean();ReadState(result.GetProperty("state"));
            }
            catch(Exception error){Faulted=true;Failure=ConditionalHealingReason=error.Message;throw;}
        }
        return accepted;
    }
    private bool StaleConditionalEvent(JsonElement emitted)
    {
        if (!emitted.GetProperty("args")[0].TryGetProperty("conditionalEffect", out var effect) ||
            effect.ValueKind != JsonValueKind.Object ||
            !conditionalBindings.TryGetValue(effect.GetProperty("instance").GetString()!, out var binding) ||
            binding.Origin != effect.GetProperty("origin").GetString()) return false;
        return !SameRecipientLife(binding.Origin, binding.Target) ||
            !binding.Finished && retiredConditionalBindings.Contains(binding.Instance);
    }
    private ConditionalBinding? ConditionalEvent(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];
        if(!potency.TryGetProperty("conditionalEffect",out var effect)||effect.ValueKind!=JsonValueKind.Object)return null;
        var instance=effect.GetProperty("instance").GetString()!;
        if(!conditionalBindings.TryGetValue(instance,out var binding)||binding.Origin!=effect.GetProperty("origin").GetString()||retiredConditionalBindings.Contains(instance) && !binding.Finished)
            throw new InvalidOperationException("Conditional heal lost its confirmed target attachment.");
        return binding;
    }
    private void ClearConditionalHealing()
    {
        if(transport is ICombatPeriodicTransport statuses)
        {
            foreach(var binding in conditionalBindings.Values)statuses.RemovePeriodicStatus(source,binding.Target,binding.Rule.StatusId);
            foreach(var companion in conditionalCompanions.Values)foreach(var status in companion.Statuses)statuses.RemovePeriodicStatus(source,companion.Target,status);
        }
        conditionalCompanions.Clear();
        conditionalInputs.Clear();conditionalBindings.Clear();conditionalReceipts.Clear();retiredConditionalBindings.Clear();
    }
}
