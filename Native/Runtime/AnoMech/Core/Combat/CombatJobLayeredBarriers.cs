#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record LayeredBinding(CombatLayeredBarrierRule Rule,CombatActorToken Target,Guid Execution,uint Amount,int Stacks,double NativeEnd,bool Active);
    private readonly Dictionary<string,CombatActorToken[]> layeredInputTargets=[];
    private readonly Dictionary<string,LayeredBinding> layeredBindings=[];
    private readonly Dictionary<string,CombatConfirmedShieldBreak> layeredRenewals=[];
    private readonly Dictionary<Guid,CombatConfirmedShieldBreak> layeredBreaks=[];
    private bool applyingLayered;
    public string? LayeredBarrierReason{get;private set;}
    private object[]? PrepareLayeredRecipients(CombatJobModelAction skill,string sequence,bool healing,IReadOnlyList<CombatActorToken> targets)
    {
        if(CombatLayeredBarrierRules.Embedded.Find(job,skill.ActionId,profile.Level) is not{} rule)return null;
        if(!healing||transport is not ICombatLayeredBarrierTransport layered||!rule.PartyArea&&targets.Count!=1||
            targets.Any(t=>!transport.TryRead(t,out var actor,out _)||actor is not{Alive:true,PartyMember:true,Hostile:false}))
            throw new InvalidOperationException("Layered shields require frozen self/party recipients and an exact native barrier transport.");
        layeredInputTargets.Add(sequence,targets.ToArray());
        return targets.Select(target=>{var mods=layered.ReadLayeredModifiers(target);return (object)new{target=target.InstanceId.ToString("N"),krasis=mods.Krasis,autophysis=mods.Autophysis};}).ToArray();
    }
    private CombatActorToken LayeredTarget(JsonElement row)
    {
        var origin=row.GetProperty("origin").GetString()!;var target=row.GetProperty("target").GetString();
        return layeredInputTargets.TryGetValue(origin,out var targets)?targets.Single(t=>t.InstanceId.ToString("N")==target):
            throw new InvalidOperationException("Layered source grant lost its accepted recipient identities.");
    }
    private void RetireLayered(string instance,CombatActorToken target)
    {
        if(layeredBindings.Remove(instance,out var binding)&&transport is ICombatLayeredBarrierTransport native)
            native.RetireLayeredBarrier(source,target,binding.Execution,binding.Rule.Status,binding.Rule.CounterStatus);
        layeredRenewals.Remove(instance);
        var result=dispatch(new{op="retireLayer",id,instance,target=target.InstanceId.ToString("N")});
        snapshot=result.GetProperty("state").Clone();
    }
    private void ValidateLayeredTargets()
    {
        if (layeredInputTargets.Count == 0 && layeredBindings.Count == 0) return;
        if(transport is not ICombatLayeredBarrierTransport native)return;
        var alive=transport.TryRead(source,out var owner,out _)&&owner is{Alive:true};
        foreach(var (origin,targets) in layeredInputTargets)
            foreach(var target in targets)
                if(!alive||!transport.TryRead(target,out var recipient,out _)||recipient is not{Alive:true,PartyMember:true})
                    RetireLayered("layered:"+origin+":"+target.InstanceId.ToString("N"),target);
        foreach(var (instance,binding) in layeredBindings.ToArray())
        {
            if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true}||!transport.TryRead(binding.Target,out var target,out _)||target is not{Alive:true,PartyMember:true})
            {RetireLayered(instance,binding.Target);continue;}
            if(native.LayeredWorldTime>=binding.NativeEnd)continue;
            if(binding.Active&&!native.LayeredBarrierCurrent(source,binding.Target,binding.Execution,binding.Rule.Status)||
                !native.LayeredCounterCurrent(source,binding.Target,binding.Rule.CounterStatus,binding.Stacks))RetireLayered(instance,binding.Target);
        }
    }
    private void ApplyLayeredBarriers()
    {
        if(applyingLayered||Faulted||transport is not ICombatLayeredBarrierTransport native||!snapshot.TryGetProperty("layeredShields",out var rows))return;
        applyingLayered=true;
        try
        {
            var grants=rows.EnumerateArray().Select(r=>r.Clone()).ToArray();
            foreach(var row in grants.Where(r=>r.GetProperty("remaining").GetDouble()<=0))RetireLayered(row.GetProperty("instance").GetString()!,LayeredTarget(row));
            foreach(var group in grants.Where(r=>r.GetProperty("pending").GetBoolean()&&r.GetProperty("remaining").GetDouble()>0&&
                r.GetProperty("layer").GetInt32()==0&&!pendingInputs.Contains(r.GetProperty("origin").GetString()!)).GroupBy(r=>r.GetProperty("origin").GetString()!))
                ApplyInitialLayeredGroup(group.Key,group.ToArray(),native);
            foreach(var row in grants.Where(r=>r.GetProperty("remaining").GetDouble()>0&&r.GetProperty("layer").GetInt32()>0))
            {
                var instance=row.GetProperty("instance").GetString()!;
                var origin=row.GetProperty("origin").GetString()!;
                var recipient=LayeredTarget(row);
                if(previousLifeInputs.Contains(origin)||!SameRecipientLife(origin,recipient))
                {RetireLayered(instance,recipient);continue;}
                if(!row.GetProperty("pending").GetBoolean())
                {if(layeredBindings.TryGetValue(instance,out var old))layeredBindings[instance]=old with{Active=row.GetProperty("barrierActive").GetBoolean(),Stacks=row.GetProperty("stacks").GetInt32()};continue;}
                if(!layeredRenewals.Remove(instance,out var proof))throw new InvalidOperationException("Layer replenishment has no matching confirmed native break.");
                var plan=PrepareLayer(row,native,proof,out var reason);
                if (plan == null)
                {
                    RejectedBarriers++; LayeredBarrierReason = reason;
                    RetireLayered(instance, recipient);
                    continue;
                }
                var committed=native.CommitLayeredBarrier(plan,null);
                if(committed.State!="registered")throw new InvalidOperationException(committed.Reason);
                ConfirmLayer(row,plan,native);AppliedBarriers++;LayeredBarrierReason=committed.Reason;
            }
        }
        catch(Exception error){Faulted=true;Failure=LayeredBarrierReason=error.Message;}
        finally{applyingLayered=false;}
    }
    private CombatNativeLayeredBarrierPlan? PrepareLayer(JsonElement row,ICombatLayeredBarrierTransport native,CombatConfirmedShieldBreak? renewal,out string reason)
    {
        if(row.GetProperty("profile").GetString()!=CombatLayeredBarrierRules.Profile)throw new InvalidOperationException("Layered source profile differs from native effect rules.");
        var target=LayeredTarget(row);var action=row.GetProperty("actionId").GetUInt32();
        var rule=CombatLayeredBarrierRules.Embedded.Find(job,action,profile.Level)??throw new InvalidOperationException("Layered source action has no current native rule.");
        var baseline=CombatSourceHealingCalculator.Calculate(row.GetProperty("base").GetInt32(),NumericProfileAt(row,out _));
        if(!baseline.Supported)throw new InvalidOperationException(baseline.Reason);
        var amount=decimal.Floor(baseline.Baseline*row.GetProperty("shieldPotency").GetDecimal()/row.GetProperty("base").GetInt32());
        if(amount is <=0 or >uint.MaxValue)throw new InvalidOperationException("Source shield potency is outside the retained HP normalization.");
        return native.PrepareLayeredBarrier(source,target,job,action,profile.Level,(uint)amount,row.GetProperty("stacks").GetInt32(),
            row.GetProperty("remaining").GetDouble(),Guid.NewGuid(),renewal,out reason);
    }
    private void ApplyInitialLayeredGroup(string origin,JsonElement[] rows,ICombatLayeredBarrierTransport native)
    {
        if(releasedSequences.Contains(origin))return;
        if(previousLifeInputs.Contains(origin)||!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true})
        {foreach(var row in rows)RetireLayered(row.GetProperty("instance").GetString()!,LayeredTarget(row));return;}
        var actionId=rows[0].GetProperty("actionId").GetUInt32();var metadata=this.metadata(actionId)??throw new InvalidOperationException("Layered native metadata missing.");
        var area=CombatLayeredBarrierRules.Embedded.Find(job,actionId,profile.Level)!.PartyArea;
        var selected=new List<(JsonElement Row,CombatActorState Target,CombatNativeLayeredBarrierPlan? Plan,string Reason)>();
        foreach(var row in rows)
        {
            var token=LayeredTarget(row);
            if(!SameRecipientLife(origin,token)||!transport.TryRead(token,out var target,out _)||target is not{Alive:true,PartyMember:true,Hostile:false}||
                !(ProtectionRecipient(origin, actionId, token) ??
                    Vector3.Distance(actor.Position,target.Position)<=metadata.EffectiveRange+actor.HitboxRadius+target.HitboxRadius))
            {RetireLayered(row.GetProperty("instance").GetString()!,token);CancelledTargets++;continue;}
            var plan=PrepareLayer(row,native,null,out var reason);selected.Add((row,target,plan,reason));
        }
        if(selected.Count==0)return;
        var targets=selected.Select(s=>new ActionEffectTarget(new GameObjectId{Id=s.Target.Token.GameObjectId},[ActionEffectEntry.ActionMarker(actionId)])).ToArray();
        var request=localPlayer&&nativeSequences.TryGetValue(origin,out var input)?input:(ushort)0;
        releasedSequences.Add(origin);
        var response=EmitInputEffect(origin, source,new(actionId,ActionType.Action,0,(ushort)actionId,0,0,actor.Rotation,actor.Position,
            AnimationTarget:area?new GameObjectId{Id=source.GameObjectId}:targets[0].Id,Targets:targets,SourceSequence:request));
        if(response==0)throw new InvalidOperationException("Initial layered native response was not emitted.");
        for(byte index=0;index<selected.Count;index++)
        {
            var item=selected[index];transport.Confirm(item.Target.Token,response,index,item.Target.Health);
            if(!transport.TryRead(item.Target.Token,out var after,out _)||after?.Health!=item.Target.Health)throw new InvalidOperationException("Layered native confirmation changed HP.");
            if(item.Plan==null)
            {
                RejectedBarriers++;LayeredBarrierReason=item.Reason;RetireLayered(item.Row.GetProperty("instance").GetString()!,item.Target.Token);
                completed(new(Guid.NewGuid(),"rejected",item.Reason,GlobalSequence:response,ResponseEmissionStarted:true,ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:item.Target.Token.EntityId));continue;
            }
            var receipt=new CombatResolutionResult(item.Plan.Execution,"applied","Initial source pure barrier release confirmed with unchanged HP.",
                HealthBefore:item.Target.Health,HealthAfter:item.Target.Health,GlobalSequence:response,ResponseEmissionStarted:true,
                FormulaRevision:CombatLayeredBarrierRules.Profile,Calibration:"source-layered-barrier-reference-unvalidated",ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:item.Target.Token.EntityId);
            var committed=native.CommitLayeredBarrier(item.Plan,receipt);
            if(committed.State!="registered")throw new InvalidOperationException(committed.Reason);
            ConfirmLayer(item.Row,item.Plan,native);AppliedBarriers++;AppliedEvents++;LayeredBarrierReason=committed.Reason;
            completed(receipt with{ShieldRemaining=committed.Amount});
        }
        ConfirmNativeInput(origin,rows[0].GetProperty("start").GetDouble());
    }
    private void ConfirmLayer(JsonElement row,CombatNativeLayeredBarrierPlan plan,ICombatLayeredBarrierTransport native)
    {
        var instance=row.GetProperty("instance").GetString()!;var rule=CombatLayeredBarrierRules.Embedded.Find(job,plan.Rule.ActionId,profile.Level)!;
        layeredBindings[instance]=new(rule,plan.Target,plan.Execution,plan.Amount,plan.Stacks,plan.Expires,true);
        var reply=dispatch(new{op="confirmLayer",id,instance,target=plan.Target.InstanceId.ToString("N"),layer=row.GetProperty("layer").GetInt32(),execution=plan.Execution.ToString("N")});
        ReadState(reply.GetProperty("state"));
    }
    private bool ObserveLayeredBreak(CombatConfirmedShieldBreak receipt,double? sourceEventTime)
    {
        if(layeredBreaks.TryGetValue(receipt.ReceiptId,out var prior))
        {if(prior!=receipt)throw new InvalidOperationException("A layer break receipt changed identity.");return false;}
        var binding=layeredBindings.SingleOrDefault(pair=>pair.Value.Target==receipt.Target&&pair.Value.Execution==receipt.OriginalBarrierExecution&&pair.Value.Rule.Status==receipt.StatusId);
        if(binding.Key==null||receipt.Absorbed>binding.Value.Amount)return false;
        if(sourceEventTime is not{} time||!double.IsFinite(time))throw new InvalidOperationException("Layer break requires its translated source event time.");
        layeredBreaks.Add(receipt.ReceiptId,receipt);layeredRenewals[binding.Key]=receipt;
        try
        {
            var reply=dispatch(new{op="breakLayer",id,instance=binding.Key,target=receipt.Target.InstanceId.ToString("N"),
                receipt=receipt.ReceiptId.ToString("N"),execution=receipt.OriginalBarrierExecution.ToString("N"),time});
            ConfirmedShieldBreaks++;var triggered=reply.GetProperty("triggered").GetBoolean();if(triggered)ShieldResourceCallbacks++;
            ReadState(reply.GetProperty("state"));return triggered&&!Faulted;
        }
        catch(Exception error){Faulted=true;Failure=LayeredBarrierReason=error.Message;throw;}
    }
    private CombatActorToken? LayeredHealingTarget(JsonElement emitted)
    {
        var payload=emitted.GetProperty("args")[0];
        if(!payload.TryGetProperty("layeredEffect",out var effect)||effect.ValueKind!=JsonValueKind.Object)return null;
        return layeredBindings.TryGetValue(effect.GetProperty("instance").GetString()!,out var binding)?binding.Target:
            throw new InvalidOperationException("Derived layered expiry lost its registered recipient.");
    }
    private void ClearLayeredBindings()
    {foreach(var pair in layeredBindings.ToArray())RetireLayered(pair.Key,pair.Value.Target);layeredInputTargets.Clear();layeredBreaks.Clear();layeredRenewals.Clear();}
}
