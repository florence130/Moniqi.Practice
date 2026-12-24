#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;
public sealed partial class OwnedWorldCombatTransport:ICombatDeathProtectionTransport,ICombatHealingFeedbackTransport
{
 public double CombatWorldTime=>world.Events.Elapsed;
 private sealed record DeathBinding(string Instance,CombatEffectLeaseIdentity Lease,ICombatEffectOwnership Native,CombatDeathProtectionRule Rule,SimCharacter? BoundActor,Func<CombatDeathProtectionState> State,Func<uint,uint,uint,CombatLethalProtectionApplicability,JsonElement> Preview,Action<CombatDeathDamageQuote,uint,Guid> Damage,Action<CombatConfirmedHealing> Healing,Action Retired,Action<string> Failed);
 private readonly HashSet<CombatEffectLeaseIdentity> superbolideCosts=[];
 private readonly Dictionary<CombatActorToken,DeathBinding> deathBindings=[];
 private readonly Dictionary<CombatActorToken,string> deathFailures=[];
 private readonly Dictionary<(Guid Execution,CombatActorToken Target),CombatConfirmedHealing> confirmedHealing=[];
 public event Action<CombatConfirmedHealing>? HealingConfirmed;
 public void RetainUnacknowledgedDeathInput(CombatActorToken source,ushort acceptedSequence,string reason)
 {
  var actor=Get(source);if(actor.Actor is not SimPlayer||actor.Proxy is not ICombatEffectOwnership native||acceptedSequence==0)throw new InvalidOperationException("Unacknowledged input requires its original actual local-player sequence");
  var lease=new CombatEffectLeaseIdentity(worldId,generation(),source.InstanceId,Guid.NewGuid(),source.EntityId,source.GameObjectId,"unacknowledged-source-input");
  if(!native.AcquirePendingInputOwnership(lease,acceptedSequence,out var failure))throw new InvalidOperationException(failure);
  native.FailEffectOwnership(lease,reason);actor.Actor.RegisterLifeCleanup(lease,()=>throw new InvalidOperationException("Unacknowledged accepted input cannot falsely retire: "+reason));
 }
 private void PreflightDeathStatus(CombatActorToken owner,CombatDeathProtectionState state,CombatDeathProtectionRule rule)
 {
  var b=Get(owner);var expected=state.Phase is "living" or "floor" or "immune"?rule.LivingStatus:state.Phase=="walking"?rule.WalkingStatus:state.Phase=="rebirth"?rule.RebirthStatus:0;
  if(!TryRead(owner,out var actor,out _)||actor is not{Alive:true,PartyMember:true,Hostile:false}||b.Proxy.ClassJob!=CombatJobCatalog.Jobs.Single(j=>j.Key==rule.Job).JobId||expected==0||state.StatusId!=expected||!double.IsFinite(state.Remaining)||state.Remaining is<=0 or>60||b.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)throw new InvalidOperationException("Death status projection requires its current original source phase and exact owned native actor");
  foreach(var sid in rule.Statuses)
  {
   periodicStatuses.TryGetValue((owner,owner,sid),out var old);var logical=b.Actor.ActiveStatuses.Where(s=>s.StatusId==sid).ToArray();var native=rows.Where(s=>s.StatusId==sid).ToArray();
   if(logical.Any(s=>!ReferenceEquals(s,old))||native.Any(s=>old==null||!old.IsActive||s.SourceEntityId!=owner.EntityId)||native.Length!=(old?.IsActive==true?1:0))throw new InvalidOperationException("An unowned native/logical death status is preserved");
  }
 }
 public void ProjectDeathProtectionStatus(CombatActorToken owner,CombatDeathProtectionState state)
 {
  if(!deathBindings.TryGetValue(owner,out var binding))throw new InvalidOperationException("Death effect lease is absent");
  var rule=binding.Rule;PreflightDeathStatus(owner,state,rule);
  if(!binding.Native.BeginEffectMutation(binding.Lease,out var reason))throw new InvalidOperationException("Death effect mutation lost its lease: "+reason);
  try{
  foreach(var sid in rule.Statuses)RemovePeriodicStatus(owner,owner,sid);
  if(!AddPeriodicStatus(owner,owner,state.StatusId,(float)state.Remaining))throw new InvalidOperationException("Original death status could not attach");
  periodicStatuses[(owner,owner,state.StatusId)].ProtectionLease = binding.Lease.LeaseId;
  if(rule.CapHealthAtHalf && superbolideCosts.Add(binding.Lease)) Get(owner).Actor.ApplySuperbolideCost();
  FlushDeathProtectionStatus(owner,state.StatusId);
  }catch(Exception error){FailDeathBinding(owner,binding,error.Message);throw;}
 }
 public void FlushDeathProtectionStatus(CombatActorToken owner,ushort status){var binding=Get(owner);binding.Actor.FlushPendingStatuses();if(binding.Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} rows||rows.Count(r=>r.StatusId==status&&r.SourceEntityId==owner.EntityId)!=1)throw new InvalidOperationException("Death status native provider readback failed");}
 public void RegisterDeathProtection(CombatActorToken owner,string instance,uint nativeSequence,CombatDeathProtectionRule rule,CombatActorToken? boundTarget,Func<CombatDeathProtectionState> state,Func<uint,uint,uint,CombatLethalProtectionApplicability,JsonElement> preview,Action<CombatDeathDamageQuote,uint,Guid> damage,Action<CombatConfirmedHealing> healing,Action retired,Action<string> failed)
 {
  var actor=Get(owner);if(!TryRead(owner,out var a,out _)||a is not{Alive:true,Hostile:false,PartyMember:true}||deathBindings.ContainsKey(owner))throw new InvalidOperationException("Death protection requires one actual living owned party instance");
  PreflightDeathStatus(owner,state(),rule);
  SimCharacter? boundActor=null;
  if(boundTarget!=null){if(!rule.AllowHostileBinding||boundTarget==owner||!TryRead(boundTarget,out var target,out _)||target is not{Alive:true,Hostile:true})throw new InvalidOperationException("The selected bound hostile identity is unavailable");boundActor=Get(boundTarget).Actor;}
  if(actor.Proxy is not ICombatEffectOwnership native)throw new InvalidOperationException("Native effect ownership is unavailable");
  var lease=new CombatEffectLeaseIdentity(worldId,generation(),owner.InstanceId,Guid.NewGuid(),owner.EntityId,owner.GameObjectId,"source-death-protection");
  if(!native.AcquireEffectOwnership(lease,nativeSequence,out var reason))throw new InvalidOperationException(reason);
  var binding=new DeathBinding(instance,lease,native,rule,boundActor,state,preview,damage,healing,retired,failed);deathBindings.Add(owner,binding);
  actor.Actor.RegisterLifeCleanup(binding,()=>RetireDeathProtection(owner,instance));boundActor?.RegisterLifeCleanup(binding,()=>RetireDeathProtection(owner,instance));
 }
 private void CheckDeathStatus(CombatActorToken owner,DeathBinding binding)
 {
  if(deathFailures.TryGetValue(owner,out var fault))throw new InvalidOperationException(fault);
  if(!binding.Native.EffectOwnershipCurrent(binding.Lease,out var nativeReason))throw new InvalidOperationException(nativeReason);
  var s=binding.State();var actor=Get(owner);if(actor.Proxy.ClassJob!=CombatJobCatalog.Jobs.Single(j=>j.Key==binding.Rule.Job).JobId||s.Instance!=binding.Instance||s.Revision<=0||s.Remaining<=0||s.StatusId==0||actor.Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} rows||
   !periodicStatuses.TryGetValue((owner,owner,s.StatusId),out var status)||!status.IsActive||!ReferenceEquals(actor.Actor.FindStatus(s.StatusId,actor.Actor.GameObjectId),status)||rows.Count(r=>r.StatusId==s.StatusId&&r.SourceEntityId==owner.EntityId)!=1)
   throw new InvalidOperationException("Death protection lost its current confirmed native status/provider/revision");
 }
 internal bool HasDeathProtection(SimCharacter actor) => deathBindings.Count != 0 && TryBind(actor,out var token) && deathBindings.ContainsKey(token!);
 public bool TryPrepareIncomingPrevention(CombatActorToken target,uint beforeShield,CombatLethalProtectionApplicability applicability,out CombatDeathDamageQuote? quote,out string reason)
 {if(ResurrectionImmune(target))return TryPrepareResurrectionPrevention(target,beforeShield,applicability,out quote,out reason);quote=null;reason="No owned pre-shield immunity is active";return !deathBindings.TryGetValue(target,out var binding)||binding.Rule.Mode!="immune"||TryPrepareDeathDamage(target,beforeShield,applicability,out quote,out reason);}
 public bool TryPrepareDeathDamage(CombatActorToken target,uint amount,CombatLethalProtectionApplicability applicability,out CombatDeathDamageQuote? quote,out string reason)
 {
  if(ResurrectionImmune(target))return TryPrepareResurrectionPrevention(target,amount,applicability,out quote,out reason);
  quote=null;reason="No owned death protection is active";if(!deathBindings.TryGetValue(target,out var binding))return true;
  try{if(!deathFailures.ContainsKey(target) && binding.State().Remaining<=0)return true;
   CheckDeathStatus(target,binding);if(binding.Rule.Mode=="immune"&&applicability==CombatLethalProtectionApplicability.Unknown){reason="Active immunity requires reviewed attack applicability before shields or HP";return false;}if(applicability==CombatLethalProtectionApplicability.Unknown&&TryRead(target,out var nonlethal,out _)&&nonlethal!=null&&amount<nonlethal.Health){reason="Nonlethal damage does not require a floor decision";return true;}if(applicability==CombatLethalProtectionApplicability.Unknown){reason="Active death protection requires reviewed attack applicability";return false;}
   if(applicability==CombatLethalProtectionApplicability.Bypass){reason="Explicit reviewed bypass retains ordinary damage/KO semantics";return true;}
   if(!TryRead(target,out var actor,out _)||actor is not{Alive:true})throw new InvalidOperationException("Death protection recipient is stale or dead");
   var p=binding.Preview(actor.Health,actor.MaxHealth,amount,applicability);quote=new(target,binding.State(),actor.Health,actor.MaxHealth,amount,p.GetProperty("healthAfter").GetUInt32(),p.Clone(),p.TryGetProperty("immune",out var immune)&&immune.GetBoolean());reason="Source-owned damage floor quoted";return true;
  }catch(Exception error){reason=error.Message;return false;}
 }
 public bool DeathDamageCurrent(CombatDeathDamageQuote q)=>q.State.Phase=="resurrection-immunity"?ResurrectionQuoteCurrent(q):!deathFailures.ContainsKey(q.Target)&&deathBindings.TryGetValue(q.Target,out var binding)&&binding.Instance==q.State.Instance&&binding.State()==q.State&&TryRead(q.Target,out var current,out _)&&current is{Alive:true}&&current.Health==q.BeforeHealth&&current.MaxHealth==q.Maximum;
 public uint ApplyDeathDamage(CombatActorToken source,uint action,Guid execution,CombatDeathDamageQuote quote)
 {if(quote.State.Phase=="resurrection-immunity"){if(!ResurrectionQuoteCurrent(quote))throw new InvalidOperationException("Resurrection immunity quote lost ownership before native HP confirmation");return 0;}if(!DeathDamageCurrent(quote))throw new InvalidOperationException("Death protection quote became stale before its native HP write");CheckDeathStatus(quote.Target,deathBindings[quote.Target]);if(quote.Immune)return 0;return Get(quote.Target).Actor.ApplyDamage(quote.AppliedDamage,action,source:Get(source).Actor,executionId:execution);}
 public void ConfirmDeathDamage(CombatDeathDamageQuote quote,uint global,Guid execution)
 {if(quote.State.Phase=="resurrection-immunity"){if(global==0||!ResurrectionQuoteCurrent(quote))throw new InvalidOperationException("Resurrection immunity requires its original indexed unchanged-HP confirmation");return;}if(!deathBindings.TryGetValue(quote.Target,out var binding)||binding.State()!=quote.State||global==0||!TryRead(quote.Target,out var actor,out _)||actor?.Health!=quote.HealthAfter)throw new InvalidOperationException("Death protection requires final original indexed native HP confirmation");binding.Damage(quote,global,execution);}
 private void FailDeathBinding(CombatActorToken owner,DeathBinding binding,string reason){deathFailures.TryAdd(owner,reason);binding.Native.FailEffectOwnership(binding.Lease,reason);binding.Failed(reason);}
 public void MarkDeathDamageUncertain(CombatDeathDamageQuote quote,string reason){if(quote.State.Phase=="resurrection-immunity"){MarkResurrectionUncertain(quote.Target,reason);return;}if(deathBindings.TryGetValue(quote.Target,out var binding)&&binding.Instance==quote.State.Instance)FailDeathBinding(quote.Target,binding,reason);}
 public void ConfirmHealing(CombatResolutionResult result,CombatActorToken source,CombatActorToken target)
 {
  var key=(result.ExecutionId,target);if(confirmedHealing.TryGetValue(key,out var old)){if(old.Source!=source||old.ActionId!=result.ActionId||old.Nominal!=result.NominalAmount||old.HealthBefore!=result.HealthBefore||old.HealthAfter!=result.HealthAfter||old.GlobalSequence!=result.GlobalSequence)throw new InvalidOperationException("Confirmed healing receipt changed its payload");return;}
  if(!Ready||result.State!="applied"||result.ExecutionId==Guid.Empty||result.NominalAmount<result.AppliedDelta||result.HealthBefore>result.HealthAfter||result.HealthAfter-result.HealthBefore!=result.AppliedDelta||result.GlobalSequence==0&&!result.ResponseEmissionStarted&&result.ParentGlobalSequence==0||confirmedHealing.Count>=16384||!TryRead(source,out _,out _)||!TryRead(target,out var recipient,out _)||recipient is not{Alive:true,Hostile:false}||recipient.Health!=result.HealthAfter)throw new InvalidOperationException("Healing feedback requires final owned native HP readback and a real direct/periodic/derived receipt");
  var receipt=new CombatConfirmedHealing(Guid.NewGuid(),result.ExecutionId,source,target,result.ActionId,result.GlobalSequence,result.ParentGlobalSequence,result.NominalAmount,result.AppliedDelta,result.HealthBefore,result.HealthAfter,world.Events.Elapsed,result.FormulaRevision==CombatAbsoluteHealingRules.Profile&&result.CalculationSteps?.TryGetValue("applicationMaxHealth",out var requested)==true?checked((uint)requested):0);confirmedHealing.Add(key,receipt);
  if (receipt.Effective > 0 && Get(source).Actor is ISimPartyMember healer && Get(target).Actor is ISimPartyMember patient)
      world.SimEvents.Meter.Act.Heal((int)healer.Role, Get(source).Proxy.ClassJob, (int)patient.Role,
          result.ActionId, receipt.Effective, world.Events.Elapsed);
  // Only Walking Dead can credit a heal. Its native status can expire before the next source advance.
  if (ForwardRoomDeathExpiry == null && deathBindings.TryGetValue(target, out var binding) && binding.State() is { Phase: "walking", Remaining: > 0 })
  {
   CheckDeathStatus(target,binding);
   try { binding.Healing(receipt); } catch(Exception error) { FailDeathBinding(target,binding,error.Message); throw; }
  }
  HealingConfirmed?.Invoke(receipt);
 }
 public void RetireDeathProtection(CombatActorToken owner,string instance)
 {
  if(!deathBindings.TryGetValue(owner,out var binding)||binding.Instance!=instance)return;
  if(deathFailures.TryGetValue(owner,out var unresolved))throw new InvalidOperationException("Uncertain death protection blocks lifecycle retirement: "+unresolved);
  try{
   var b=VitalBinding(owner,true);if(!binding.Native.EffectOwnershipCurrent(binding.Lease,out var currentReason))throw new InvalidOperationException(currentReason);
   if(b.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)throw new InvalidOperationException("Retiring effect native statuses are unavailable");
   foreach(var sid in binding.Rule.Statuses){
    periodicStatuses.TryGetValue((owner,owner,sid),out var tracked);
    if(b.Actor.ActiveStatuses.Any(s=>s.StatusId==sid&&!ReferenceEquals(s,tracked))||rows.Any(s=>s.StatusId==sid&&(tracked==null||!tracked.IsActive||s.SourceEntityId!=owner.EntityId))||rows.Count(s=>s.StatusId==sid)!=(tracked?.IsActive==true?1:0))throw new InvalidOperationException("Retirement preserves an unknown native/logical effect status");
   }
   foreach(var status in binding.Rule.Statuses)if(periodicStatuses.Remove((owner,owner,status),out var tracked)&&tracked.IsActive)tracked.Despawn();
   b.Actor.FlushPendingStatuses();
   if(read.ReadCombatStatuses() is not{} after||after.Any(s=>binding.Rule.Statuses.Contains(s.StatusId)))throw new InvalidOperationException("Effect retirement did not read back absent");
   if(!binding.Native.ReleaseEffectOwnership(binding.Lease,out var released))throw new InvalidOperationException(released);
   deathBindings.Remove(owner);superbolideCosts.Remove(binding.Lease);b.Actor.UnregisterLifeCleanup(binding);binding.BoundActor?.UnregisterLifeCleanup(binding);binding.Retired();
  }catch(Exception error){FailDeathBinding(owner,binding,error.Message);throw;}

 }
 public void FailDeathProtection(CombatActorToken owner,string instance)
 {if(!deathBindings.TryGetValue(owner,out var binding)||binding.Instance!=instance||binding.State().Phase!="failed")throw new InvalidOperationException("Death expiry does not own its failed original source instance");var actor=Get(owner).Actor;
  var walking=CombatDeathProtectionRule.Embedded.WalkingStatus;
  if(!periodicStatuses.TryGetValue((owner,owner,walking),out var tracked)||!tracked.IsActive&&tracked.LastLossReason!=AnoMech.Core.Game.StatusLossReason.Expired){FailDeathBinding(owner,binding,"Walking expiry lost its actually owned status lifecycle");throw new InvalidOperationException("Walking expiry preserves unknown removed status context");}
  RetireDeathProtection(owner,instance);
  if (ForwardRoomDeathExpiry is { } report) report(binding.Lease);
  else if(actor.Proxy is{Exists:true} proxy&&proxy.Health>0&&!actor.Dead)actor.ApplyDamage(proxy.Health,CombatDeathProtectionRule.Embedded.ActionId,"Walking Dead expired without its reviewed recovery threshold");}
}
