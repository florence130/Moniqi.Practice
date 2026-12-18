#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public interface ICombatMeleeControlTransport
{
    bool ApplyConfirmedLegSweep(CombatActorToken provider,CombatActorToken target,Guid execution,uint globalSequence,out string reason);
}

public sealed partial class OwnedWorldCombatTransport:ICombatMeleeControlTransport
{
    private readonly Dictionary<Guid,(CombatActorToken Source,CombatActorToken Target,uint Global,bool Applied,string Reason)> legSweepReceipts=[];
    public bool ApplyConfirmedLegSweep(CombatActorToken provider,CombatActorToken target,Guid execution,uint globalSequence,out string reason)
    {
        if(legSweepReceipts.TryGetValue(execution,out var prior))
        {
            if(prior.Source!=provider||prior.Target!=target||prior.Global!=globalSequence)throw new InvalidOperationException("Leg Sweep execution changed its frozen source/target/response.");
            reason=prior.Reason;return prior.Applied;
        }
        reason="Leg Sweep requires its exact native-confirmed living melee owner and hostile target.";
        if(!Ready||!IsFrameworkThread||execution==Guid.Empty||globalSequence==0||legSweepReceipts.Count>=4096||
            !TryRead(provider,out var source,out _)||source is not{Alive:true,Hostile:false}||
            Get(provider).Proxy.ClassJob is not(20 or 22 or 30 or 34 or 39 or 41)||
            !TryRead(target,out var enemy,out _)||enemy is not{Hostile:true}||Get(target).Actor is not SimEnemy actor)return false;
        var applied=enemy.Alive&&enemy.Targetable&&actor.ApplyOwnedStun(Get(provider).Actor.GameObjectId,3,world.Events.Elapsed,out reason);
        if(!enemy.Alive||!enemy.Targetable)reason="The original target is no longer alive/targetable; no stun or retarget was performed.";
        legSweepReceipts.Add(execution,(provider,target,globalSequence,applied,reason));return applied;
    }
}

public sealed partial class CombatJobModelBridge
{
    public const string MeleeControlProfile="cn-2026.10.06-owned-melee-control-v1";
    private readonly Dictionary<string,CombatActorToken> meleeControlInputs=[];
    public int AppliedLegSweeps {get;private set;}
    public string? MeleeControlReason {get;private set;}
    private bool IsMeleeControl(CombatJobModelAction skill)=>MeleeUtilityEnabled&&skill.ActionId==7863&&transport is ICombatMeleeControlTransport;
    private void PrepareMeleeControlInput(CombatJobModelAction skill,string sequence,IReadOnlyList<CombatActorToken> targets,bool healing)
    {
        if(!IsMeleeControl(skill))return;
        if(healing||targets.Count!=1||targets[0]==source||!transport.TryRead(targets[0],out var target,out _)||target is not{Alive:true,Hostile:true,Targetable:true})
            throw new InvalidOperationException("Leg Sweep requires one current owned hostile target.");
        meleeControlInputs.Add(sequence,targets[0]);
    }
    private bool ApplyMeleeControl(JsonElement emitted)
    {
        var p=emitted.GetProperty("args")[0];
        var origin=p.GetProperty("originSequence").GetString()??throw new InvalidOperationException("Leg Sweep application lost its original sequence.");
        if(!meleeControlInputs.TryGetValue(origin,out var recipient)||releasedSequences.Contains(origin)||cancelledInputs.Contains(origin))return false;
        if(p.GetProperty("profile").GetString()!=MeleeControlProfile||p.GetProperty("skill").GetString()!="LEG_SWEEP"||p.GetProperty("actionId").GetUInt32()!=7863||
            !sequences.TryGetValue(origin,out var input)||!input.Accepted||!IsMeleeControl(Actions().Single(a=>a.Key=="LEG_SWEEP"))||
            !transport.TryRead(source,out var owner,out _)||owner is not{Alive:true}||!transport.TryRead(recipient,out var target,out _)||target==null)
            throw new InvalidOperationException("Leg Sweep application lost its exact accepted owner, action or target.");
        var native=localPlayer?nativeSequences[origin]:(ushort)0;
        var global=EmitInputEffect(origin, source,new(7863,ActionType.Action,0,7863,0,0,owner.Rotation,owner.Position,
            AnimationTarget:new GameObjectId{Id=recipient.GameObjectId},Targets:[new(new GameObjectId{Id=recipient.GameObjectId},[ActionEffectEntry.ActionMarker(7863)])],SourceSequence:native));
        if(global==0)throw new InvalidOperationException("Leg Sweep original native response was not emitted.");
        var applied=((ICombatMeleeControlTransport)transport).ApplyConfirmedLegSweep(source,recipient,Guid.NewGuid(),global,out var reason);
        transport.Confirm(recipient,global,0,target.Health);
        if(!transport.TryRead(recipient,out var after,out _)||after?.Health!=target.Health)throw new InvalidOperationException("Leg Sweep confirmation changed target HP.");
        nativeInputGlobals[origin]=global;releasedSequences.Add(origin);meleeControlInputs.Remove(origin);
        ConfirmNativeInput(origin,p.GetProperty("applicationTime").GetDouble());
        MeleeControlReason=reason;if(applied)AppliedLegSweeps++;
        completed(new(Guid.NewGuid(),"applied",reason,HealthBefore:target.Health,HealthAfter:target.Health,GlobalSequence:global,
            ResponseEmissionStarted:true,ActionId:7863,SourceEntityId:source.EntityId,TargetEntityId:recipient.EntityId));
        return true;
    }
}
