#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Numerics;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using FFXIVClientStructs.FFXIV.Client.Game;using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string,(CombatMaxHealthRule Rule,CombatActorToken Target)> vitalInputs=[];
    private readonly Dictionary<string,(CombatMaxHealthRule Rule,CombatActorToken Target)> vitalBindings=[];
    private readonly HashSet<string> roomVitalTimers = [];
    public string? VitalReason{get;private set;}public int AppliedVitalTransitions{get;private set;}
    private string? PrepareVitalInput(CombatJobModelAction skill,string sequence,IReadOnlyList<CombatActorToken> targets,IReadOnlyList<CombatActorToken> recipients,bool healing,CombatJobActionMetadata native,CombatActorState caster)
    {
        if(!skill.VitalState)return null;var rule=CombatMaxHealthRules.Embedded.Find(job,skill.ActionId,profile.Level)??throw new InvalidOperationException("Vital action requires a versioned native identity.");
        if(!healing||targets.Count!=1||recipients.Count!=1||targets[0]!=recipients[0]||rule.SelfOnly&&targets[0]!=source||!native.HasTargetPermissions||!AbsoluteRecipientAllowed(native,caster,targets[0])||!transport.TryRead(targets[0],out var target,out _)||target is not{PartyMember:true,Hostile:false})throw new InvalidOperationException("Vital action requires exactly its actual permitted self or selected party recipient.");
        vitalInputs.Add(sequence,(rule,targets[0]));return targets[0].InstanceId.ToString("N");
    }
    internal JsonElement CalculateVital(object request)
    {
        var body=JsonSerializer.SerializeToElement(request).EnumerateObject().ToDictionary(p=>p.Name,p=>(object)p.Value.Clone());body.Add("id",id);return dispatch(body);
    }
    private void RetiredVital(string instance)
    {vitalBindings.Remove(instance);dispatch(new{op="retireVital",id,instance});}
    private bool ApplyVitalApplication(JsonElement emitted)
    {
        var p=emitted.GetProperty("args")[0];var origin=Origin(emitted)??throw new InvalidOperationException("Vital effect lost original input identity.");if(!vitalInputs.Remove(origin,out var input))return false;var contract=p.GetProperty("vital");var instance=contract.GetProperty("instance").GetString()!;
        if(contract.GetProperty("profile").GetString()!=CombatMaxHealthRules.Profile||contract.GetProperty("statusId").GetUInt16()!=input.Rule.StatusId||contract.GetProperty("target").GetString()!=input.Target.InstanceId.ToString("N")||p.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId||p.GetProperty("skill").GetString()!=input.Rule.ActionKey||!inputActions.TryGetValue(origin,out var key)||key!=input.Rule.ActionKey)throw new InvalidOperationException("Vital effect differs from its frozen action or receiver identity.");
        if(!SameRecipientLife(origin,input.Target)||!transport.TryRead(source,out var from,out _)||from is not{Alive:true}||!transport.TryRead(input.Target,out var to,out _)||to is not{Alive:true}||metadata(input.Rule.ActionId) is not{} action||!AbsoluteRecipientAllowed(action,from,input.Target)||Vector3.Distance(from.Position,to.Position)>action.EffectiveRange+from.HitboxRadius+to.HitboxRadius)
        {VitalReason="Vital recipient no longer matches its original living owned target.";CancelledTargets++;return false;}
        if(transport is not ICombatVitalTransport native)throw new InvalidOperationException("Native vital transport is unavailable.");
        var execution=Guid.NewGuid();uint sequence=0;var started=false;
        try
        {
            started=true;sequence=EmitInputEffect(origin, source,new(input.Rule.ActionId,ActionType.Action,0,(ushort)input.Rule.ActionId,0,0,from.Rotation,from.Position,AnimationTarget:new GameObjectId{Id=input.Target.GameObjectId},Targets:[new(new GameObjectId{Id=input.Target.GameObjectId},[ActionEffectEntry.ActionMarker(input.Rule.ActionId)])],SourceSequence:NativeSequence(emitted,false)));
            if(sequence==0)throw new InvalidOperationException("Vital native marker was not emitted.");
            if (transport is OwnedWorldCombatTransport { ForwardRoomVital: { } forward })
            {
                if (!forward(new(execution, source, input.Target, input.Rule, contract.GetProperty("remaining").GetDouble())))
                    throw new CombatVitalPreflightRejected("The room no longer owns this vital application.");
                // The source owns the cooldown and the original native response. Only the
                // shared recipient can combine this grant with another caster's active grant.
                transport.Confirm(input.Target, sequence, 0, to.Health);
                roomVitalTimers.Add(instance);
                releasedSequences.Add(origin);
                ConfirmNativeInput(origin, p.GetProperty("applicationTime").GetDouble());
                VitalReason = "Confirmed local release and submitted the original living recipient for shared HP settlement.";
                return true;
            }
            var plan=native.ApplyVital(source,input.Target,input.Rule,instance,contract.GetProperty("remaining").GetDouble(),profile.Level,sequence,CalculateVital,()=>RetiredVital(instance));
            transport.Confirm(input.Target,sequence,0,plan.Health);
            if(!transport.TryRead(input.Target,out var after,out _)||after?.Health!=plan.Health||after.MaxHealth!=plan.Maximum)throw new InvalidOperationException("Final vital HP/maximum confirmation differs from the source plan.");
            vitalBindings.Add(instance,(input.Rule,input.Target));releasedSequences.Add(origin);AppliedVitalTransitions++;VitalReason="Confirmed maximum HP and intrinsic recovery; overlap arithmetic remains the explicit versioned source reference.";
            var receipt=new CombatResolutionResult(execution,"applied",VitalReason,plan.NominalRecovery,plan.ActualRecovery,plan.BeforeHealth,plan.Health,sequence,true,CombatMaxHealthRules.Profile,"source-maxhp-reference-unvalidated",false,input.Rule.ActionId,source.EntityId,input.Target.EntityId,new Dictionary<string,decimal>{{"maximumBefore",plan.BeforeMaximum},{"maximumAfter",plan.Maximum}});
            ConfirmHealingFeedback(receipt,input.Target);completed(receipt);PublishConfirmedAction(p,receipt,false,false);ConfirmNativeInput(origin,p.GetProperty("applicationTime").GetDouble());
            if(plan.NominalRecovery>0&&transport is ICombatPeriodicTransport presentation)presentation.PresentPeriodicTick(input.Target,plan.NominalRecovery,true);return true;
        }
        catch(CombatVitalPreflightRejected rejection) when (sequence != 0)
        {
            // Only the release marker was sent. Retire the proposed effect and confirm unchanged HP once.
            RetiredVital(instance);
            if(!transport.TryRead(input.Target,out var unchanged,out _)||unchanged?.Health!=to.Health||unchanged.MaxHealth!=to.MaxHealth)throw;
            transport.Confirm(input.Target,sequence,0,to.Health);
            releasedSequences.Add(origin);
            VitalReason=rejection.Message;
            completed(new(execution,"rejected",VitalReason,GlobalSequence:sequence,ResponseEmissionStarted:true,FormulaRevision:CombatMaxHealthRules.Profile,ActionId:input.Rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:input.Target.EntityId));
            return false;
        }
        catch(Exception error){completed(new(execution,started?"partial":"failed","Vital transition stopped without replay: "+error.Message,GlobalSequence:sequence,ResponseEmissionStarted:started,FormulaRevision:CombatMaxHealthRules.Profile,ActionId:input.Rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:input.Target.EntityId));throw;}
    }
    private void SynchronizeVitalEffects()
    {
        if(transport is not ICombatVitalTransport native||!snapshot.TryGetProperty("vitals",out var states))return;
        if (roomVitalTimers.Count != 0)
            foreach (var instance in roomVitalTimers.ToArray())
                if (!states.EnumerateArray().Any(s => s.GetProperty("instance").GetString() == instance &&
                    s.GetProperty("active").GetBoolean() && s.GetProperty("remaining").GetDouble() > 0))
                {
                    roomVitalTimers.Remove(instance);
                    RetiredVital(instance);
                }
        foreach(var pair in vitalBindings.ToArray())
        {
            var state=states.EnumerateArray().SingleOrDefault(s=>s.GetProperty("instance").GetString()==pair.Key);
            if(state.ValueKind!=JsonValueKind.Object||!state.GetProperty("active").GetBoolean()||state.GetProperty("remaining").GetDouble()<=0||!native.VitalCurrent(source,pair.Value.Target,pair.Key,out _))native.RetireVital(source,pair.Key);
        }
    }
    private void ClearVitalEffects()
    {
        if(transport is ICombatVitalTransport native)foreach(var instance in vitalBindings.Keys.ToArray())native.RetireVital(source,instance);
        foreach (var instance in roomVitalTimers) RetiredVital(instance);
        roomVitalTimers.Clear();
        vitalInputs.Clear();
    }
}
