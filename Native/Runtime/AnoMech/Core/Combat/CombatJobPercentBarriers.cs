#nullable enable
using System;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record PendingPercentBarrier(CombatPercentBarrierRule Rule,IReadOnlyList<CombatActorToken> Targets,int Percent);
    private readonly Dictionary<string,PendingPercentBarrier> percentInputs=[];
    private bool applyingPercentBarriers;
    private bool QueuePercentBarrier(string sequence,uint action,CombatActorToken target)
    {
        var identity=CombatJobCatalog.Jobs.Single(j=>j.Key==job);
        var rule=CombatPercentBarrierRules.Embedded.Find(identity.JobId,action,profile.Level);
        if(rule==null)return false;
        var targets=new[]{target};
        if(rule.PartyRadius>0)
        {
            if(!transport.TryRead(source,out var caster,out _)||caster is not{Alive:true})return false;
            var roster=inputParties.TryGetValue(sequence,out var frozen)?frozen:ImmutableArray.Create(source);
            targets=roster.Append(source).Distinct().Where(token=>transport.TryRead(token,out var member,out _)&&
                member is{Alive:true,PartyMember:true,Hostile:false}&&
                System.Numerics.Vector3.Distance(caster.Position,member.Position)<=rule.PartyRadius+member.HitboxRadius).ToArray();
            if(targets.Length==0)return false;
        }
        var stacks=rule.StackPercentages==null?0:inputBarrierStacks.TryGetValue(sequence,out var captured)?captured:0;
        percentInputs.Add(sequence,new(rule,targets,CombatPercentBarrierRules.Embedded.PercentForStacks(rule,stacks)));return true;
    }
    private void ApplyPercentBarriers()
    {
        if(applyingPercentBarriers||Faulted)return;
        applyingPercentBarriers=true;
        try
        {
            ApplyWarriorBarriers();
            foreach(var (origin,pending) in percentInputs.ToArray())
            {
                var resource=snapshot.GetProperty("resources").EnumerateArray().FirstOrDefault(r=>r.GetProperty("key").GetString()==pending.Rule.Resource);
                if(resource.ValueKind!=JsonValueKind.Object||!resource.TryGetProperty("grant",out var grant)||grant.ValueKind!=JsonValueKind.Object||
                    grant.GetProperty("sequence").GetString()!=origin)continue;
                percentInputs.Remove(origin);
                if (previousLifeInputs.Contains(origin)) continue;
                if(pending.Rule.Conversion!=null)
                {ApplyPercentBarrierConversion(origin,pending.Rule,resource);continue;}
                var execution=Guid.NewGuid();var issued=false;uint response=0;
                try
                {
                    var remaining=resource.GetProperty("remaining").ValueKind==JsonValueKind.Number?resource.GetProperty("remaining").GetDouble():0;
                    var reason="The source barrier resource expired or an owned recipient is no longer available.";
                    if(resource.GetProperty("value").GetDecimal()<=0||remaining<=0||transport is not ICombatPercentBarrierTransport barrier||
                        !transport.TryRead(source,out var from,out _)||from is not{Alive:true})
                    {
                        RejectedBarriers++;BarrierReason=reason;
                        completed(new(execution,"rejected",reason,ActionId:pending.Rule.Action,SourceEntityId:source.EntityId,TargetEntityId:source.EntityId));
                        continue;
                    }
                    var prepared=new List<(CombatNativePercentBarrierPlan Plan,CombatActorState Target)>();
                    var independent = pending.Rule.PartyRadius > 0 && transport is OwnedWorldCombatTransport owner &&
                        owner.JobSync.IsSynchronized();
                    var candidates = pending.Targets.Where(t => SameRecipientLife(origin, t)).ToArray();
                    foreach(var recipient in candidates)
                    {
                        if(!transport.TryRead(recipient,out var targetState,out _)||targetState is not{Alive:true})
                        {reason="A frozen percent barrier recipient is no longer alive.";if (independent) continue;break;}
                        var plan=barrier.PreparePercentBarrier(source,recipient,pending.Rule.Job,pending.Rule.Action,profile.Level,remaining,out reason,Guid.NewGuid());
                        if(plan==null)
                        {
                            if (!independent) break;
                            RejectedBarriers++;
                            completed(new(Guid.NewGuid(),"rejected",reason,ActionId:pending.Rule.Action,SourceEntityId:source.EntityId,TargetEntityId:recipient.EntityId));
                            continue;
                        }
                        plan.SetPercent(pending.Percent);prepared.Add((plan,targetState));
                    }
                    if(prepared.Count == 0 || !independent && prepared.Count != candidates.Length)
                    {
                        RejectedBarriers++;BarrierReason=reason;
                        completed(new(execution,"rejected",reason,ActionId:pending.Rule.Action,SourceEntityId:source.EntityId,TargetEntityId:source.EntityId));
                        continue;
                    }
                    var recipients = prepared.Select(item => item.Target.Token).ToArray();
                    transport.TryRead(source,out var actor,out _);
                    var native=localPlayer&&nativeSequences.TryGetValue(origin,out var request)?request:(ushort)0;
                    issued=true;
                    response=EmitInputEffect(origin, source,new(pending.Rule.Action,ActionType.Action,0,(ushort)pending.Rule.Action,0,0,actor!.Rotation,actor.Position,
                        AnimationTarget:new GameObjectId{Id=source.GameObjectId},
                        Targets:recipients.Select(token=>new ActionEffectTarget(new GameObjectId{Id=token.GameObjectId},[ActionEffectEntry.ActionMarker(pending.Rule.Action)])).ToArray(),SourceSequence:native));
                    if(response==0)throw new InvalidOperationException("Source percent barrier release was not emitted.");
                    releasedSequences.Add(origin);
                    for(byte index=0;index<prepared.Count;index++)
                    {
                        var (plan,target)=prepared[index];var recipient=recipients[index];
                        transport.Confirm(recipient,response,index,target.Health);
                        if(!transport.TryRead(recipient,out var after,out _)||after?.Health!=target.Health)
                            throw new InvalidOperationException("Source percent barrier confirmation did not preserve readable HP.");
                        var receipt=new CombatResolutionResult(plan.Execution,"applied","Original source application confirmed through one native status response.",
                            HealthBefore:target.Health,HealthAfter:target.Health,GlobalSequence:response,ResponseEmissionStarted:true,
                            FormulaRevision:Revision,ActionId:pending.Rule.Action,SourceEntityId:source.EntityId,TargetEntityId:recipient.EntityId);
                        var committed=barrier.CommitPercentBarrier(plan,receipt);BarrierReason=committed.Reason;
                        if(committed.State!="registered")throw new InvalidOperationException(committed.Reason);
                        AppliedBarriers++;AppliedEvents++;ConfirmNativeInput(origin);
                        RegisterSourceShield(plan.Execution,recipient,plan.StatusId,committed.Amount,remaining,origin);
                        completed(receipt with{ShieldRemaining=committed.Amount,Reason=committed.Reason});
                    }
                }
                catch(Exception error)
                {
                    Faulted=true;Failure=error.Message;BarrierReason=error.Message;
                    completed(new(execution,issued?"partial":"failed","Source percent barrier stopped without replay: "+error.Message,
                        GlobalSequence:response,ResponseEmissionStarted:issued,ActionId:pending.Rule.Action,SourceEntityId:source.EntityId,TargetEntityId:pending.Targets.FirstOrDefault()?.EntityId??0));
                    break;
                }
            }
        }
        finally{applyingPercentBarriers=false;}
    }
}
