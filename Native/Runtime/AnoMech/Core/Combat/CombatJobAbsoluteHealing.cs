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
    private readonly Dictionary<string,(CombatAbsoluteHealingRule Rule,CombatActorToken Target)> absoluteInputs=[];
    private string[]? absoluteHealingKeys;
    internal IReadOnlyList<CombatJobModelAction> AbsoluteHealingActions()
    {
        absoluteHealingKeys ??= CombatAbsoluteHealingRules.Embedded.Rules
            .Where(rule => rule.Job == job && profile.Level >= rule.MinimumLevel)
            .Select(rule => rule.ActionKey).ToArray();
        return SupportActions(absoluteHealingKeys);
    }

    private bool AbsoluteRecipientAllowed(CombatJobActionMetadata action,CombatActorState caster,CombatActorToken token)
    {
        if(!transport.TryRead(token,out var target,out _)||target is not{Alive:true,Targetable:true,MaxHealth:>0}||
            caster.Hostile!=target.Hostile||target.Health>target.MaxHealth)return false;
        return !action.HasTargetPermissions||(token==source?action.CanTargetSelf:target.PartyMember?action.CanTargetParty:action.CanTargetAlly);
    }
    private void ValidateAbsoluteTargets()
    {
        if (absoluteInputs.Count == 0) return;
        foreach(var input in absoluteInputs.ToArray())
        {
            if(transport.TryRead(source,out var actor,out _)&&actor is{Alive:true}&&
                metadata(input.Value.Rule.ActionId) is{} action&&AbsoluteRecipientAllowed(action,actor,input.Value.Target))continue;
            absoluteInputs.Remove(input.Key);cancelledInputs.Add(input.Key);CancelledTargets++;
        }
    }
    private bool ApplyAbsoluteHealing(JsonElement emitted)
    {
        var payload=emitted.GetProperty("args")[0];
        var origin=Origin(emitted)??throw new InvalidOperationException("Absolute healing lost its original input.");
        if(!absoluteInputs.Remove(origin,out var input))return false;
        var rule=input.Rule;var contract=payload.GetProperty("absoluteHealing");
        if(payload.GetProperty("skill").GetString()!=rule.ActionKey||payload.GetProperty("actionId").GetUInt32()!=rule.ActionId||
            contract.GetProperty("profile").GetString()!=CombatAbsoluteHealingRules.Profile||contract.GetProperty("mode").GetString()!=rule.Mode||
            !inputActions.TryGetValue(origin,out var original)||original!=rule.ActionKey)
            throw new InvalidOperationException("Absolute healing event differs from its frozen versioned input.");
        if(!transport.IsFrameworkThread||!transport.Ready)throw new InvalidOperationException("Absolute healing requires a ready Framework native transport.");
        if(!SameRecipientLife(origin,input.Target)||!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true}||actor.LocalPlayer!=localPlayer||
            metadata(rule.ActionId) is not{} action||!AbsoluteRecipientAllowed(action,actor,input.Target)||
            !transport.TryRead(input.Target,out var recipient,out _)||recipient==null||
            Vector3.Distance(actor.Position,recipient.Position)>action.EffectiveRange+actor.HitboxRadius+recipient.HitboxRadius)
        {CancelledTargets++;return false;}
        var amount=recipient.MaxHealth-recipient.Health;
        if(amount>0xFFFFFF)throw new InvalidOperationException("Absolute healing exceeds the reviewed native 24-bit encoding.");
        var execution=Guid.NewGuid();uint response=0;var started=false;
        try
        {
            started=true;
            response=EmitInputEffect(origin, source,new(rule.ActionId,ActionType.Action,0,(ushort)rule.ActionId,0,0,actor.Rotation,actor.Position,
                AnimationTarget:new GameObjectId{Id=input.Target.GameObjectId},
                Targets:[new(new GameObjectId{Id=input.Target.GameObjectId},[ActionEffectEntry.Healing(amount),ActionEffectEntry.ActionMarker(rule.ActionId)])],
                SourceSequence:NativeSequence(emitted,false)));
            if(response==0)throw new InvalidOperationException("Absolute healing native response was not emitted.");
            var delta=transport.ApplyHealing(input.Target,amount);
            if(delta!=amount||!transport.TryRead(input.Target,out var after,out _)||after?.Health!=recipient.MaxHealth||after.MaxHealth!=recipient.MaxHealth)
                throw new InvalidOperationException("Absolute healing HP application differs from its application-time maximum.");
            transport.Confirm(input.Target,response,0,recipient.MaxHealth);
            if(!transport.TryRead(input.Target,out after,out _)||after?.Health!=recipient.MaxHealth||after.MaxHealth!=recipient.MaxHealth)
                throw new InvalidOperationException("Absolute healing final native HP confirmation was not readable.");
            var receipt=new CombatResolutionResult(execution,"applied","Absolute healing restored the selected target to its application-time maximum.",
                amount,delta,recipient.Health,recipient.MaxHealth,response,true,CombatAbsoluteHealingRules.Profile,"absolute-hp-rule-native-unvalidated",false,
                rule.ActionId,source.EntityId,input.Target.EntityId,
                new Dictionary<string,decimal>{{"applicationMaxHealth",recipient.MaxHealth},{"applicationMissingHealth",amount}});
            ConfirmHealingFeedback(receipt,input.Target);PublishConfirmedAction(payload,receipt,true,false);completed(receipt);
            ConfirmNativeInput(origin,payload.GetProperty("applicationTime").GetDouble());return true;
        }
        catch(Exception error)
        {
            completed(new(execution,started?"partial":"failed","Absolute healing stopped without replay: "+error.Message,
                GlobalSequence:response,ResponseEmissionStarted:started,FormulaRevision:CombatAbsoluteHealingRules.Profile,
                ActionId:rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:input.Target.EntityId));throw;
        }
    }
}
