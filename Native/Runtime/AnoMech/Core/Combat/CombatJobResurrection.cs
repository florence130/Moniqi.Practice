#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Numerics;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using FFXIVClientStructs.FFXIV.Client.Game;using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
 private readonly Dictionary<string,(CombatResurrectionRule Rule,CombatActorToken Target,long DeathRevision)> resurrectionInputs=[];
 private readonly Dictionary<Guid,CombatConfirmedResurrection> observedResurrections=[];
 private bool resurrectionInputUncertain;
 private JsonElement initialLifeResources;
 public string? SourceDeathStateReason {get;private set;}
 private void InitializeSourceLifeContext()
 {
  initialLifeResources=snapshot.GetProperty("resources").Clone();
  if(transport is ICombatSourceLifeObserver native)SourceDeathStateReason=native.ReadSourceLifeBlock(source);
 }
 private void ObserveSourceDeathState()
 {
  if(transport is not ICombatSourceLifeObserver native||!transport.TryRead(source,out var actor,out _)||actor is not{Alive:false})return;
  var state=dispatch(new{op="snapshot",id});
  var baseline=initialLifeResources.EnumerateArray().ToDictionary(r=>r.GetProperty("key").GetString()!,r=>r);
  var generic=new HashSet<string>{"MANA","MOVEMENT","NOT_ANIMATION_LOCKED","NOT_CASTER_TAXED","IN_COMBAT","PARTY_SIZE"};
  var unreviewed=state.GetProperty("resources").EnumerateArray().Where(r=>
  {
   var key=r.GetProperty("key").GetString()!;if(generic.Contains(key))return false;
   if(!baseline.TryGetValue(key,out var before))return true;
   return r.GetProperty("value").GetDecimal()!=before.GetProperty("value").GetDecimal()||r.GetProperty("enabled").GetBoolean()!=before.GetProperty("enabled").GetBoolean()||
    (r.GetProperty("remaining").ValueKind==JsonValueKind.Number)!=(before.GetProperty("remaining").ValueKind==JsonValueKind.Number);
  }).Select(r=>r.GetProperty("key").GetString()+"="+r.GetProperty("value").GetRawText()).ToArray();
  if(unreviewed.Length==0)return;
  SourceDeathStateReason="Unreviewed source death reset for "+string.Join(", ",unreviewed)+"; new input and personal state projection remain blocked for this actor/run, original published periodic snapshots are retained.";
  native.RetainSourceLifeBlock(source,SourceDeathStateReason);
 }
 private void ObserveAcceptedResurrectedAction(uint actionId)
 {if(transport is ICombatResurrectionTransport native)native.ObserveResurrectedAction(source,actionId);}

 private void InitializeResurrectionMana(){if(transport is ICombatResurrectionTransport native&&native.TryReadResurrectionMana(source,out var mana,out var revision))snapshot=dispatch(new{op="initializeResurrectionMana",id,target=source.InstanceId.ToString("N"),revision,mana}).GetProperty("state").Clone();}
 private void RetireUnreleasedSourceInputs()
 {
  if(disposed)return;RetireAutoApplications();RetireThreeHitApplications();ObserveSourceDeathState();var origins=sequences.Where(s=>s.Value.Accepted&&!releasedSequences.Contains(s.Key)).Select(s=>s.Key).ToArray();
  if(origins.Length==0)return;
  foreach(var origin in origins.Where(o=>localPlayer&&resurrectionInputs.ContainsKey(o)&&!pendingInputs.Contains(o)))
  {resurrectionInputUncertain=true;ResurrectionReason="Accepted resurrection caster died after native completion but before application; original acknowledgement is unverified, no revival or replay.";if(transport is ICombatDeathProtectionTransport pending&&nativeSequences.TryGetValue(origin,out var accepted))pending.RetainUnacknowledgedDeathInput(source,accepted,ResurrectionReason);}
  dispatch(new{op="retireUnreleasedInputs",id,sequences=origins});foreach(var origin in origins){cancelledInputs.Add(origin);pendingInputs.Remove(origin);painterCastInputs.Remove(origin);resurrectionInputs.Remove(origin);statusInputs.Remove(origin);}pendingEvents.RemoveAll(e=>Origin(e) is{} o&&origins.Contains(o));
 }
 private CombatNumericProfile CurrentNumericProfile()=>transport is ICombatResurrectionTransport native?native.ProjectResurrectionAttributes(source,originalProfile,out _):originalProfile;

 private CombatNumericProfile NumericProfileAt(JsonElement potency,out int primaryPercent)
 {
  primaryPercent=100;
  var time=potency.TryGetProperty("snapshotTime",out var captured)&&captured.ValueKind==JsonValueKind.Number?captured.GetDouble():snapshot.GetProperty("time").GetDouble();
  var numeric=hitSettlement?.Timeline?.At(time).Attributes.Numeric??originalProfile;
  if(transport is not ICombatResurrectionTransport native)return numeric;
  var worldTime=transport is ICombatDeathProtectionTransport clock?clock.CombatWorldTime+(time-DeathSourceNow):time;
  var result=native.ProjectResurrectionAttributes(source,numeric,out primaryPercent,worldTime);
  var attributes=hitSettlement?.Timeline?.At(time).Attributes??hitSettlement?.Medicine?.AttributeBaseline;
  if(primaryPercent!=100&&attributes!=null)result=CombatAttributeProfile.WithPrimaryPenalty(attributes,primaryPercent) with{Source=result.Source};
  else if(primaryPercent!=100&&hitSettlement?.Medicine is{} medicine)result=medicine.BaselineWithPrimaryPenalty(primaryPercent) with{Source=result.Source};
  if(primaryPercent!=100&&SummonHelper(potency))throw new InvalidOperationException("Resurrection penalty inheritance for pet/helper stat snapshots is unreviewed; no numeric pet effect is fabricated");
  return result;
 }
 public int AppliedResurrections{get;private set;}public string? ResurrectionReason{get;private set;}
 public void ObserveResurrection(CombatConfirmedResurrection receipt)
 {
  Guard();if(observedResurrections.TryGetValue(receipt.ExecutionId,out var prior)){if(prior!=receipt)throw new InvalidOperationException("Resurrection resource feedback changed its frozen receipt");return;}
  if(receipt.Target!=source||receipt.Profile!=CombatResurrectionRules.Profile||receipt.GlobalSequence==0||receipt.LifeRevision<=receipt.DeathRevision||transport is not ICombatResurrectionTransport native||!native.ResurrectionCurrent(receipt))throw new InvalidOperationException("Resurrection source resource feedback lost its exact confirmed target/revision");
  ReadState(dispatch(new{op="confirmedResurrection",id,receipt=receipt.ExecutionId.ToString("N"),target=source.InstanceId.ToString("N"),revision=receipt.LifeRevision,mana=receipt.Mana}).GetProperty("state"));observedResurrections.Add(receipt.ExecutionId,receipt);
 }
 private void PrepareResurrectionInput(CombatJobModelAction skill,string sequence,IReadOnlyList<CombatActorToken> targets,bool healing,CombatJobActionMetadata native,CombatActorState caster)
 {
  if(!skill.Resurrection)return;
  var rule=CombatResurrectionRules.Embedded.Find(job,skill.ActionId,profile.Level)??throw new InvalidOperationException("Resurrection action lacks its reviewed version rule");
  if(!healing||targets.Count!=1||targets[0]==source||!native.HasTargetPermissions||native.DeadTargetBehaviour!=rule.DeadTargetBehaviour||transport is not ICombatResurrectionTransport corpse||corpse.ReadResurrectionDeathRevision(targets[0]) is not{} revision||!transport.TryRead(targets[0],out var target,out _)||target is not{PartyMember:true,LocalPlayer:false,Hostile:false,Health:0}||caster.Hostile!=target.Hostile||!native.CanTargetParty)throw new InvalidOperationException("Resurrection requires its exact dead owned NPC, native dead-target permission and selected party identity; player acceptance remains unsupported");
  resurrectionInputs.Add(sequence,(rule,targets[0],revision));
 }
 private void CancelResurrectionResponse(string origin,CombatResurrectionRule rule,CombatActorToken target,CombatActorState? current,string reason)
 {
  ResurrectionReason=reason;CancelledTargets++;
  if(current==null||!transport.TryRead(source,out var caster,out _)||caster==null){if(localPlayer){resurrectionInputUncertain=true;if(transport is not ICombatDeathProtectionTransport hold||!nativeSequences.TryGetValue(origin,out var seq)||seq==0)throw new InvalidOperationException("Cancelled resurrection lost accepted local input ownership");hold.RetainUnacknowledgedDeathInput(source,seq,reason);throw new InvalidOperationException("Cancelled resurrection acknowledgement is uncertain; no target substitution or replay");}return;}
  try{
  var response=transport.Emit(source,new(rule.ActionId,ActionType.Action,0,(ushort)rule.ActionId,0,0,caster.Rotation,caster.Position,AnimationTarget:new GameObjectId{Id=target.GameObjectId},Targets:[new(new GameObjectId{Id=target.GameObjectId},[ActionEffectEntry.ActionMarker(rule.ActionId)])],SourceSequence:localPlayer?nativeSequences[origin]:(ushort)0));
  if(response==0)throw new InvalidOperationException("Cancelled resurrection original response was not emitted");transport.Confirm(target,response,0,current.Health);if(!transport.TryRead(target,out var after,out _)||after?.Health!=current.Health)throw new InvalidOperationException("Cancelled resurrection target acknowledgement was not readable");releasedSequences.Add(origin);completed(new(Guid.NewGuid(),"cancelled",reason,HealthBefore:current.Health,HealthAfter:current.Health,GlobalSequence:response,ResponseEmissionStarted:true,ActionId:rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:target.EntityId));
  }catch(Exception error){if(localPlayer&&!resurrectionInputUncertain){resurrectionInputUncertain=true;ResurrectionReason="Cancelled resurrection response is uncertain: "+error.Message;if(transport is ICombatDeathProtectionTransport held&&nativeSequences.TryGetValue(origin,out var accepted))held.RetainUnacknowledgedDeathInput(source,accepted,ResurrectionReason);}throw;}
 }
 private bool ApplyResurrection(JsonElement emitted)
 {
  var payload=emitted.GetProperty("args")[0];var origin=Origin(emitted)??throw new InvalidOperationException("Resurrection source event lost its original input");if(!resurrectionInputs.Remove(origin,out var input))return false;
  var rule=input.Rule;var contract=payload.GetProperty("resurrection");if(payload.GetProperty("skill").GetString()!=rule.ActionKey||payload.GetProperty("actionId").GetUInt32()!=rule.ActionId||contract.GetProperty("profile").GetString()!=CombatResurrectionRules.Profile||!inputActions.TryGetValue(origin,out var key)||key!=rule.ActionKey)throw new InvalidOperationException("Resurrection event differs from its frozen versioned input");
  if(transport is not ICombatResurrectionTransport resurrection)throw new InvalidOperationException("Confirmed native resurrection transport is absent");
  transport.TryRead(input.Target,out var recipient,out _);
  if(resurrection.ReadResurrectionDeathRevision(input.Target)!=input.DeathRevision||!transport.TryRead(source,out var caster,out _)||caster is not{Alive:true}||metadata(rule.ActionId) is not{} action||recipient==null||Vector3.Distance(caster.Position,recipient.Position)>action.EffectiveRange+caster.HitboxRadius+recipient.HitboxRadius)
  {CancelResurrectionResponse(origin,rule,input.Target,recipient,"The original corpse changed death revision, became alive, disappeared or moved outside native range; no revival, refund or retarget.");return false;}
  var plan=resurrection.PrepareResurrection(source,input.Target,rule,out var reason);ResurrectionReason=reason;
  if(plan==null){CancelResurrectionResponse(origin,rule,input.Target,recipient,reason);return false;}
  uint global=0;var started=false;
  try{
   started=true;global=transport.Emit(source,new(rule.ActionId,ActionType.Action,0,(ushort)rule.ActionId,0,0,caster.Rotation,caster.Position,AnimationTarget:new GameObjectId{Id=input.Target.GameObjectId},Targets:[new(new GameObjectId{Id=input.Target.GameObjectId},[ActionEffectEntry.ActionMarker(rule.ActionId)])],SourceSequence:NativeSequence(emitted,false)));
   if(global==0)throw new InvalidOperationException("Resurrection native response was not emitted");var receipt=resurrection.CommitResurrection(plan,global);
   var result=new CombatResolutionResult(plan.ExecutionId,"applied","NPC resurrected at original source application under explicit uncalibrated immediate reference acceptance; player offers untouched.",receipt.Health,receipt.Health,0,receipt.Health,global,true,CombatResurrectionRules.Profile,"npc-resurrection-reference-native-unvalidated",false,rule.ActionId,source.EntityId,input.Target.EntityId,new Dictionary<string,decimal>{{"acceptedMana",receipt.Mana},{"acceptedMaxHealth",receipt.MaxHealth},{"deathRevision",receipt.DeathRevision},{"lifeRevision",receipt.LifeRevision},{"weaknessStatus",receipt.WeaknessStatusId}});
   completed(result);releasedSequences.Add(origin);nativeInputGlobals[origin]=global;AppliedResurrections++;ResurrectionReason=result.Reason;ConfirmNativeInput(origin,payload.GetProperty("applicationTime").GetDouble());return true;
  }catch(Exception error){if(localPlayer&&started&&!resurrection.ResurrectionOwnershipPending(input.Target)){resurrectionInputUncertain=true;if(transport is ICombatDeathProtectionTransport held&&nativeSequences.TryGetValue(origin,out var accepted))held.RetainUnacknowledgedDeathInput(source,accepted,"Unconfirmed original resurrection response: "+error.Message);}
   completed(new(plan.ExecutionId,started?"partial":"failed","Resurrection stopped without replay: "+error.Message,GlobalSequence:global,ResponseEmissionStarted:started,FormulaRevision:CombatResurrectionRules.Profile,ActionId:rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:input.Target.EntityId));throw;}
  finally{resurrection.AbandonResurrection(plan);}
 }
}
