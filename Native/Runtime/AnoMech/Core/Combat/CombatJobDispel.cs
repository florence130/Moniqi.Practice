#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Numerics;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using FFXIVClientStructs.FFXIV.Client.Game;using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string,(CombatDispelRule Rule,CombatActorToken Target)> dispelInputs=[];
    public string? DispelReason{get;private set;}
    public int AppliedDispels{get;private set;}
    private void PrepareDispelInput(CombatJobModelAction skill,string sequence,IReadOnlyList<CombatActorToken> targets,IReadOnlyList<CombatActorToken> recipients,bool healing,CombatJobActionMetadata native,CombatActorState caster)
    {
        if(!skill.Dispel)return;
        var rule=CombatDispelRules.Embedded.Find(job,skill.ActionId,profile.Level)??throw new InvalidOperationException("Source dispel requires its versioned action identity.");
        if(!healing||targets.Count!=1||recipients.Count!=1||recipients[0]!=targets[0]||!native.HasTargetPermissions||!AbsoluteRecipientAllowed(native,caster,targets[0]))
            throw new InvalidOperationException("Dispel requires exactly its selected owned living friendly recipient and actual native permissions.");
        dispelInputs.Add(sequence,(rule,targets[0]));
    }
    private bool ApplyDispel(JsonElement emitted)
    {
        var payload=emitted.GetProperty("args")[0];var origin=Origin(emitted)??throw new InvalidOperationException("Dispel lost original input identity.");
        if(!dispelInputs.Remove(origin,out var input))return false;
        var contract=payload.GetProperty("dispel");
        if(payload.GetProperty("skill").GetString()!=input.Rule.ActionKey||payload.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId||contract.GetProperty("profile").GetString()!=CombatDispelRules.Profile||contract.GetProperty("maximumRemovals").GetInt32()!=1||!inputActions.TryGetValue(origin,out var key)||key!=input.Rule.ActionKey)
            throw new InvalidOperationException("Dispel event differs from its versioned frozen input.");
        if(!SameRecipientLife(origin,input.Target)||!transport.TryRead(source,out var caster,out _)||caster is not{Alive:true}||metadata(input.Rule.ActionId) is not{} action||!AbsoluteRecipientAllowed(action,caster,input.Target)||!transport.TryRead(input.Target,out var recipient,out _)||recipient==null||
            Vector3.Distance(caster.Position,recipient.Position)>action.EffectiveRange+caster.HitboxRadius+recipient.HitboxRadius)
        {DispelReason="The frozen dispel recipient expired, died or lost eligibility before application.";CancelledTargets++;return false;}
        if (transport is OwnedWorldCombatTransport && Plugin.Game?.Mode == Game.SessionMode.Peer)
            return ReleaseStatusInput(origin,input.Rule.ActionId,input.Target);
        string reason="Owned dispel native confirmation is unavailable.";CombatDispelPlan? plan=null;var nativeTransport=transport as ICombatDispelTransport;
        if(nativeTransport!=null)plan=nativeTransport.PrepareDispel(source,input.Target,input.Rule.ActionId,CombatDispelRules.Embedded,out reason);
        DispelReason=nativeTransport==null?"Owned dispel native confirmation is unavailable.":reason;
        if(plan==null){ReleaseStatusInput(origin,input.Rule.ActionId,input.Target);return false;}
        uint response=0;var started=false;
        try
        {
            started=true;response=EmitInputEffect(origin, source,new(input.Rule.ActionId,ActionType.Action,0,(ushort)input.Rule.ActionId,0,0,caster.Rotation,caster.Position,
                AnimationTarget:new GameObjectId{Id=input.Target.GameObjectId},Targets:[new(new GameObjectId{Id=input.Target.GameObjectId},[ActionEffectEntry.ActionMarker(input.Rule.ActionId)])],SourceSequence:NativeSequence(emitted,false)));
            if(response==0)throw new InvalidOperationException("Dispel native response was not emitted.");
            var confirmed=nativeTransport!.CommitDispel(plan,response);
            var result=new CombatResolutionResult(plan.ExecutionId,"applied","Confirmed removal of one exact removable detrimental effect; HP unchanged.",0,0,recipient.Health,recipient.Health,response,true,CombatDispelRules.Profile,"status-native-unvalidated",false,input.Rule.ActionId,source.EntityId,input.Target.EntityId,
                new Dictionary<string,decimal>{{"removedStatus",confirmed.StatusId},{"originalProvider",confirmed.ProviderGameObjectId},{"originalRevision",confirmed.OriginalRevision}});
            releasedSequences.Add(origin);DispelReason="Removed one confirmed detrimental effect with its original provider identity.";AppliedDispels++;completed(result);PublishConfirmedAction(payload,result,false,false);ConfirmNativeInput(origin,payload.GetProperty("applicationTime").GetDouble());return true;
        }
        catch(Exception error){completed(new(plan.ExecutionId,started?"partial":"failed","Dispel stopped without replay: "+error.Message,GlobalSequence:response,ResponseEmissionStarted:started,FormulaRevision:CombatDispelRules.Profile,ActionId:input.Rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:input.Target.EntityId));throw;}
        finally{nativeTransport!.AbandonDispel(plan);}
    }
}
