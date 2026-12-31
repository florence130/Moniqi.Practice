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
 internal bool HasWeaponRecoveryRampart(CombatActorToken source)=>
  HasSelfRecoveryModelStatus(source,1191,"RAMPART")&&Get(source).Proxy is ICombatStatusReadback read&&
  read.ReadCombatStatuses()?.Any(r=>r.StatusId==1191&&r.SourceEntityId==source.EntityId&&float.IsFinite(r.RemainingTime)&&r.RemainingTime>0)==true;
 public bool HasWeaponRecoveryProvider(CombatActorToken source,CombatWeaponHitRecoveryRule rule,out string reason)
 {
  reason="The original recovery provider status is no longer natively confirmed.";
  if(!Ready||!IsFrameworkThread||!TryRead(source,out var actor,out _)||actor is not{Alive:true,Hostile:false,PartyMember:true}||CombatJobCatalog.Find(Get(source).Proxy.ClassJob)?.Key!=rule.Job||Get(source).Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return false;
  if(rule.LinkedResource!=null)return friendlyLinks.TryGetValue((source,rule.Resource),out var linked)&&FriendlyLinkSourcePresent(source,linked.Rule);
  return HasSelfRecoveryModelStatus(source,rule.StatusId,rule.Resource)&&rows.Count(r=>r.StatusId==rule.StatusId)==1&&
   rows.Any(r=>r.StatusId==rule.StatusId&&r.SourceEntityId==source.EntityId&&float.IsFinite(r.RemainingTime)&&r.RemainingTime>0);
 }
 private bool NeutralWeaponPartyEffect(CombatActorToken target,ushort sid,uint provider,int stacks)
 {
  // These grants affect outgoing attacks, chakra or incoming damage. The source rolls the heal independently.
  var mitigation=CombatPartyMitigationRules.Embedded.ByStatus(sid);
  if(mitigation==null&&sid!=1182&&!CombatDerivedRecoveryContexts.Embedded.Allows(CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,sid))return false;
  return partyEffectStates.Count(p=>
  {
   var grant=p.Key.Grant;var source=grant.Source;var state=p.Value;
   if(p.Key.Target!=target||grant.StatusId!=sid||source.EntityId!=provider||state.Expires<=world.Events.Elapsed||
      state.Stacks!=stacks||state.Status.Stacks!=stacks||!state.Status.IsActive||state.Status.RemainingTime<=0||
      !TryRead(source,out var owner,out _)||owner is not{Hostile:false,PartyMember:true}||
      !ReferenceEquals(Get(target).Actor.FindStatus(sid,Get(source).Actor.GameObjectId),state.Status))return false;
   var jobId=Get(source).Proxy.ClassJob;
   if(mitigation!=null)return jobId==mitigation.JobId&&grant.SourceKey==mitigation.Resource;
   return sid switch
   {
    786=>jobId==22&&grant.SourceKey=="BATTLE_LITANY",
    141=>jobId==23&&grant.SourceKey=="BATTLE_VOICE",
    2218=>jobId==23&&grant.SourceKey=="ARMYS_PAEON",
    2964=>jobId==23&&grant.SourceKey=="RADIANT_FINALE",
    1185=>jobId==20&&grant.SourceKey=="BROTHERHOOD",
    1182=>jobId==20&&grant.SourceKey=="MEDITATIVE_BROTHERHOOD",
    _=>false
   };
  })==1;
 }
 public bool HasWeaponRecoveryContext(CombatActorToken target,IReadOnlyList<CombatWeaponRecoveryStatusPermit> permits,out string reason)
  =>HasWeaponRecoveryContext(target,permits,false,null,out reason);
 internal bool HasWeaponRecoveryContext(CombatActorToken target,IReadOnlyList<CombatWeaponRecoveryStatusPermit> permits,
  bool sharedRules,CombatPartyBuffCoordinator? received,out string reason)
 {
  reason="Weapon recovery needs its living owned friendly recipient and native status readback.";
  if(!Ready||!IsFrameworkThread||!TryRead(target,out var actor,out _)||actor is not{Alive:true,Hostile:false,PartyMember:true}||Get(target).Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return false;
  var logical=Get(target).Actor.ActiveStatuses.Where(s=>s.IsActive).ToArray();
  if(rows.Count!=logical.Length||logical.Any(s=>rows.Count(n=>n.StatusId==s.StatusId&&n.SourceEntityId==(uint)s.SourceObject.Id)!=1)){reason="Weapon recovery native/logical status providers disagree.";return false;}
  IReadOnlyList<CombatPartyBuffObservation>? modifiers=null;
  if(received!=null&&rows.Any(r=>r.StatusId!=87&&HealingStatusRules.Received.Contains(r.StatusId)))
  {
   try
   {
    // ForRecipient shifts the last observed instant to the supplied clock origin.
    var active=received.ForRecipient(target,0).Where(w=>w.Start<=0&&w.End>0).Select(w=>w.StatusId).ToHashSet();
    modifiers=ReadReceivedHealingEffects(target).Where(m=>active.Contains(m.StatusId)).ToArray();
   }
   catch(InvalidOperationException error){reason=error.Message;return false;}
  }
  bool Known(ushort sid,uint provider,int stacks,float remaining)
  {
   if(OwnedNeutralHitStatus(target,sid,provider))return true;
   if(sharedRules&&float.IsFinite(remaining)&&remaining>0)
   {
    if(NeutralWeaponPartyEffect(target,sid,provider,stacks))return true;
    // Thrill retains its original self permit. Other received modifiers belong only to the source snapshot.
    if(sid!=87&&HealingStatusRules.Received.Contains(sid)&&modifiers?.Any(m=>m.Target==target&&m.StatusId==sid&&
       m.Source.EntityId==provider&&m.Stacks==stacks&&TryRead(m.Source,out var owner,out _)&&owner is{Hostile:false,PartyMember:true})==true)return true;
   }
   if(sid==CombatDsrTankStatusRules.StemTheFlow&&permits.Any(p=>p.StatusId==1858&&p.Provider.EntityId==provider)&&
      ConfirmedNascentStatus(target,sid,provider))return true;
   if(sid==2680)return false; // Only the live exact shield may authorize Stem the Tide.
   if(provider==target.EntityId&&permits.Any(p=>p.StatusId==1858)&&HasSelfRecoveryModelStatus(target,sid)&&
      (Get(target).Proxy.ClassJob switch
      {
       19=>sid is 1902 or 3827 or 3828 or 1368 or 3019,
       32=>sid is 1972 or 3836 or 3837,
       37=>sid is 1831 or 1842 or 1843 or 1844 or 3839,
       _=>false
      }))return true;
   var permit=permits.SingleOrDefault(p=>p.StatusId==sid&&p.Provider.EntityId==provider);if(permit==null||!TryRead(permit.Provider,out _,out _))return false;
   var status=Get(target).Actor.FindStatus(sid,Get(permit.Provider).Actor.GameObjectId);if(status==null)return false;
   if(modelStatuses.TryGetValue((permit.Provider,target,permit.Resource),out var modeled)&&modeled.Id==sid&&ReferenceEquals(modeled.Status,status)&&status.IsActive)return true;
   if(friendlyLinks.TryGetValue((permit.Provider,permit.Resource),out var link)&&ReferenceEquals(target==permit.Provider?link.SourceStatus:link.Target==target?link.RecipientStatus:null,status)&&status.IsActive)return true;
   return OwnedVitalStatus(permit.Provider,target,status)&&OwnedVitalHealingStatus(permit.Provider,target,status);
  }
  var unknown=rows.Where(s=>!Known(s.StatusId,s.SourceEntityId,s.Param,s.RemainingTime)).Select(s=>s.StatusId).Distinct().Order().ToArray();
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
  // Only the exact shield owns visibility, even if the model timer outlives the shield.
  if(job=="WAR"&&profile.Level is 90 or 100&&transport is OwnedWorldCombatTransport)friendlyEffects["STEM_THE_TIDE"]=[];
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
  if(job=="WAR"&&profile.Level is 90 or 100)permits.Add(new(source,"RAMPART",1191));
  permits.AddRange(CombatMaxHealthRules.Embedded.Rules.Where(r=>r.Job==job&&r.ReceivedHealingModifier!=null).Select(r=>new CombatWeaponRecoveryStatusPermit(source,r.Resource,r.StatusId)));
  return permits;
 }
 private bool WeaponRecoveryContext(ICombatWeaponRecoveryTransport native,CombatWeaponHitRecoveryRule rule,CombatActorToken target,bool selected,out string reason)
 {
  var permits=WeaponRecoveryPermits(rule,selected);
  if(job!="WAR"||profile.Level is not (90 or 100)||native is not OwnedWorldCombatTransport owned)
   return native.HasWeaponRecoveryContext(target,permits,out reason);
  var received=!selected&&target==source&&receivedHealingTargets.Contains(source)&&receivedHealingWindows?.Revision==receivedHealingRevision
   ?receivedHealingWindows:null;
  return owned.HasWeaponRecoveryContext(target,permits,true,received,out reason);
 }
 private void ApplyConfirmedWeaponRecovery(JsonElement potency,CombatResolutionResult damage,CombatActorToken enemy)
 {
  if(!potency.TryGetProperty("weaponHitRecovery",out var tag)||tag.ValueKind!=JsonValueKind.Object)return;
  var rule=weaponHitRecoveryRules.SingleOrDefault(r=>r.Resource==tag.GetProperty("resource").GetString());var grant=tag.GetProperty("grant").GetString()!;
  if(rule==null||tag.GetProperty("statusId").GetUInt16()!=rule.StatusId||tag.GetProperty("profile").GetString()!=WeaponRecoveryProfile||tag.GetProperty("origin").GetString()!=OriginOf(potency)||tag.GetProperty("time").GetDouble()!=potency.GetProperty("applicationTime").GetDouble()||damage.SourceEntityId!=source.EntityId||damage.TargetEntityId!=enemy.EntityId||damage.ActionId!=potency.GetProperty("actionId").GetUInt32())throw new InvalidOperationException("Weapon recovery lost its exact confirmed hostile application");
  if(damage.State!="applied"||damage.GlobalSequence==0||!confirmedInputs.Contains(grant)||cancelledInputs.Contains(grant)||!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true})return;
  if(damage.AppliedDelta==0&&damage.ShieldAbsorbed==0){WeaponHitRecoveryReason="A zero-health-delta receipt does not distinguish successful shield absorption from miss, protection or immunity; no hit is invented.";return;}
  if(transport is not ICombatWeaponRecoveryTransport native)return;
  if(!native.HasWeaponRecoveryProvider(source,rule,out var providerReason)){WeaponHitRecoveryReason=providerReason;return;}
  var current=rule.LinkedResource!=null&&friendlyBindings.TryGetValue(rule.LinkedResource,out var binding)?binding:default;
  if(rule.LinkedResource!=null&&(current.Rule==null||transport is not ICombatFriendlyLinkTransport links||!links.FriendlyLinkSourcePresent(source,current.Rule))){WeaponHitRecoveryReason="The independent source recovery status is no longer natively confirmed.";return;}
  if(!WeaponRecoveryContext(native,rule,source,false,out var reason)){WeaponHitRecoveryReason=reason;return;}
  if(!enemyNumbers.TryGetValue(enemy,out var index))throw new InvalidOperationException("Weapon recovery target is no longer its original source number");
  var response=dispatch(new{op="confirmedWeaponRecovery",id,profile=WeaponRecoveryProfile,instance=tag.GetProperty("instance").GetString(),origin=OriginOf(potency),grant,time=tag.GetProperty("time").GetDouble(),target=index,receipt=damage.ExecutionId.ToString("N"),successfulApplication=true});
  if(response.TryGetProperty("duplicate",out var duplicate)&&duplicate.GetBoolean())return;
  var calc=CombatSourceHealingCalculator.Calculate(response.GetProperty("base").GetInt32(),NumericProfileAt(potency,out _));if(!calc.Supported)throw new InvalidOperationException(calc.Reason);
  // Normalized potency includes received modifiers and critical healing. Apply Enhanced Rampart once before copying the nominal heal.
  var rampart=job=="WAR"&&profile.Level==100&&native is OwnedWorldCombatTransport owned&&owned.HasWeaponRecoveryRampart(source)?1.15m:1m;
  var amount=decimal.Floor(calc.Baseline*response.GetProperty("normalized").GetDecimal()*rampart/response.GetProperty("base").GetInt32());if(amount<=0||amount>0xFFFFFF)throw new InvalidOperationException("Flat weapon recovery exceeds the native HP encoding");
  amount=BonusForInput(OriginOf(potency)).Healing((uint)amount);
  WeaponHitRecoveryReason=response.GetProperty("reason").GetString();
  if(ApplyDerivedRecovery(damage,source,(uint)amount,native,"source-flat-weaponskill-healing-reference-unvalidated","One successful weaponskill target produced source Potency healing without replay"))AppliedWeaponHitRecoveries++;
  if(rule.LinkedResource==null||response.GetProperty("link").ValueKind!=JsonValueKind.Object)return;
  var captured=response.GetProperty("link");var recipient=current.Binding.Recipient(captured.GetProperty("instance").GetString()!);
  if(recipient==null||current.Binding.Current?.Sequence!=captured.GetProperty("grant").GetString()||transport is not ICombatFriendlyLinkTransport paired||!paired.FriendlyLinkPresent(source,current.Rule,recipient)){WeaponHitRecoveryReason="The selected secondary recipient retired; the independent source recovery remains.";return;}
  if(!WeaponRecoveryContext(native,rule,recipient,true,out reason)){WeaponHitRecoveryReason=reason;return;}
  if(ApplyDerivedRecovery(damage,recipient,(uint)amount,native,"source-nominal-pair-reference-unvalidated","The same confirmed weaponskill target produced its original selected nominal-pair recovery"))AppliedWeaponHitRecoveries++;
 }
}

