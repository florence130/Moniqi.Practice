#nullable enable
using System;using System.Linq;using System.Collections.Generic;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using FFXIVClientStructs.FFXIV.Client.Game;using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
 private double deathWorldAnchor;
 private double DeathSourceNow=>snapshot.GetProperty("time").GetDouble()+(transport is ICombatDeathProtectionTransport clock?clock.CombatWorldTime-deathWorldAnchor:0);
 private void InitializeDeathWorldAnchor(){if(transport is ICombatDeathProtectionTransport clock)deathWorldAnchor=clock.CombatWorldTime;}
 private void ReadDeathAdvanceState(JsonElement state){if(transport is ICombatDeathProtectionTransport clock)deathWorldAnchor=clock.CombatWorldTime;ReadState(state);}
 private readonly Dictionary<string,CombatActorToken> deathInputTargets=[];private CombatActorToken? deathBoundTarget;
 private CombatDeathProtectionRule? DeathRule=>CombatDeathProtectionRule.ForJob(job);
 private bool deathCancelledInputUncertain;private uint deathInputGlobal;private string? deathInstance;private bool deathRegistered,deathClearing;private long deathProjectedRevision;
 public string? DeathProtectionReason{get;private set;}public int AppliedDeathRecoveries{get;private set;}
 private CombatDeathProtectionState DeathState(){var s=snapshot.GetProperty("deathProtection");return new(s.GetProperty("instance").GetString()!,s.GetProperty("revision").GetInt64(),s.GetProperty("phase").GetString()!,s.GetProperty("statusId").GetUInt16(),Math.Max(0,s.GetProperty("remaining").GetDouble()-Math.Max(0,DeathSourceNow-snapshot.GetProperty("time").GetDouble())));}
 private void ApplyDeathProtectionApplication(JsonElement emitted)
 {
  var p=emitted.GetProperty("args")[0];var r=DeathRule??throw new InvalidOperationException("No reviewed death protection rule exists for this source job");var origin=p.GetProperty("originSequence").GetString()!;
  if(!r.Matches(job,p.GetProperty("actionId").GetUInt32(),profile.Level)||!inputActions.TryGetValue(origin,out var action)||action!=r.ActionKey||deathInstance!=null||transport is not ICombatDeathProtectionTransport)throw new InvalidOperationException("Living Dead application lost its reviewed actual input identity");
  if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true,Hostile:false,PartyMember:true}){CancelledTargets++;return;}
  if(!deathInputTargets.TryGetValue(origin,out var selected))throw new InvalidOperationException("Death input lost its frozen selected target");
  if(!transport.TryRead(selected,out var selectedActor,out _)||selectedActor is not{Alive:true}){CancelDeathApplication(origin,r,p.GetProperty("instance").GetString()!,selected,selectedActor);return;}
  if(!ReleaseStatusInput(origin,r.ActionId,selected))throw new InvalidOperationException(Failure??"Living Dead original native response did not confirm");
  deathBoundTarget=selected==source?null:selected;deathInstance=p.GetProperty("instance").GetString();var global=nativeInputGlobals.GetValueOrDefault(origin);if(global==0)throw new InvalidOperationException("Living Dead lost the actual native response global sequence");
  deathInputGlobal=global;ReadState(dispatch(new{op="confirmDeathProtection",id,instance=deathInstance,origin,global}).GetProperty("state"));
 }
 private void CancelDeathApplication(string origin,CombatDeathProtectionRule rule,string instance,CombatActorToken selected,CombatActorState? target)
 {
  CancelledTargets++;snapshot=dispatch(new{op="retireDeathProtection",id,instance}).GetProperty("state").Clone();
  DeathProtectionReason="Original selected target became unavailable before application; no floor was granted and spent source cooldown is retained.";
  if(selected==source||!rule.AllowHostileBinding)return;
  if(target==null){if(localPlayer){Faulted=true;Failure=DeathProtectionReason="Cancelled accepted death input has no current original target for acknowledgement; no substituted target or replay.";deathCancelledInputUncertain=true;
   if(transport is not ICombatDeathProtectionTransport pending||!nativeSequences.TryGetValue(origin,out var accepted)||accepted==0)throw new InvalidOperationException("Unacknowledged input lost its native ownership boundary");pending.RetainUnacknowledgedDeathInput(source,accepted,DeathProtectionReason);}return;}
  if(target.Alive||target.Health!=0||!target.Hostile||!transport.TryRead(source,out var caster,out _)||caster is not{Alive:true})throw new InvalidOperationException("Cancelled death input does not have its exact dead-still-owned hostile identity");
  if(releasedSequences.Contains(origin))return;
  uint global=0;try{
   var native=localPlayer&&nativeSequences.TryGetValue(origin,out var expected)?expected:(ushort)0;
   if(localPlayer&&native==0)throw new InvalidOperationException("Cancelled local input lost its original sequence");
   global=transport.Emit(source,new(rule.ActionId,ActionType.Action,0,checked((ushort)rule.ActionId),0,0,caster.Rotation,caster.Position,AnimationTarget:new GameObjectId{Id=selected.GameObjectId},Targets:[new(new GameObjectId{Id=selected.GameObjectId},[ActionEffectEntry.ActionMarker(rule.ActionId)])],SourceSequence:native));
   if(global==0)throw new InvalidOperationException("Cancelled original input emitted no acknowledgement");
   transport.Confirm(selected,global,0,0);
   if(!transport.TryRead(selected,out var after,out _)||after is not{Alive:false,Health:0}||after.Token!=target.Token)throw new InvalidOperationException("Cancelled input acknowledgement lost its original zero-HP target readback");
   releasedSequences.Add(origin);completed(new(Guid.NewGuid(),"cancelled",DeathProtectionReason,HealthBefore:0,HealthAfter:0,GlobalSequence:global,ResponseEmissionStarted:true,ActionId:rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:selected.EntityId));
  }catch(Exception error){Faulted=true;Failure=DeathProtectionReason="Cancelled input acknowledgement is uncertain; no effect grant or replay: "+error.Message;throw;}
 }
 private void SynchronizeDeathProtection()
 {
  if(deathClearing||deathInstance==null||transport is not ICombatDeathProtectionTransport native)return;
  var raw=snapshot.GetProperty("deathProtection");if(raw.ValueKind!=JsonValueKind.Object||raw.GetProperty("retired").GetBoolean()){ClearDeathProtection();return;}
  if(deathBoundTarget!=null&&(!transport.TryRead(deathBoundTarget,out var bound,out _)||bound is not{Alive:true,Hostile:true})){ClearDeathProtection();return;}
  var state=DeathState();if(state.Phase=="finished"||state.Remaining<=0&&(state.Phase is "living" or "floor" or "immune")){ClearDeathProtection();return;}if(state.Phase=="failed")return;
  if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true}){ClearDeathProtection();return;}
  if(!deathRegistered)
  {
   native.RegisterDeathProtection(source,deathInstance,deathInputGlobal,DeathRule!,deathBoundTarget,DeathState,(health,maximum,damage,applicability)=>dispatch(new{op="previewDeathDamage",id,instance=deathInstance,revision=DeathState().Revision,health,maximum,damage,time=DeathSourceNow,applicability=applicability==CombatLethalProtectionApplicability.Eligible?"eligible":"bypass"}),
    (quote,global,execution)=>ReadState(dispatch(new{op="confirmDeathDamage",id,receipt=execution.ToString("N"),quote=quote.SourceQuote,healthAfter=quote.HealthAfter,global}).GetProperty("state")),
    receipt=>ReadState(dispatch(new{op="confirmDeathHealing",id,instance=deathInstance,revision=DeathState().Revision,receipt=receipt.ReceiptId.ToString("N"),nominal=receipt.Nominal,effective=receipt.Effective,fullRestoreMaximum=receipt.FullRestoreMaximum,time=DeathSourceNow}).GetProperty("state")),
    ()=>{var instance=deathInstance;deathInstance=null;deathBoundTarget=null;deathRegistered=false;deathProjectedRevision=0;if(instance!=null)snapshot=dispatch(new{op="retireDeathProtection",id,instance}).GetProperty("state").Clone();},reason=>{Faulted=true;Failure=DeathProtectionReason=reason;});
   deathRegistered=true;
  }
  if(deathProjectedRevision!=state.Revision){native.ProjectDeathProtectionStatus(source,state);deathProjectedRevision=state.Revision;}
  DeathProtectionReason=DeathRule!.Mode=="immune"?"Original Hallowed Ground source timer; eligible incoming is prevented before shields/HP/reaction feedback. Type7 is generic native immunity; exact retail Hallowed flags/pixels remain uncalibrated.":DeathRule.Mode=="floor"?"Native-confirmed original Holmgang floor and resource timer. Exact selected hostile death cancels the source instance; bind immunity/88 projection and chain visual are not confirmed for unknown enemies.":"Native-confirmed source lifecycle; nominal healing credit, entry-MaxHP threshold and once-per-input recovery remain explicit uncalibrated reference policies.";
 }
 private void ClearDeathProtection()
 {
  if(deathCancelledInputUncertain)throw new InvalidOperationException(DeathProtectionReason);
  if(deathClearing||deathInstance==null)return;deathClearing=true;try{var instance=deathInstance;if(deathRegistered&&transport is ICombatDeathProtectionTransport native)native.RetireDeathProtection(source,instance);else{deathInstance=null;dispatch(new{op="retireDeathProtection",id,instance});}deathRegistered=false;deathProjectedRevision=0;}finally{deathClearing=false;}
 }
 private void ApplyDeathExpiry(JsonElement emitted)
 {
  var p=emitted.GetProperty("args")[0];if(transport is not ICombatDeathProtectionTransport native||deathInstance!=p.GetProperty("instance").GetString()||DeathState().Revision!=p.GetProperty("revision").GetInt64())throw new InvalidOperationException("Walking Dead expiry lost its exact original instance/revision");native.FailDeathProtection(source,deathInstance!);DeathProtectionReason="Original Walking Dead resource timer expired without its reviewed recovery threshold; actual owned actor was KO'd.";
 }
 private void ConfirmHealingFeedback(CombatResolutionResult result,CombatActorToken target)
 {if(transport is ICombatHealingFeedbackTransport feedback)feedback.ConfirmHealing(result,source,target);}
 private readonly System.Collections.Generic.List<(CombatResolutionResult Parent,uint Amount)> pendingDeathRecoveries=[];
 private void DrainDeathRecoveries(){foreach(var recovery in pendingDeathRecoveries.ToArray()){pendingDeathRecoveries.Remove(recovery);if(transport is ICombatPeriodicTransport presentation&&ApplyDerivedSelfRecovery(recovery.Parent,recovery.Amount,presentation,"source-living-dead-reference-unvalidated","Walking Dead original weaponskill/spell application produced its versioned source-potency recovery"))AppliedDeathRecoveries++;}}
 private void ApplyDeathRecovery(JsonElement potency,CombatActorToken target,uint global)
 {
  if(deathInstance==null||DeathState().Phase!="walking"||global==0||OriginOf(potency) is not{} origin||transport is not ICombatPeriodicTransport presentation)return;
  ObserveReceivedHealing(DeathSourceNow);
  var result=dispatch(new{op="deathRecovery",id,instance=deathInstance,revision=DeathState().Revision,origin,global,time=DeathSourceNow});if(!result.GetProperty("eligible").GetBoolean())return;
  var calculated=CombatSourceHealingCalculator.Calculate(result.GetProperty("base").GetInt32(),CurrentNumericProfile());if(!calculated.Supported)throw new InvalidOperationException(calculated.Reason);
  var amount=decimal.Floor(calculated.Baseline*result.GetProperty("normalized").GetDecimal()/result.GetProperty("base").GetDecimal());if(amount is<=0 or>0xFFFFFF)throw new InvalidOperationException("Walking Dead source recovery exceeds the reviewed healing encoding");
  var parent=new CombatResolutionResult(Guid.NewGuid(),"applied","Confirmed source hostile application",GlobalSequence:global,ActionId:potency.GetProperty("actionId").GetUInt32(),SourceEntityId:source.EntityId,TargetEntityId:target.EntityId);
  pendingDeathRecoveries.Add((parent,(uint)amount));
 }
}
