#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public sealed record CombatWeaponRecoveryNeutralStatus(string Resource,ushort StatusId);
public sealed record CombatWeaponHitRecoveryRule(string Job,string ActionKey,uint ActionId,int MinimumLevel,string Resource,ushort StatusId,int Potency,bool ExplicitOnly=false,string? LinkedResource=null,ushort RecipientStatusId=0);
public sealed record CombatWeaponRecoveryStatusPermit(CombatActorToken Provider,string Resource,ushort StatusId);
public interface ICombatWeaponRecoveryTransport:ICombatPeriodicTransport
{
 bool HasWeaponRecoveryProvider(CombatActorToken source,CombatWeaponHitRecoveryRule rule,out string reason);
 bool HasWeaponRecoveryContext(CombatActorToken target,IReadOnlyList<CombatWeaponRecoveryStatusPermit> permits,out string reason);}
public sealed partial class OwnedWorldCombatTransport:ICombatWeaponRecoveryTransport
{
 public bool HasWeaponRecoveryProvider(CombatActorToken source,CombatWeaponHitRecoveryRule rule,out string reason)
 {
  reason="The original recovery provider status is no longer natively confirmed.";
  if(!Ready||!IsFrameworkThread||!TryRead(source,out var actor,out _)||actor is not{Alive:true}||Get(source).Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return false;
  if(rule.LinkedResource!=null)return friendlyLinks.TryGetValue((source,rule.Resource),out var linked)&&FriendlyLinkSourcePresent(source,linked.Rule);
  return modelStatuses.TryGetValue((source,source,rule.Resource),out var status)&&status.Id==rule.StatusId&&status.Status.IsActive&&
   ReferenceEquals(Get(source).Actor.FindStatus(rule.StatusId,Get(source).Actor.GameObjectId),status.Status)&&rows.Any(r=>r.StatusId==rule.StatusId&&r.SourceEntityId==source.EntityId);
 }
 public bool HasWeaponRecoveryContext(CombatActorToken target,IReadOnlyList<CombatWeaponRecoveryStatusPermit> permits,out string reason)
 {
  reason="Weapon recovery needs its living owned friendly recipient and native status readback.";
  if(!Ready||!IsFrameworkThread||!TryRead(target,out var actor,out _)||actor is not{Alive:true,Hostile:false,PartyMember:true}||Get(target).Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return false;
  var logical=Get(target).Actor.ActiveStatuses.Where(s=>s.IsActive).ToArray();
  if(rows.Count!=logical.Length||logical.Any(s=>rows.Count(n=>n.StatusId==s.StatusId&&n.SourceEntityId==(uint)s.SourceObject.Id)!=1)){reason="Weapon recovery native/logical status providers disagree.";return false;}
  bool Known(ushort sid,uint provider)
  {
   var permit=permits.SingleOrDefault(p=>p.StatusId==sid&&p.Provider.EntityId==provider);if(permit==null||!TryRead(permit.Provider,out _,out _))return false;
   var status=Get(target).Actor.FindStatus(sid,Get(permit.Provider).Actor.GameObjectId);if(status==null)return false;
   if(modelStatuses.TryGetValue((permit.Provider,target,permit.Resource),out var modeled)&&modeled.Id==sid&&ReferenceEquals(modeled.Status,status)&&status.IsActive)return true;
   if(friendlyLinks.TryGetValue((permit.Provider,permit.Resource),out var link)&&ReferenceEquals(target==permit.Provider?link.SourceStatus:link.Target==target?link.RecipientStatus:null,status)&&status.IsActive)return true;
   return OwnedVitalStatus(permit.Provider,target,status)&&OwnedVitalHealingStatus(permit.Provider,target,status);
  }
  var unknown=rows.Where(s=>!Known(s.StatusId,s.SourceEntityId)).Select(s=>s.StatusId).Distinct().Order().ToArray();
  if(unknown.Length>0){reason="Unsupported flat-potency recovery receiver status IDs ["+string.Join(',',unknown)+"]; original/provider identity or healing modifier is unreviewed.";return false;}
  reason="Only exact source-owned versioned status permits authorize this flat recovery context.";return true;
 }
}
public sealed partial class CombatJobModelBridge
{
 public const string WeaponRecoveryProfile="cn-2026.10.06-confirmed-weaponskill-potency-recovery-reference-v1";
 private readonly List<CombatWeaponHitRecoveryRule> weaponHitRecoveryRules=[];
 private readonly List<CombatWeaponRecoveryNeutralStatus> weaponNeutralStatuses=[];
 public IReadOnlyList<CombatWeaponHitRecoveryRule> WeaponHitRecoveryRules=>weaponHitRecoveryRules;
 public string? WeaponHitRecoveryReason{get;private set;}
 public int AppliedWeaponHitRecoveries{get;private set;}
 private void InitializeWeaponRecovery()
 {
  var catalog=dispatch(new{op="weaponRecoveryCatalog"});
  if(catalog.GetProperty("Profile").GetString()!=WeaponRecoveryProfile||catalog.GetProperty("GameVersion").GetString()!=profile.GameVersion||catalog.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")throw new InvalidOperationException("Unreviewed weaponskill recovery profile");
  var rows=catalog.GetProperty("Rules").Deserialize<CombatWeaponHitRecoveryRule[]>()??[];
  if(rows.Length==0||rows.Any(r=>!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.ActionId is 0 or >65535||r.MinimumLevel is<1 or>100||r.Potency<=0||r.StatusId==0||!r.ExplicitOnly))throw new InvalidOperationException("Invalid weaponskill recovery identity or potency");
  weaponHitRecoveryRules.AddRange(rows.Where(r=>r.Job==job&&profile.Level>=r.MinimumLevel));
  weaponNeutralStatuses.AddRange(catalog.GetProperty("NeutralSourceStatuses").Deserialize<CombatWeaponRecoveryNeutralStatus[]>()??[]);
 }
 private IReadOnlyList<CombatWeaponRecoveryStatusPermit> WeaponRecoveryPermits(CombatWeaponHitRecoveryRule rule,bool selected)
 {
  if(selected)return[new(source,rule.LinkedResource!,rule.RecipientStatusId)];
  var permits=weaponNeutralStatuses.Select(p=>new CombatWeaponRecoveryStatusPermit(source,p.Resource,p.StatusId)).ToList();
  permits.AddRange(CombatMaxHealthRules.Embedded.Rules.Where(r=>r.Job==job&&r.ReceivedHealingModifier!=null).Select(r=>new CombatWeaponRecoveryStatusPermit(source,r.Resource,r.StatusId)));
  return permits;
 }
 private void ApplyConfirmedWeaponRecovery(JsonElement potency,CombatResolutionResult damage,CombatActorToken enemy)
 {
  if(!potency.TryGetProperty("weaponHitRecovery",out var tag)||tag.ValueKind!=JsonValueKind.Object)return;
  var rule=weaponHitRecoveryRules.SingleOrDefault(r=>r.Resource==tag.GetProperty("resource").GetString());var grant=tag.GetProperty("grant").GetString()!;
  if(rule==null||tag.GetProperty("profile").GetString()!=WeaponRecoveryProfile||tag.GetProperty("origin").GetString()!=OriginOf(potency)||tag.GetProperty("time").GetDouble()!=potency.GetProperty("applicationTime").GetDouble()||damage.SourceEntityId!=source.EntityId||damage.TargetEntityId!=enemy.EntityId||damage.ActionId!=potency.GetProperty("actionId").GetUInt32())throw new InvalidOperationException("Weapon recovery lost its exact confirmed hostile application");
  if(damage.State!="applied"||damage.GlobalSequence==0||!confirmedInputs.Contains(grant)||cancelledInputs.Contains(grant)||!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true})return;
  if(damage.AppliedDelta==0&&damage.ShieldAbsorbed==0){WeaponHitRecoveryReason="A zero-health-delta receipt does not distinguish successful shield absorption from miss, protection or immunity; no hit is invented.";return;}
  if(transport is not ICombatWeaponRecoveryTransport native)return;
  if(!native.HasWeaponRecoveryProvider(source,rule,out var providerReason)){WeaponHitRecoveryReason=providerReason;return;}
  var current=rule.LinkedResource!=null&&friendlyBindings.TryGetValue(rule.LinkedResource,out var binding)?binding:default;
  if(rule.LinkedResource!=null&&(transport is not ICombatFriendlyLinkTransport links||!links.FriendlyLinkSourcePresent(source,current.Rule))){WeaponHitRecoveryReason="The independent source recovery status is no longer natively confirmed.";return;}
  if(!native.HasWeaponRecoveryContext(source,WeaponRecoveryPermits(rule,false),out var reason)){WeaponHitRecoveryReason=reason;return;}
  if(!enemyNumbers.TryGetValue(enemy,out var index))throw new InvalidOperationException("Weapon recovery target is no longer its original source number");
  var response=dispatch(new{op="confirmedWeaponRecovery",id,profile=WeaponRecoveryProfile,instance=tag.GetProperty("instance").GetString(),origin=OriginOf(potency),grant,time=tag.GetProperty("time").GetDouble(),target=index,receipt=damage.ExecutionId.ToString("N"),successfulApplication=true});
  if(response.TryGetProperty("duplicate",out var duplicate)&&duplicate.GetBoolean())return;
  var calc=CombatSourceHealingCalculator.Calculate(response.GetProperty("base").GetInt32(),NumericProfileAt(potency,out _));if(!calc.Supported)throw new InvalidOperationException(calc.Reason);
  var amount=decimal.Floor(calc.Baseline*response.GetProperty("normalized").GetDecimal()/response.GetProperty("base").GetInt32());if(amount<=0||amount>0xFFFFFF)throw new InvalidOperationException("Flat weapon recovery exceeds the native HP encoding");
  WeaponHitRecoveryReason=response.GetProperty("reason").GetString();
  if(ApplyDerivedRecovery(damage,source,(uint)amount,native,"source-flat-weaponskill-healing-reference-unvalidated","One successful weaponskill target produced source Potency healing without replay"))AppliedWeaponHitRecoveries++;
  if(rule.LinkedResource==null||response.GetProperty("link").ValueKind!=JsonValueKind.Object)return;
  var captured=response.GetProperty("link");var recipient=current.Binding.Recipient(captured.GetProperty("instance").GetString()!);
  if(recipient==null||current.Binding.Current?.Sequence!=captured.GetProperty("grant").GetString()||transport is not ICombatFriendlyLinkTransport paired||!paired.FriendlyLinkPresent(source,current.Rule,recipient)){WeaponHitRecoveryReason="The selected secondary recipient retired; the independent source recovery remains.";return;}
  if(!native.HasWeaponRecoveryContext(recipient,WeaponRecoveryPermits(rule,true),out reason)){WeaponHitRecoveryReason=reason;return;}
  if(ApplyDerivedRecovery(damage,recipient,(uint)amount,native,"source-nominal-pair-reference-unvalidated","The same confirmed weaponskill target produced its original selected nominal-pair recovery"))AppliedWeaponHitRecoveries++;
 }
}

