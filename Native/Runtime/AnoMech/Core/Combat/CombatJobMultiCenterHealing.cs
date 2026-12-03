#nullable enable
using System;using System.Collections.Generic;using System.Collections.Immutable;using System.Linq;using System.Numerics;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
 private sealed class MultiCenterInput(CombatMultiCenterHealingRule rule,string instance,ImmutableArray<CombatActorToken> targets,CombatActorToken? partner){public CombatMultiCenterHealingRule Rule=rule;public string Instance=instance;public ImmutableArray<CombatActorToken> Targets=targets;public CombatActorToken? Partner=partner;public uint ParentGlobal;public Guid? ParentExecution;public HashSet<int> Completed=[];}
 private sealed record MultiCenterDelivery(MultiCenterInput Input,int Center,HashSet<CombatActorToken> Allowed);
 private readonly List<CombatMultiCenterHealingRule> multiCenterRules=[];
 private readonly Dictionary<string,MultiCenterInput> multiCenterInputs=[];
 public int AppliedHealingCenters{get;private set;}public string? MultiCenterHealingReason{get;private set;}
 private void InitializeMultiCenterHealing()=>multiCenterRules.AddRange(new CombatMultiCenterHealingRules(dispatch(new{op="multiCenterHealingCatalog"})).Rules.Where(r=>r.Job==job&&profile.Level>=r.MinimumLevel));
 public IReadOnlyList<CombatMultiCenterHealingRule> MultiCenterHealingRules=>multiCenterRules;
 public CombatMultiCenterHealingRule? FindMultiCenterHealingRule(uint actionId)=>multiCenterRules.SingleOrDefault(r=>r.ActionId==actionId);
 private object? PrepareMultiCenterHealing(CombatJobModelAction action,string origin,bool healing,IReadOnlyList<CombatActorToken> requested,IReadOnlyList<CombatActorToken> friends,CombatJobActionMetadata native)
 {
  var rule=multiCenterRules.SingleOrDefault(r=>r.ActionId==action.ActionId);if(rule==null)return null;
  if(!healing||native is not{HasTargetPermissions:true,CanTargetSelf:true,Range:0,CastType:2}||native.EffectRange!=rule.Radius||transport is not ICombatHealingPayloadTransport modifiers||transport is not ICombatPeriodicTransport||friends.Count is<1 or>8||friends.Distinct().Count()!=friends.Count||!friends.Contains(source)||requested.Any(t=>!friends.Contains(t))||friends.Any(t=>!friendlyParty.Contains(t)||!transport.TryRead(t,out var a,out _)||a is not{PartyMember:true,Hostile:false}))throw new InvalidOperationException("Multi-center healing requires its actual self ability, exact owned party roster and reviewed native circle; no target fallback");
  var input=new MultiCenterInput(rule,Guid.NewGuid().ToString("N"),friends.ToImmutableArray(),partnerBinding?.RecipientFor(origin));multiCenterInputs.Add(origin,input);
  return new{instance=input.Instance,recipients=input.Targets.Select(t=>{var m=modifiers.ReadHealingPayloadModifiers(t);return new{target=t.InstanceId.ToString("N"),krasis=m.Krasis,autophysis=m.Autophysis};}).ToArray()};
 }
 private MultiCenterDelivery? MultiCenterDeliveryAt(JsonElement potency)
 {
  var tag=potency.GetProperty("multiCenter");var origin=OriginOf(potency);var center=tag.GetProperty("center").GetInt32();
  if(origin==null||!multiCenterInputs.TryGetValue(origin,out var input)||tag.GetProperty("profile").GetString()!=CombatMultiCenterHealingRules.Profile||tag.GetProperty("instance").GetString()!=input.Instance||center is<0 or>1||potency.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId||!tag.GetProperty("targets").EnumerateArray().Select(t=>t.GetString()).SequenceEqual(input.Targets.Select(t=>t.InstanceId.ToString("N"))))throw new InvalidOperationException("Multi-center source event lost its frozen input/recipient identity");
  if(input.Completed.Contains(center))return null;
  var actor=source;
  if(center==1){
   if(input.ParentGlobal==0||input.ParentExecution==null)throw new InvalidOperationException("A secondary healing center cannot precede its confirmed original response");
   if(input.Partner is not{} partner||partnerBinding?.RecipientFor(origin)!=partner||transport is not ICombatDancePartnerTransport link||!link.ConfirmedDancePartnerCurrent(source,partner)){MultiCenterHealingReason="The original partner center is absent, replaced, dead or its native link is unconfirmed; original source center is retained.";return null;}actor=partner;
  }
  if(!transport.TryRead(actor,out var emitter,out _)||emitter is not{Alive:true,PartyMember:true,Hostile:false}){MultiCenterHealingReason="The original healing center is no longer alive and owned.";return null;}
  var allowed=input.Targets.Where(t=>friendlyParty.Contains(t)&&transport.TryRead(t,out var a,out _)&&a is{Alive:true,PartyMember:true,Hostile:false}&&Vector3.Distance(emitter.Position,a.Position)<=input.Rule.Radius+a.HitboxRadius).ToHashSet();
  return new(input,center,allowed);
 }
 private void CompleteHealingCenter(MultiCenterDelivery center,uint global,Guid execution)
 {if(center.Center==0){center.Input.ParentGlobal=global;center.Input.ParentExecution=execution;}if(center.Input.Completed.Add(center.Center))AppliedHealingCenters++;MultiCenterHealingReason="Original source-clock dual-center healing; secondary HP/floating uses no guessed helper or ability replay. Numerical scaling and partner timeline remain reference/unverified.";}
 private bool ApplySecondaryHealingCenter(MultiCenterDelivery center,IReadOnlyList<(CombatActorState Actor,uint Amount,Guid Execution,CombatDamageAdmissionQuote? Admission)> targets,uint action)
 {
  if(transport is not ICombatPeriodicTransport ticks)throw new InvalidOperationException("Secondary healing requires the existing HP/floating channel");
  foreach(var item in targets){
   var changed=false;
   try{if(!transport.TryRead(item.Actor.Token,out var before,out _)||before is not{Alive:true}||before.Health!=item.Actor.Health||before.MaxHealth!=item.Actor.MaxHealth)throw new InvalidOperationException("Secondary recipient changed before its exact HP update");
    var delta=transport.ApplyHealing(item.Actor.Token,item.Amount);changed=true;var expected=Math.Min(item.Amount,item.Actor.MaxHealth-item.Actor.Health);var health=item.Actor.Health+expected;
    if(delta!=expected||!transport.TryRead(item.Actor.Token,out var after,out _)||after?.Health!=health)throw new InvalidOperationException("Secondary center native HP confirmation differs from its actual recipient");
    ticks.PresentPeriodicTick(item.Actor.Token,item.Amount,true);
    var receipt=new CombatResolutionResult(item.Execution,"applied","Source-owned secondary center HP/floating confirmed without a second ability response",item.Amount,delta,item.Actor.Health,health,FormulaRevision:CombatMultiCenterHealingRules.Profile,Calibration:"source-healing-reference-unvalidated",ActionId:action,SourceEntityId:source.EntityId,TargetEntityId:item.Actor.Token.EntityId,ParentExecutionId:center.Input.ParentExecution,ParentGlobalSequence:center.Input.ParentGlobal);
    ConfirmHealingFeedback(receipt,item.Actor.Token);completed(receipt);
   }catch(Exception error){completed(new(item.Execution,changed?"partial":"failed","Secondary center stopped without replay: "+error.Message,FormulaRevision:CombatMultiCenterHealingRules.Profile,ActionId:action,SourceEntityId:source.EntityId,TargetEntityId:item.Actor.Token.EntityId,ParentExecutionId:center.Input.ParentExecution,ParentGlobalSequence:center.Input.ParentGlobal));throw;}
  }
  CompleteHealingCenter(center,0,Guid.Empty);return true;
 }
}
