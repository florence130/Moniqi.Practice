#nullable enable
using System;using System.Collections.Generic;using System.Collections.Immutable;using System.Linq;using System.Numerics;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatAuraHealingRule(string Job,string ActionKey,uint ActionId,int MinimumLevel,string ChannelResource,string PeriodicResource,ushort ChannelStatusId,ushort RecipientStatusId,float Radius,int Potency,string SpeedStat,double RecipientDuration,bool ExplicitOnly=false);
public interface ICombatAuraHealingTransport:ICombatGroundFieldTransport
{void ConfigureAuraResources(IReadOnlyList<CombatAuraHealingRule> rules);}
public sealed partial class OwnedWorldCombatTransport:ICombatAuraHealingTransport
{
 private readonly HashSet<(string Job,string Resource)> ownedAuraResources=[];
 public void ConfigureAuraResources(IReadOnlyList<CombatAuraHealingRule> rules){foreach(var r in rules){ownedAuraResources.Add((r.Job,r.ChannelResource));ownedAuraResources.Add((r.Job,r.PeriodicResource));}}
}
public sealed partial class CombatJobModelBridge
{
 public const string AuraProfile="cn-2026.10.06-source-dynamic-aura-reference-v1";
 private sealed record AuraInput(CombatAuraHealingRule Rule,string Instance,ImmutableArray<CombatActorToken> Recipients,Vector3 Position,float Rotation)
 {
  internal bool ChannelEnded;
 }
 private readonly List<CombatAuraHealingRule> auraHealingRules=[];
 private readonly Dictionary<string,AuraInput> auraInputs=[];
 private readonly HashSet<string> retiredAuras=[];
 private readonly Dictionary<(string Instance,CombatActorToken Target,ushort Status),double> auraStatuses=[];
 public IReadOnlyList<CombatAuraHealingRule> AuraHealingRules=>auraHealingRules;
 public string? AuraHealingReason{get;private set;}
 public JsonElement ActiveAuras=>snapshot.TryGetProperty("auras",out var a)?a:default;
 private void InitializeAuraHealing()
 {
  var catalog=dispatch(new{op="auraCatalog"});
  if(catalog.GetProperty("Profile").GetString()!=AuraProfile||catalog.GetProperty("GameVersion").GetString()!=profile.GameVersion||catalog.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")throw new InvalidOperationException("Unreviewed dynamic aura profile");
  var rules=catalog.GetProperty("Rules").Deserialize<CombatAuraHealingRule[]>()??[];
  if(rules.Length==0||rules.Any(r=>!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.ActionId is 0 or >65535||r.MinimumLevel is <1 or >100||r.ChannelStatusId==0||r.RecipientStatusId==0||r.Radius is <=0 or >50||r.Potency<=0||r.SpeedStat is not("sks" or "sps")||r.RecipientDuration is <=0 or >120))throw new InvalidOperationException("Invalid dynamic aura contract");
  auraHealingRules.AddRange(rules.Where(r=>r.Job==job&&profile.Level>=r.MinimumLevel));
  if(transport is ICombatAuraHealingTransport native)native.ConfigureAuraResources(auraHealingRules);
 }
 private bool AuraInside(AuraInput input,CombatActorToken token)=>transport.TryRead(source,out var owner,out _)&&owner is{Alive:true}&&transport.TryRead(token,out var t,out _)&&t is{Alive:true,PartyMember:true,Hostile:false}&&Vector3.Distance(owner.Position,t.Position)<=input.Rule.Radius+t.HitboxRadius;
 private object? PrepareAuraInput(CombatJobModelAction action,string origin,bool healing,IReadOnlyList<CombatActorToken> requested,IReadOnlyList<CombatActorToken> friends,CombatJobActionMetadata native,CombatActorState caster)
 {
  var rule=auraHealingRules.SingleOrDefault(r=>r.ActionId==action.ActionId);if(rule==null)return null;
  if(!healing||native is not{HasTargetPermissions:true,CanTargetSelf:true,Range:0,CastType:7}||native.EffectRange!=rule.Radius||transport is not ICombatAuraHealingTransport||friends.Count is<1 or>8||friends.Distinct().Count()!=friends.Count||!friends.Contains(source)||requested.Any(t=>!friends.Contains(t))||friends.Any(t=>!friendlyParty.Contains(t)||!transport.TryRead(t,out var a,out _)||a is not{PartyMember:true,Hostile:false}))throw new InvalidOperationException("Dynamic aura requires its reviewed self input, exact owned party roster and native radius; no recipient fallback");
  var input=new AuraInput(rule,Guid.NewGuid().ToString("N"),friends.ToImmutableArray(),caster.Position,caster.Rotation);auraInputs.Add(origin,input);
  return new{instance=input.Instance,recipients=input.Recipients.Select(t=>new{token=t.InstanceId.ToString("N"),inside=AuraInside(input,t)}).ToArray()};
 }
 private void SynchronizeAuraGeometry()
 {
  foreach(var input in auraInputs.Values.Where(i=>!retiredAuras.Contains(i.Instance)).ToArray())
  {
   if(!transport.TryRead(source,out var owner,out _)||owner is not{Alive:true}){RetireAura(input);continue;}
   var valid=input.Recipients.Select((t,i)=>(t,i)).Where(v=>friendlyParty.Contains(v.t)&&transport.TryRead(v.t,out var a,out _)&&a is{Alive:true,PartyMember:true,Hostile:false}).ToArray();
   dispatch(new{op="auraGeometry",id,instance=input.Instance,inside=valid.Where(v=>AuraInside(input,v.t)).Select(v=>v.i+1).ToArray(),valid=valid.Select(v=>v.i+1).ToArray(),cancelChannel=!input.ChannelEnded && (owner.Position!=input.Position||owner.Rotation!=input.Rotation)});
  }
 }
 private bool ApplyAuraApplication(JsonElement emitted)
 {
  var origin=Origin(emitted);var p=emitted.GetProperty("args")[0];
  if(origin==null||!auraInputs.TryGetValue(origin,out var input)||p.GetProperty("aura").GetProperty("profile").GetString()!=AuraProfile||p.GetProperty("aura").GetProperty("instance").GetString()!=input.Instance||p.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId)throw new InvalidOperationException("Dynamic aura application lost its exact original input identity");
  if(retiredAuras.Contains(input.Instance)||cancelledInputs.Contains(origin))return false;
  if(!ReleaseStatusInput(origin,input.Rule.ActionId,source))return false;
  SynchronizeAuraStatuses();return true;
 }
 private void SynchronizeAuraStatuses()
 {
  if(Faulted||transport is not ICombatAuraHealingTransport native||!snapshot.TryGetProperty("auras",out var rows))return;
  var now=snapshot.GetProperty("time").GetDouble();var wanted=new HashSet<(string Instance,CombatActorToken Target,ushort Status)>();
  void Keep(AuraInput input,CombatActorToken target,ushort status,double remaining)
  {
   if(!double.IsFinite(remaining)||remaining<=0||!transport.TryRead(target,out var receiver,out _)||receiver is not{Alive:true})return;
   var key=(input.Instance,target,status);wanted.Add(key);var end=now+remaining;
   if(auraStatuses.TryGetValue(key,out var prior)&&Math.Abs(prior-end)<.01){if(native.PeriodicStatusState(source,target,status)!=CombatPeriodicStatusState.Active)AuraHealingReason="The actual owned aura status was removed; no healing until a later original refresh.";return;}
   if(!native.CanAttachGroundFieldStatus(source,target,status,out var reason)){AuraHealingReason=reason;return;}
   if(!native.AddGroundFieldStatus(source,target,status,(float)remaining))throw new InvalidOperationException("Dynamic aura status native confirmation failed without replay");auraStatuses[key]=end;
  }
  foreach(var row in rows.EnumerateArray())
  {
   var origin=row.GetProperty("origin").GetString()!;if(!auraInputs.TryGetValue(origin,out var input)||row.GetProperty("instance").GetString()!=input.Instance)throw new InvalidOperationException("Dynamic aura state references another input lifetime");
   if(retiredAuras.Contains(input.Instance)||!row.GetProperty("applied").GetBoolean()||!confirmedInputs.Contains(origin)||pendingInputs.Contains(origin))continue;
   // The engine's cancel operation affects the current channel globally. Old inputs
   // may still own a lingering HoT but must never cancel a subsequent channel.
   if(!row.GetProperty("channel").GetBoolean())input.ChannelEnded=true;
   if(!input.ChannelEnded)Keep(input,source,input.Rule.ChannelStatusId,row.GetProperty("remaining").GetDouble());
   else if(!row.GetProperty("recipients").EnumerateArray().Any(t=>t.GetProperty("valid").GetBoolean()&&t.GetProperty("value").GetDecimal()>0&&t.GetProperty("remaining").GetDouble()>0))
   {retiredAuras.Add(input.Instance);continue;}
   foreach(var t in row.GetProperty("recipients").EnumerateArray())
   {
    var i=t.GetProperty("index").GetInt32()-1;if(i<0||i>=input.Recipients.Length||t.GetProperty("token").GetString()!=input.Recipients[i].InstanceId.ToString("N"))throw new InvalidOperationException("Dynamic aura recipient identity changed");
    if(t.GetProperty("valid").GetBoolean()&&t.GetProperty("value").GetDecimal()>0)Keep(input,input.Recipients[i],input.Rule.RecipientStatusId,t.GetProperty("remaining").GetDouble());
   }
  }
  foreach(var key in auraStatuses.Keys.Where(k=>!wanted.Contains(k)).ToArray()){native.RemoveGroundFieldStatus(source,key.Target,key.Status);auraStatuses.Remove(key);}
 }
 private bool AuraRecipientAllowed(JsonElement potency,CombatActorToken target)
 {
  if(!potency.TryGetProperty("aura",out var tag)||tag.ValueKind!=JsonValueKind.Object)return true;
  var origin=OriginOf(potency);var index=tag.GetProperty("index").GetInt32()-1;
  if(origin==null||!auraInputs.TryGetValue(origin,out var input)||tag.GetProperty("profile").GetString()!=AuraProfile||tag.GetProperty("instance").GetString()!=input.Instance||tag.GetProperty("origin").GetString()!=origin||index<0||index>=input.Recipients.Length||tag.GetProperty("token").GetString()!=input.Recipients[index].InstanceId.ToString("N"))throw new InvalidOperationException("Dynamic aura tick lost its source-confirmed recipient binding");
  return input.Recipients[index]==target&&friendlyParty.Contains(target)&&!retiredAuras.Contains(input.Instance)&&confirmedInputs.Contains(origin)&&releasedSequences.Contains(origin)&&transport is ICombatPeriodicTransport native&&native.PeriodicStatusState(source,target,input.Rule.RecipientStatusId)==CombatPeriodicStatusState.Active;
 }
 private void RetireAura(AuraInput input)
 {
  if(!retiredAuras.Add(input.Instance))return;dispatch(new{op="retireAura",id,instance=input.Instance});
  if(transport is ICombatGroundFieldTransport native)foreach(var key in auraStatuses.Keys.Where(k=>k.Instance==input.Instance).ToArray()){native.RemoveGroundFieldStatus(source,key.Target,key.Status);auraStatuses.Remove(key);}
 }
 private void ClearAuras(){foreach(var input in auraInputs.Values)RetireAura(input);}
}
