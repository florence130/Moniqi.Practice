#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Numerics;using System.Text.Json;using AnoMech.Core.Native.Interfaces;using FFXIVClientStructs.FFXIV.Client.Game;using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Core.Combat;
public sealed partial class OwnedWorldCombatTransport
{
 internal bool SourceResurrectionActionLocked(CombatActorToken token) =>
  bindings.TryGetValue(token.InstanceId,out var binding)&&binding.Token==token&&binding.Actor.ResurrectionActionLocked;
 internal CombatResurrectionOffer? CurrentResurrectionOffer(CombatResurrectionPlan plan) =>
  TryRead(plan.Target,out var state,out _)&&state is {Alive:false,Health:0}&&
  bindings[plan.Target.InstanceId].Actor is {IsActive:true,Dead:true} actor&&actor.LifeRevision==plan.DeathRevision
   ?actor.ResurrectionOffer:null;
}
public sealed partial class CombatJobModelBridge
{
 private bool ResurrectionActionLocked => transport is OwnedWorldCombatTransport world&&world.SourceResurrectionActionLocked(source);
 private readonly Dictionary<string,(CombatResurrectionRule Rule,CombatActorToken Target,long DeathRevision,Vector3? Position)> resurrectionInputs=[];
 private void CaptureRaisePosition(string sequence)
 {
  if(resurrectionInputs.TryGetValue(sequence,out var input)&&transport is OwnedWorldCombatTransport world)
   resurrectionInputs[sequence]=input with {Position=world.RaisePosition(source)};
 }
 private readonly Dictionary<CombatActorToken,(CombatResurrectionPlan Plan,uint Global,CombatResurrectionOffer? Offer)> submittedResurrections=[];
 private readonly Dictionary<Guid,CombatConfirmedResurrection> observedResurrections=[];
 private bool resurrectionInputUncertain;
 private JsonElement initialLifeResources;
 private string? retainedSourceLifeBlock;
 private long? pendingSourceDeath;
 private readonly HashSet<string> previousLifeInputs = [];
 private readonly Dictionary<string, (CombatActorToken Target, long? Life)[]> friendlyLives = [];

 private bool PreviousLifeGrant(JsonElement row) =>
  previousLifeInputs.Count != 0 && row.GetProperty("remaining").ValueKind == JsonValueKind.Number &&
  row.TryGetProperty("grant", out var grant) && grant.ValueKind == JsonValueKind.Object &&
  grant.TryGetProperty("sequence", out var sequence) && sequence.ValueKind == JsonValueKind.String &&
  previousLifeInputs.Contains(sequence.GetString()!);

 private bool SameRecipientLife(string? origin, CombatActorToken target)
 {
  if (origin == null || !friendlyLives.TryGetValue(origin, out var lives) ||
      transport is not OwnedWorldCombatTransport world) return true;
  foreach (var entry in lives)
      if (entry.Target == target) return entry.Life != null && entry.Life == world.BoundLife(target);
  // Dynamic fields select their own entrants at each pulse.
  return true;
 }
 private bool ManagedSourceLife => transport is OwnedWorldCombatTransport &&
  (UsesLevel80JobRules || (profile.Level,NumericProfileId) is (90,CombatHitSettlement.Level90) or (100,CombatHitSettlement.Level100));
 public string? SourceDeathStateReason
 {
  get
  {
   if(retainedSourceLifeBlock!=null||pendingSourceDeath is not{} death)return retainedSourceLifeBlock;
   // Limit breaks and player revival have no spell receipt. Only the next live
   // revision of this exact owned actor may resume this engine session.
   if(!disposed&&!Faulted&&transport is OwnedWorldCombatTransport world&&world.TryReadRevivedSource(source,death,out var mana))
   {
    ResumeSourceLife(death,mana,null);
    return null;
   }
   return "Source inputs and personal status projection are suspended until confirmed revival.";
  }
 }
 private void SuspendSourceLife(long death)
 {
  if(pendingSourceDeath==death)return;
  pendingSourceDeath=death;
  foreach (var (key, input) in sequences)
      if (input.Accepted) previousLifeInputs.Add(key);
  releasedAdloquium = null;
  pendingDeployment = null;
  retiredBrotherhoodProjections.Clear();
  RetireBunshinApplications();
  snapshot=dispatch(new{op="sourceDeath",id,target=source.InstanceId.ToString("N"),revision=death}).GetProperty("state").Clone();
 }
 private void ResumeSourceLife(long death,uint mana,CombatConfirmedResurrection? confirmed)
 {
  var state=dispatch(new{op="sourceRevived",id,target=source.InstanceId.ToString("N"),revision=death+1,mana,receipt=confirmed?.ExecutionId.ToString("N")}).GetProperty("state");
  snapshot=state.Clone();
  pendingSourceDeath=null;
 }
 private void InitializeSourceLifeContext()
 {
  initialLifeResources=snapshot.GetProperty("resources").Clone();
  if(transport is ICombatSourceLifeObserver native)retainedSourceLifeBlock=native.ReadSourceLifeBlock(source);
  if(ManagedSourceLife&&((OwnedWorldCombatTransport)transport).CurrentSourceDeath(source) is{} death)SuspendSourceLife(death);
 }
 private void ObserveSourceDeathState()
 {
  if(transport is not ICombatSourceLifeObserver native||!transport.TryRead(source,out var actor,out _)||actor is not{Alive:false})return;
  if(ManagedSourceLife)
  {
   if(((OwnedWorldCombatTransport)transport).CurrentSourceDeath(source) is{} death)SuspendSourceLife(death);
   return;
  }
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
  retainedSourceLifeBlock="Unreviewed source death reset for "+string.Join(", ",unreviewed)+"; new input and personal state projection remain blocked for this actor/run, original published periodic snapshots are retained.";
  native.RetainSourceLifeBlock(source,retainedSourceLifeBlock);
 }
 private void ObserveAcceptedResurrectedAction(uint actionId)
 {if(transport is ICombatResurrectionTransport native)native.ObserveResurrectedAction(source,actionId);}

