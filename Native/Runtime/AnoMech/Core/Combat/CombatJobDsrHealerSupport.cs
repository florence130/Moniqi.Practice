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
    public string? DsrHealerSupportProfile{get;}
    public string? DsrHealerSupportReason{get;private set;}
    private sealed record DsrBenisonBinding(CombatActorToken Target,Guid Execution,double Expires);
    private readonly Dictionary<string,CombatActorToken> dsrBenisonInputs=[];
    private readonly Dictionary<string,DsrBenisonBinding> dsrBenisonBindings=[];
    private readonly HashSet<string> retiredDsrBenisons=[];
    private bool applyingDsrBenison;
    private bool IsDsrBenison(CombatJobModelAction action)=>DsrHealerSupportProfile!=null&&action.ActionId==CombatDsrHealerSupportRules.BenisonAction;
    private object? PrepareDsrWhmInput(CombatJobModelAction skill,string sequence,bool healing,IReadOnlyList<CombatActorToken> targets,IReadOnlyList<CombatActorToken> recipients)
    {
        bool aquaveil = skill.ActionId == CombatDsrHealerSupportRules.AquaveilAction &&
            (DsrHealerSupportProfile != null || JobRotationProfile == CombatWhiteMageActionPolicy.Level100);
        if (!aquaveil && !IsDsrBenison(skill)) return null;
        if(!healing||targets.Count!=1||recipients.Count!=1||recipients[0]!=targets[0]||
            !transport.TryRead(targets[0],out var target,out _)||target is not{Alive:true,PartyMember:true,Hostile:false})
            throw new InvalidOperationException("White Mage support requires its original living party recipient.");
        if (aquaveil) return null;
        var mods=((ICombatDsrHealerSupportTransport)transport).ReadLayeredModifiers(targets[0]);
        dsrBenisonInputs.Add(sequence,targets[0]);
        return new{target=targets[0].InstanceId.ToString("N"),krasis=mods.Krasis,autophysis=mods.Autophysis};
    }
    private void RetireDsrBenisonInput(string origin)
    {
        if(!dsrBenisonInputs.TryGetValue(origin,out var target)||!retiredDsrBenisons.Add(origin))return;
        if(dsrBenisonBindings.Remove(origin,out var binding)&&transport is ICombatDsrHealerSupportTransport native)
            native.RetireLayeredBarrier(source,target,binding.Execution,CombatDsrHealerSupportRules.BenisonStatus,0);
        snapshot=dispatch(new{op="retireDsrBenison",id,instance="benison:"+origin,origin,target=target.InstanceId.ToString("N")}).GetProperty("state").Clone();
    }
    private void ValidateDsrBenisons()
    {
        if (dsrBenisonInputs.Count == 0) return;
        if(DsrHealerSupportProfile==null||transport is not ICombatDsrHealerSupportTransport native)return;
        var alive=transport.TryRead(source,out var caster,out _)&&caster is{Alive:true};
        foreach(var (origin,target) in dsrBenisonInputs)
        {
            if(retiredDsrBenisons.Contains(origin))continue;
            if(!alive||!transport.TryRead(target,out var recipient,out _)||recipient is not{Alive:true,PartyMember:true,Hostile:false})
            {RetireDsrBenisonInput(origin);continue;}
            if(dsrBenisonBindings.TryGetValue(origin,out var binding)&&
                (native.LayeredWorldTime>=binding.Expires||!native.LayeredBarrierCurrent(source,target,binding.Execution,CombatDsrHealerSupportRules.BenisonStatus)))
                RetireDsrBenisonInput(origin);
        }
    }
    private void ApplyDsrBenisons()
    {
        if(applyingDsrBenison||Faulted||DsrHealerSupportProfile==null||transport is not ICombatDsrHealerSupportTransport native||
            !snapshot.TryGetProperty("dsrBenisons",out var sourceRows))return;
        applyingDsrBenison=true;
        try
        {
            foreach(var row in sourceRows.EnumerateArray().Select(r=>r.Clone()).ToArray())
            {
                var origin=row.GetProperty("origin").GetString()!;
                if(!dsrBenisonInputs.TryGetValue(origin,out var token)||row.GetProperty("instance").GetString()!="benison:"+origin||
                    row.GetProperty("target").GetString()!=token.InstanceId.ToString("N")||row.GetProperty("profile").GetString()!=DsrHealerSupportProfile||
                    row.GetProperty("actionId").GetUInt32()!=CombatDsrHealerSupportRules.BenisonAction||row.GetProperty("statusId").GetUInt16()!=CombatDsrHealerSupportRules.BenisonStatus||
                    row.GetProperty("base").GetInt32()!=CombatDsrHealerSupportRules.BenisonPotency)
                    throw new InvalidOperationException("Benison original source grant lost its version, target or potency identity.");
                if(retiredDsrBenisons.Contains(origin)||cancelledInputs.Contains(origin)||previousLifeInputs.Contains(origin)||
                    !SameRecipientLife(origin,token)||row.GetProperty("remaining").GetDouble()<=0)
                {RetireDsrBenisonInput(origin);continue;}
                if(!row.GetProperty("pending").GetBoolean()||pendingInputs.Contains(origin)||releasedSequences.Contains(origin))continue;
                if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true}||!transport.TryRead(token,out var target,out _)||target is not{Alive:true,PartyMember:true,Hostile:false})
                {RetireDsrBenisonInput(origin);continue;}
                var action=metadata(CombatDsrHealerSupportRules.BenisonAction)??throw new InvalidOperationException("Benison native action metadata missing.");
                if(Vector3.Distance(actor.Position,target.Position)>action.EffectiveRange+actor.HitboxRadius+target.HitboxRadius)
                {CancelledTargets++;RetireDsrBenisonInput(origin);continue;}
                var baseline=CombatSourceHealingCalculator.Calculate(CombatDsrHealerSupportRules.BenisonPotency,NumericProfileAt(row,out _));
                if(!baseline.Supported)throw new InvalidOperationException(baseline.Reason);
                var amount=decimal.Floor(baseline.Baseline*row.GetProperty("shieldPotency").GetDecimal()/CombatDsrHealerSupportRules.BenisonPotency);
                if(amount is <=0 or >uint.MaxValue)throw new InvalidOperationException("Benison original potency is outside the retained HP normalization.");
                var plan=native.PrepareDsrBenison(source,token,DsrHealerSupportProfile,profile.Level,(uint)amount,row.GetProperty("remaining").GetDouble(),Guid.NewGuid(),out var reason);
                if(plan==null){RejectedBarriers++;DsrHealerSupportReason=reason;RetireDsrBenisonInput(origin);continue;}
                var request=localPlayer&&nativeSequences.TryGetValue(origin,out var input)?input:(ushort)0;
                releasedSequences.Add(origin);
                var response=EmitInputEffect(origin, source,new(CombatDsrHealerSupportRules.BenisonAction,ActionType.Action,0,(ushort)CombatDsrHealerSupportRules.BenisonAction,0,0,actor.Rotation,actor.Position,
                    AnimationTarget:new GameObjectId{Id=token.GameObjectId},Targets:[new(new GameObjectId{Id=token.GameObjectId},[ActionEffectEntry.ActionMarker(CombatDsrHealerSupportRules.BenisonAction)])],SourceSequence:request));
                if(response==0)throw new InvalidOperationException("Benison native original-action response was not emitted.");
                transport.Confirm(token,response,0,target.Health);
                if(!transport.TryRead(token,out var after,out _)||after?.Health!=target.Health)throw new InvalidOperationException("Benison native confirmation changed recipient HP.");
                var receipt=new CombatResolutionResult(plan.Execution,"applied","Original pure Benison release confirmed with unchanged HP.",HealthBefore:target.Health,HealthAfter:target.Health,
                    GlobalSequence:response,ResponseEmissionStarted:true,FormulaRevision:CombatDsrHealerSupportRules.Profile90,Calibration:"source-pure-barrier-reference;retail-unvalidated",
                    ActionId:CombatDsrHealerSupportRules.BenisonAction,SourceEntityId:source.EntityId,TargetEntityId:token.EntityId);
                var committed=native.CommitDsrBenison(plan,receipt);
                if(committed.State!="registered")throw new InvalidOperationException(committed.Reason);
                dsrBenisonBindings.Add(origin,new(token,plan.Execution,plan.Expires));
                var confirmed=dispatch(new{op="confirmDsrBenison",id,instance="benison:"+origin,origin,target=token.InstanceId.ToString("N"),execution=plan.Execution.ToString("N")});
                ReadState(confirmed.GetProperty("state"));
                ConfirmNativeInput(origin,row.GetProperty("start").GetDouble());AppliedBarriers++;AppliedEvents++;DsrHealerSupportReason=committed.Reason;
                completed(receipt with{ShieldRemaining=committed.Amount});
            }
        }
        catch(Exception error){Faulted=true;Failure=DsrHealerSupportReason=error.Message;}
        finally{applyingDsrBenison=false;}
    }
    private void ClearDsrBenisons()
    {
        foreach(var origin in dsrBenisonInputs.Keys.ToArray())RetireDsrBenisonInput(origin);
        dsrBenisonInputs.Clear();dsrBenisonBindings.Clear();retiredDsrBenisons.Clear();
    }
}
