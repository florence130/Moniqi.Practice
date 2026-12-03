#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatLinkedHealingRule(string Job,string Resource,uint LinkActionId,ushort SourceStatusId,ushort RecipientStatusId,int Percent,string Trigger,string SnapshotFilter,string AmountBasis,string Rounding,string RecipientContext,string ApplicationRecipient);
public sealed partial class CombatJobModelBridge
{
 public const string LinkedHealingProfile="cn-2026.10.06-source-linked-healing-reference-v1";
 private readonly List<CombatLinkedHealingRule> linkedHealingRules=[];
 public IReadOnlyList<CombatLinkedHealingRule> LinkedHealingRules=>linkedHealingRules;
 public string? LinkedRecoveryReason{get;private set;}public int AppliedLinkedRecoveries{get;private set;}
 private void InitializeLinkedHealing(){
  var catalog=dispatch(new{op="linkedHealingCatalog"});
  if(catalog.GetProperty("Profile").GetString()!=LinkedHealingProfile||catalog.GetProperty("GameVersion").GetString()!=CombatPeriodicDefinitions.GameVersion||catalog.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")throw new InvalidOperationException("Unreviewed linked-healing version");
  var rules=catalog.GetProperty("Rules").Deserialize<CombatLinkedHealingRule[]>()??[];
  if(rules.Length==0||rules.Any(r=>!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.Percent is<=0 or>100||r.LinkActionId is 0 or>ushort.MaxValue||r.Trigger!="single-target-spell-direct"||r.AmountBasis!="confirmed-primary-nominal-reference"||r.Rounding!="floor-after-ratio-reference"||r.RecipientContext!="neutral-except-confirmed-link"||r.ApplicationRecipient!="current-confirmed-link"))throw new InvalidOperationException("Invalid linked-healing ratio or confirmation contract");
  linkedHealingRules.AddRange(rules.Where(r=>r.Job==job&&friendlyBindings.TryGetValue(r.Resource,out var link)&&link.Rule.ActionId==r.LinkActionId&&link.Rule.SourceStatusId==r.SourceStatusId&&link.Rule.RecipientStatusId==r.RecipientStatusId));
 }
 private void ApplyConfirmedLinkedHealing(JsonElement potency,CombatResolutionResult receipt,CombatActorToken primary)
 {
  if(!potency.TryGetProperty("linkedRecovery",out var link)||link.ValueKind!=JsonValueKind.Object)return;
  var rule=linkedHealingRules.SingleOrDefault(r=>r.Resource==link.GetProperty("resource").GetString());
  if(rule==null||link.GetProperty("profile").GetString()!=LinkedHealingProfile||OriginOf(potency) is not{} origin||link.GetProperty("origin").GetString()!=origin||receipt.State!="applied"||receipt.GlobalSequence==0||receipt.SourceEntityId!=source.EntityId||receipt.TargetEntityId!=primary.EntityId||receipt.ActionId!=potency.GetProperty("actionId").GetUInt32()||potency.GetProperty("targetCount").GetInt32()!=1)
   throw new InvalidOperationException("Linked recovery lost its original confirmed direct healing receipt");
  if(!transport.TryRead(primary,out var primaryActor,out _)||primaryActor is not{Alive:true,Hostile:false,PartyMember:true}){LinkedRecoveryReason="The confirmed primary is not the reviewed self/party spell recipient.";return;}
  var entry=friendlyBindings[rule.Resource];var instance=link.GetProperty("instance").GetString()!;var recipient=entry.Binding.Recipient(instance);
  if(recipient==null||entry.Binding.Current?.Sequence!=link.GetProperty("grant").GetString()||transport is not ICombatFriendlyLinkTransport links||!links.FriendlyLinkPresent(source,entry.Rule,recipient))
  {LinkedRecoveryReason="The original application references a retired, changed, dead or unconfirmed selected link.";return;}
  if(transport is not ICombatHitRecoveryTransport native){LinkedRecoveryReason="The confirmed linked recovery HP/floating channel is unavailable.";return;}
  if(!native.HasNeutralRecoveryContext(recipient,rule.RecipientStatusId,out var reason)){LinkedRecoveryReason=reason;return;}
  var response=dispatch(new{op="confirmedLinkedHealing",id,profile=LinkedHealingProfile,instance,grant=link.GetProperty("grant").GetString(),origin,time=link.GetProperty("time").GetDouble(),target=recipient.InstanceId.ToString("N"),receipt=receipt.ExecutionId.ToString("N"),nominal=receipt.NominalAmount,effective=receipt.AppliedDelta});
  LinkedRecoveryReason=response.GetProperty("reason").GetString();
  if(!response.GetProperty("supported").GetBoolean()||response.TryGetProperty("duplicate",out var duplicate)&&duplicate.GetBoolean())return;
  try{if(ApplyDerivedRecovery(receipt,recipient,response.GetProperty("amount").GetUInt32(),native,"source-linked-nominal-healing-reference-unvalidated","A confirmed single-target direct healing spell produced one independent selected-link recovery without replay"))AppliedLinkedRecoveries++;}
  catch(Exception error){completed(new(Guid.NewGuid(),"partial","Linked recovery stopped without replay or compensation: "+error.Message,ActionId:receipt.ActionId,SourceEntityId:source.EntityId,TargetEntityId:recipient.EntityId,ParentExecutionId:receipt.ExecutionId,ParentGlobalSequence:receipt.GlobalSequence));throw;}
 }
}