 private void InitializeResurrectionMana(){if(transport is ICombatResurrectionTransport native&&native.TryReadResurrectionMana(source,out var mana,out var revision))snapshot=dispatch(new{op="initializeResurrectionMana",id,target=source.InstanceId.ToString("N"),revision,mana}).GetProperty("state").Clone();}
 private void RetireUnreleasedSourceInputs()
 {
  if (disposed || retirementFailed) return;
  try { RetireSourceLife(); }
  catch (Control.EmbeddedJobEngine.RequestFailure error)
  {
   // MarkDead has already advanced the life. Finish the actor's other cleanup
   // and native death even if this model can no longer be safely advanced.
   retirementFailed = Faulted = true;
   Failure = error.Message;
   DiagnosticLog.Warn($"[Combat] Job {job} stopped during source retirement. {error}");
  }
 }
 private bool retirementFailed;
 private void RetireSourceLife()
 {
  RetireThreeHitApplications();
  RetireAutoApplications();
  ObserveSourceDeathState();
  var origins=sequences.Where(s=>s.Value.Accepted&&!releasedSequences.Contains(s.Key)&&!cancelledInputs.Contains(s.Key)).Select(s=>s.Key).ToArray();
  if(origins.Length==0)return;
  foreach(var origin in origins.Where(o=>localPlayer&&resurrectionInputs.ContainsKey(o)&&!pendingInputs.Contains(o)))
  {resurrectionInputUncertain=true;ResurrectionReason="Accepted resurrection caster died after native completion but before application; original acknowledgement is unverified, no revival or replay.";if(transport is ICombatDeathProtectionTransport pending&&nativeSequences.TryGetValue(origin,out var accepted))pending.RetainUnacknowledgedDeathInput(source,accepted,ResurrectionReason);}
  dispatch(new { op = "retireUnreleasedInputs", id, sequences = origins });
  foreach (var origin in origins)
  {
      RetireUnreleasedInput(origin);
      painterCastInputs.Remove(origin);
      resurrectionInputs.Remove(origin);
      statusInputs.Remove(origin);
  }
  pendingEvents.RemoveAll(e => Origin(e) is { } o && origins.Contains(o));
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
  else if(primaryPercent!=100&&hitSettlement?.RecordedPetOwner is{} owner)
   result=result with{MainStat=owner.PrimaryAt(primaryPercent)??throw new InvalidOperationException("Recorded owner has no matching party bonus.")};
  return result;
 }
 public int AppliedResurrections{get;private set;}public string? ResurrectionReason{get;private set;}
 public void ObserveResurrection(CombatConfirmedResurrection receipt)
 {
  if (retirementFailed) return;
  Guard();if(observedResurrections.TryGetValue(receipt.ExecutionId,out var prior)){if(prior!=receipt)throw new InvalidOperationException("Resurrection resource feedback changed its frozen receipt");return;}
  if(receipt.Target!=source||receipt.Profile!=CombatResurrectionRules.Profile||receipt.GlobalSequence==0||receipt.DeathRevision<=0||receipt.LifeRevision!=receipt.DeathRevision+1||transport is not ICombatResurrectionTransport native||!native.ResurrectionCurrent(receipt))throw new InvalidOperationException("Resurrection source resource feedback lost its exact confirmed target/revision");
  // A life notification is not an advance. Leave summon and gauge projection to the
  // model's next update, outside the transport's native revival callback.
  if(pendingSourceDeath is{} death)
  {
   if(receipt.DeathRevision!=death||receipt.LifeRevision!=death+1||transport is not OwnedWorldCombatTransport world||
      !world.TryReadRevivedSource(source,death,out var mana)||mana!=receipt.Mana)throw new InvalidOperationException("Resurrection did not confirm the suspended source life");
   ResumeSourceLife(death,mana,receipt);
  }
  else snapshot=dispatch(new{op="confirmedResurrection",id,receipt=receipt.ExecutionId.ToString("N"),target=source.InstanceId.ToString("N"),revision=receipt.LifeRevision,mana=receipt.Mana}).GetProperty("state").Clone();
  observedResurrections.Add(receipt.ExecutionId,receipt);
 }
 private bool ValidResurrectionTarget(CombatActorToken token,CombatActorState? actor) =>
  token.InstanceId!=source.InstanceId&&token.GameObjectId!=source.GameObjectId&&token.EntityId!=source.EntityId&&
  actor is {Alive:false,PartyMember:true,Hostile:false,Health:0,MaxHealth:>0}&&actor.Token==token;
 private void PrepareResurrectionInput(CombatJobModelAction skill,string sequence,IReadOnlyList<CombatActorToken> targets,bool healing,CombatJobActionMetadata native,CombatActorState caster)
 {
  if(!skill.Resurrection)return;
  var rule=CombatResurrectionRules.Embedded.Find(job,skill.ActionId,profile.Level)??throw new InvalidOperationException("Resurrection action lacks its reviewed version rule");
  if(!healing||targets.Count!=1||caster.Hostile||caster.Token!=source||!native.HasTargetPermissions||!native.CanTargetParty||
     native.ActionId!=rule.ActionId||native.DeadTargetBehaviour!=rule.DeadTargetBehaviour||
     !transport.TryRead(targets[0],out var target,out _)||!ValidResurrectionTarget(targets[0],target)||
     transport is not ICombatResurrectionTransport corpse||corpse.ReadResurrectionDeathRevision(targets[0]) is not{} revision||revision<=0)
   throw new InvalidOperationException("Resurrection requires one exact owned dead party member, a current death revision and native dead-target permission.");
  ResurrectionPresentation.Preload(rule.ActionId);
  resurrectionInputs.Add(sequence,(rule,targets[0],revision,null));
 }
 private void CancelResurrectionResponse(string origin,CombatResurrectionRule rule,CombatActorToken target,CombatActorState? current,string reason)
 {
  ResurrectionReason=reason;CancelledTargets++;
  Plugin.Log?.Warning($"[Resurrection] Cancelled action={rule.ActionId} before offer: {reason}");
  if(current==null||!transport.TryRead(source,out var caster,out _)||caster==null){if(localPlayer){resurrectionInputUncertain=true;if(transport is not ICombatDeathProtectionTransport hold||!nativeSequences.TryGetValue(origin,out var seq)||seq==0)throw new InvalidOperationException("Cancelled resurrection lost accepted local input ownership");hold.RetainUnacknowledgedDeathInput(source,seq,reason);throw new InvalidOperationException("Cancelled resurrection acknowledgement is uncertain; no target substitution or replay");}return;}
  try{
  var response=EmitInputEffect(origin, source,new(rule.ActionId,ActionType.Action,0,(ushort)rule.ActionId,0,0,caster.Rotation,caster.Position,AnimationTarget:new GameObjectId{Id=target.GameObjectId},Targets:[new(new GameObjectId{Id=target.GameObjectId},[ActionEffectEntry.ActionMarker(rule.ActionId)])],SourceSequence:localPlayer?nativeSequences[origin]:(ushort)0));
  if(response==0)throw new InvalidOperationException("Cancelled resurrection original response was not emitted");transport.Confirm(target,response,0,current.Health);if(!transport.TryRead(target,out var after,out _)||after?.Health!=current.Health)throw new InvalidOperationException("Cancelled resurrection target acknowledgement was not readable");releasedSequences.Add(origin);completed(new(Guid.NewGuid(),"cancelled",reason,HealthBefore:current.Health,HealthAfter:current.Health,GlobalSequence:response,ResponseEmissionStarted:true,ActionId:rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:target.EntityId));
  }catch(Exception error){if(localPlayer&&!resurrectionInputUncertain){resurrectionInputUncertain=true;ResurrectionReason="Cancelled resurrection response is uncertain: "+error.Message;if(transport is ICombatDeathProtectionTransport held&&nativeSequences.TryGetValue(origin,out var accepted))held.RetainUnacknowledgedDeathInput(source,accepted,ResurrectionReason);}throw;}
 }
 private void RecordResurrection(CombatResurrectionPlan plan,uint global,CombatConfirmedResurrection receipt)
 {
  if(receipt.ExecutionId!=plan.ExecutionId||receipt.Source!=source||receipt.Target!=plan.Target||receipt.ActionId!=plan.ActionId||
     receipt.GlobalSequence!=global||receipt.Profile!=plan.Profile||receipt.DeathRevision!=plan.DeathRevision||
     receipt.LifeRevision!=plan.DeathRevision+1||receipt.Health!=plan.Health||receipt.Mana!=plan.Mana||
     receipt.MaxHealth!=plan.MaxHealth||receipt.MaxMana!=plan.MaxMana||receipt.WeaknessStatusId!=plan.WeaknessStatusId||
     transport is not ICombatResurrectionTransport native||!native.ResurrectionCurrent(receipt))
   throw new InvalidOperationException("Resurrection confirmation differs from the original submitted spell or life revision.");
  var result=new CombatResolutionResult(plan.ExecutionId,"applied","Confirmed revival of the selected party member.",
   receipt.Health,receipt.Health,0,receipt.Health,global,true,plan.Profile,"resurrection-reference-native-unvalidated",false,
   plan.ActionId,source.EntityId,plan.Target.EntityId,new Dictionary<string,decimal>{{"acceptedMana",receipt.Mana},
   {"acceptedMaxHealth",receipt.MaxHealth},{"deathRevision",receipt.DeathRevision},{"lifeRevision",receipt.LifeRevision},{"weaknessStatus",receipt.WeaknessStatusId}});
  completed(result);AppliedResurrections++;ResurrectionReason=result.Reason;
 }
 private void RetireSubmittedResurrections()
 {
  if(submittedResurrections.Count==0||transport is not OwnedWorldCombatTransport world)return;
  // A retry may replace an expired offer without changing the death revision.
  foreach(var (target,pending) in submittedResurrections)
   if(pending.Offer==null||!ReferenceEquals(pending.Offer,world.CurrentResurrectionOffer(pending.Plan)))
    submittedResurrections.Remove(target);
  if(submittedResurrections.Count==0)world.ResurrectionConfirmed-=ObserveSubmittedResurrection;
 }
 private void ObserveSubmittedResurrection(CombatConfirmedResurrection receipt)
 {
  if(disposed||receipt.Source!=source||!submittedResurrections.TryGetValue(receipt.Target,out var pending)||
     receipt.ExecutionId!=pending.Plan.ExecutionId)return;
  submittedResurrections.Remove(receipt.Target);
  if(submittedResurrections.Count==0&&transport is ICombatResurrectionTransport native)native.ResurrectionConfirmed-=ObserveSubmittedResurrection;
  RecordResurrection(pending.Plan,pending.Global,receipt);
  AppliedEvents++;
 }
 private bool ApplyResurrection(JsonElement emitted)
 {
  var payload=emitted.GetProperty("args")[0];var origin=Origin(emitted)??throw new InvalidOperationException("Resurrection source event lost its original input");if(!resurrectionInputs.Remove(origin,out var input))return false;
  var rule=input.Rule;var contract=payload.GetProperty("resurrection");if(payload.GetProperty("skill").GetString()!=rule.ActionKey||payload.GetProperty("actionId").GetUInt32()!=rule.ActionId||contract.GetProperty("profile").GetString()!=CombatResurrectionRules.Profile||!inputActions.TryGetValue(origin,out var key)||key!=rule.ActionKey)throw new InvalidOperationException("Resurrection event differs from its frozen versioned input");
  if(transport is not ICombatResurrectionTransport resurrection)throw new InvalidOperationException("Confirmed native resurrection transport is absent");
  if(!transport.TryRead(input.Target,out var recipient,out _)||recipient?.Token!=input.Target)recipient=null;
  if(recipient==null||!ValidResurrectionTarget(input.Target,recipient)||resurrection.ReadResurrectionDeathRevision(input.Target)!=input.DeathRevision||
     !transport.TryRead(source,out var caster,out _)||caster is not{Alive:true,Hostile:false}||caster.Token!=source||
     metadata(rule.ActionId) is not{HasTargetPermissions:true,CanTargetParty:true} action||action.ActionId!=rule.ActionId||
     action.DeadTargetBehaviour!=rule.DeadTargetBehaviour||!(Vector3.Distance(caster.Position,recipient.Position)<=action.EffectiveRange+caster.HitboxRadius+recipient.HitboxRadius))
  {CancelResurrectionResponse(origin,rule,input.Target,recipient,"The original corpse changed death revision, became alive, disappeared or moved outside native range; no revival, refund or retarget.");return false;}
  var plan=resurrection is OwnedWorldCombatTransport owned
   ?owned.PrepareResurrection(source,input.Target,rule,Guid.NewGuid(),out var reason,input.Position)
   :resurrection.PrepareResurrection(source,input.Target,rule,out reason);
  ResurrectionReason=reason;
  if(plan==null){CancelResurrectionResponse(origin,rule,input.Target,recipient,reason);return false;}
  uint global=0;var started=false;
  try{
   if(plan.ExecutionId==Guid.Empty||plan.Source!=source||plan.Target!=input.Target||plan.DeathRevision!=input.DeathRevision||
      plan.ActionId!=rule.ActionId||plan.Profile!=CombatResurrectionRules.Profile||plan.MaxHealth!=recipient.MaxHealth)
    throw new InvalidOperationException("Prepared resurrection changed the selected actor, action or death revision.");
   var body=new GameObjectId{Id=input.Target.GameObjectId};
   // The spell lands on the body. Only the later accepted rise uses the caster's location.
   started=true;global=EmitInputEffect(origin, source,new(rule.ActionId,ActionType.Action,0,(ushort)rule.ActionId,0,0,caster.Rotation,recipient.Position,
    AnimationTarget:body,Targets:[new(body,[ActionEffectEntry.StatusGain(148),ActionEffectEntry.ActionMarker(rule.ActionId)])],SourceSequence:NativeSequence(emitted,false)));
   if(global==0)throw new InvalidOperationException("Resurrection native response was not emitted");
   var receipt=resurrection.SubmitResurrection(plan,global);
   // Cast cost and native response belong to the original action, even if the offer expires.
   releasedSequences.Add(origin);nativeInputGlobals[origin]=global;ConfirmNativeInput(origin,payload.GetProperty("applicationTime").GetDouble());
   if(receipt!=null){RecordResurrection(plan,global,receipt);return true;}
   // Only one offer can own a corpse. A later submission supersedes a declined or expired one.
   if(submittedResurrections.Count==0)resurrection.ResurrectionConfirmed+=ObserveSubmittedResurrection;
   submittedResurrections[plan.Target]=(plan,global,(transport as OwnedWorldCombatTransport)?.CurrentResurrectionOffer(plan));
   ResurrectionReason="Resurrection spell delivered. Revival requires separate confirmation.";
   return false;
  }catch(Exception error){if(localPlayer&&started&&!resurrection.ResurrectionOwnershipPending(input.Target)){resurrectionInputUncertain=true;if(transport is ICombatDeathProtectionTransport held&&nativeSequences.TryGetValue(origin,out var accepted))held.RetainUnacknowledgedDeathInput(source,accepted,"Unconfirmed original resurrection response: "+error.Message);}
   completed(new(plan.ExecutionId,started?"partial":"failed","Resurrection stopped without replay: "+error.Message,GlobalSequence:global,ResponseEmissionStarted:started,FormulaRevision:CombatResurrectionRules.Profile,ActionId:rule.ActionId,SourceEntityId:source.EntityId,TargetEntityId:input.Target.EntityId));throw;}
  finally{resurrection.AbandonResurrection(plan);}
 }
}
