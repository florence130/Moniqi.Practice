#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;using FFXIVClientStructs.FFXIV.Client.Game.Character;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;
public sealed record CombatResurrectionPlan(Guid ExecutionId,CombatActorToken Source,CombatActorToken Target,uint ActionId,long DeathRevision,uint Health,uint Mana,uint MaxHealth,uint MaxMana,ushort WeaknessStatusId,string Profile);
public sealed record CombatConfirmedResurrection(Guid ExecutionId,CombatActorToken Source,CombatActorToken Target,uint ActionId,uint GlobalSequence,long DeathRevision,long LifeRevision,uint Health,uint Mana,uint MaxHealth,uint MaxMana,ushort WeaknessStatusId,double WorldTime,string Profile);
public interface ICombatResurrectionTransport
{
 long? ReadResurrectionDeathRevision(CombatActorToken target);
 CombatResurrectionPlan? PrepareResurrection(CombatActorToken source,CombatActorToken target,CombatResurrectionRule rule,out string reason);
 CombatConfirmedResurrection CommitResurrection(CombatResurrectionPlan plan,uint globalSequence);
 void AbandonResurrection(CombatResurrectionPlan plan);
 event Action<CombatConfirmedResurrection>? ResurrectionConfirmed;
 bool ResurrectionCurrent(CombatConfirmedResurrection receipt);
 bool TryReadResurrectionMana(CombatActorToken actor,out uint mana,out long lifeRevision);
 bool ResurrectionOwnershipPending(CombatActorToken actor);
 CombatNumericProfile ProjectResurrectionAttributes(CombatActorToken actor,CombatNumericProfile original,out int primaryPercent,double? snapshotWorldTime=null);
 void ObserveResurrectedAction(CombatActorToken actor,uint actionId);
}
public sealed partial class OwnedWorldCombatTransport:ICombatResurrectionTransport
{
 private sealed class ResurrectionBinding(CombatResurrectionPlan plan,CombatEffectLeaseIdentity lease,ICombatEffectOwnership native)
 {public CombatResurrectionPlan Plan=plan;public CombatEffectLeaseIdentity Lease=lease;public ICombatEffectOwnership Native=native;public SimStatus? Penalty,Immunity;public bool Retiring;public string? Failure;public long LifeRevision;public Action<uint>? ActionObserver;}
 private sealed record AttributeWindow(CombatActorToken Actor,long LifeRevision,double Start,double End,int Percent);
 private readonly List<AttributeWindow> resurrectionAttributes=[];
 private readonly Dictionary<Guid,CombatResurrectionPlan> resurrectionPlans=[];
 private readonly Dictionary<CombatActorToken,ResurrectionBinding> resurrected=[];
 private readonly Dictionary<Guid,CombatConfirmedResurrection> resurrectionReceipts=[];
 public event Action<CombatConfirmedResurrection>? ResurrectionConfirmed;
 public long? ReadResurrectionDeathRevision(CombatActorToken target)=>TryRead(target,out var a,out _)&&a is{Alive:false,Health:0,PartyMember:true,LocalPlayer:false,Hostile:false}&&Get(target).Actor is SimPartyNpc npc&&npc.Dead?npc.LifeRevision:null;
 public void AbandonResurrection(CombatResurrectionPlan plan)=>resurrectionPlans.Remove(plan.ExecutionId);
 private bool CorpseCurrent(CombatResurrectionPlan plan)
 {if(!TryRead(plan.Source,out var source,out _)||source is not{Alive:true,Hostile:false}||!TryRead(plan.Target,out var target,out _)||target is not{Alive:false,Health:0,Hostile:false,PartyMember:true,LocalPlayer:false}||target.MaxHealth!=plan.MaxHealth)return false;var b=Get(plan.Target);return b.Actor is SimPartyNpc&&b.Actor.Dead&&b.Actor.LifeRevision==plan.DeathRevision&&b.Proxy.Mana==0&&b.Proxy.MaxMana==plan.MaxMana&&b.Proxy is ICombatLifeReadback read&&read.TryReadCombatLife(out var life)&&life.Mode==(byte)CharacterModes.Dead&&life.Health==0&&b.Proxy is ICombatStatusReadback statuses&&statuses.ReadCombatStatuses() is{Count:0}&&!b.Actor.ActiveStatuses.Any()&&Census(plan.Target,null,out _,true);}
 public CombatResurrectionPlan? PrepareResurrection(CombatActorToken source,CombatActorToken target,CombatResurrectionRule rule,out string reason)
 {
  reason="Resurrection requires the exact dead owned party NPC; local-player offer/acceptance is not implemented.";
  if(resurrectionPlans.Count>=4096||resurrectionReceipts.Count>=8192||resurrectionAttributes.Count>=8192||!Ready||source==target||!TryRead(source,out var caster,out _)||caster is not{Alive:true,Hostile:false}||!TryRead(target,out var corpse,out _)||corpse is not{Alive:false,Health:0,Hostile:false,PartyMember:true,LocalPlayer:false,MaxHealth:>0})return null;
  var b=Get(target);var d=CombatResurrectionRules.Embedded.Data;
  if(b.Proxy is not ICombatLifeReadback lifeReader||!lifeReader.TryReadCombatLife(out var life)||life.Mode!=(byte)CharacterModes.Dead||!Census(target,null,out reason,true)){reason="Corpse native death mode or exact shield context is not confirmed: "+reason;return null;}
  if(b.Actor is not SimPartyNpc||!b.Actor.Dead||b.Proxy.Mana!=0||b.Proxy.MaxMana==0||b.Proxy is not ICombatEffectOwnership||b.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)return null;
  if(resurrected.ContainsKey(target)||rows.Count!=0||b.Actor.ActiveStatuses.Any()){reason="A corpse with unresolved native/logical status ownership is preserved.";return null;}
  var casterJob=CombatJobCatalog.Find(Get(source).Proxy.ClassJob)?.Key;
  if(casterJob==null||CombatResurrectionRules.Embedded.Find(casterJob,rule.ActionId,rule.MinimumLevel)!=rule){reason="Resurrection source action/job/level does not match its reviewed rule.";return null;}
  var penalty=b.Actor.LastDeathStatuses.Any(s=>s==d.WeaknessStatus||s==d.BrinkStatus)?d.BrinkStatus:d.WeaknessStatus;
  var plan=new CombatResurrectionPlan(Guid.NewGuid(),source,target,rule.ActionId,b.Actor.LifeRevision,Math.Max(1,(uint)((ulong)b.Proxy.MaxHealth*(uint)d.HealthPercent/100)),(uint)((ulong)b.Proxy.MaxMana*(uint)d.ManaPercent/100),b.Proxy.MaxHealth,b.Proxy.MaxMana,penalty,d.Profile);
  if(resurrectionPlans.Values.Any(p=>p.Target==target&&p.DeathRevision==plan.DeathRevision)){reason="This exact corpse already has a pending application.";return null;}
  resurrectionPlans.Add(plan.ExecutionId,plan);reason="Exact owned NPC corpse prepared under explicitly uncalibrated immediate reference acceptance.";return plan;
 }
 public CombatConfirmedResurrection CommitResurrection(CombatResurrectionPlan plan,uint globalSequence)
 {
  if(globalSequence==0||!resurrectionPlans.Remove(plan.ExecutionId,out var stored)||!ReferenceEquals(plan,stored)||!CorpseCurrent(plan))throw new InvalidOperationException("Resurrection confirmation lost its exact corpse/revision/maximum; no mutation or replay");
  var b=Get(plan.Target);var native=(ICombatEffectOwnership)b.Proxy;var lease=new CombatEffectLeaseIdentity(worldId,generation(),plan.Target.InstanceId,plan.ExecutionId,plan.Target.EntityId,plan.Target.GameObjectId,"source-resurrection-reference");
  if(!native.AcquireEffectOwnership(lease,globalSequence,out var reason))throw new InvalidOperationException(reason);
  var owned=new ResurrectionBinding(plan,lease,native);resurrected.Add(plan.Target,owned);b.Actor.RegisterLifeCleanup(owned,()=>RetireResurrection(plan.Target,owned));
  owned.ActionObserver=action=>{try{ValidateResurrection(plan.Target,owned);ObserveResurrectedAction(plan.Target,action);}catch(Exception error){MarkResurrectionUncertain(plan.Target,error.Message);throw;}};b.Actor.ActionBegan+=owned.ActionObserver;
  try{
   if(!native.BeginEffectMutation(lease,out reason))throw new InvalidOperationException(reason);
   b.Actor.AcceptOwnedNpcResurrection(plan.DeathRevision,plan.Health,plan.Mana);owned.LifeRevision=b.Actor.LifeRevision;
   var d=CombatResurrectionRules.Embedded.Data;var provider=Get(plan.Source).Actor.GameObjectId;
   owned.Penalty=b.Actor.AddStatus(plan.WeaknessStatusId,d.WeaknessSeconds,1,true,provider,broadcastAddEvent:false)??throw new InvalidOperationException("Resurrection penalty status could not attach");
   owned.Immunity=b.Actor.AddStatus(d.TranscendentStatus,d.TranscendentSeconds,1,true,provider,broadcastAddEvent:false)??throw new InvalidOperationException("Resurrection immunity status could not attach");
   var primary=100-(plan.WeaknessStatusId==d.BrinkStatus?d.BrinkReductionPercent:d.WeaknessReductionPercent);
   var window=new AttributeWindow(plan.Target,owned.LifeRevision,world.Events.Elapsed,world.Events.Elapsed+d.WeaknessSeconds,primary);resurrectionAttributes.Add(window);
   owned.Penalty.Ended+=_=>{var i=resurrectionAttributes.IndexOf(window);if(i>=0)resurrectionAttributes[i]=window with{End=Math.Min(window.End,world.Events.Elapsed)};ResurrectionStatusEnded(plan.Target,owned);};owned.Immunity.Ended+=_=>ResurrectionStatusEnded(plan.Target,owned);
   b.Actor.FlushPendingStatuses();ValidateResurrection(plan.Target,owned);
   if(b.Proxy is not ICombatLifeReadback accepted||!accepted.TryReadCombatLife(out var life)||life.Mode!=(byte)CharacterModes.Normal||life.Health!=plan.Health||life.Mana!=plan.Mana)throw new InvalidOperationException("Native resurrection did not confirm the original actor normal mode and accepted HP/MP");
   Confirm(plan.Target,globalSequence,0,plan.Health);
   if(!TryRead(plan.Target,out var after,out _)||after is not{Alive:true}||after.Health!=plan.Health||after.MaxHealth!=plan.MaxHealth||b.Proxy.Mana!=plan.Mana||b.Proxy.MaxMana!=plan.MaxMana)throw new InvalidOperationException("Resurrection final indexed HP/MP/max readback differs from accepted reference state");
   var receipt=new CombatConfirmedResurrection(plan.ExecutionId,plan.Source,plan.Target,plan.ActionId,globalSequence,plan.DeathRevision,owned.LifeRevision,plan.Health,plan.Mana,plan.MaxHealth,plan.MaxMana,plan.WeaknessStatusId,world.Events.Elapsed,plan.Profile);resurrectionReceipts.Add(receipt.ExecutionId,receipt);ResurrectionConfirmed?.Invoke(receipt);return receipt;
  }catch(Exception error){owned.Failure=error.Message;native.FailEffectOwnership(lease,error.Message);throw;}
 }
 private void ValidateResurrection(CombatActorToken target,ResurrectionBinding owned)
 {
  if(owned.Failure!=null)throw new InvalidOperationException(owned.Failure);var b=Get(target);
  if(!owned.Native.EffectOwnershipCurrent(owned.Lease,out var reason)||b.Actor.LifeRevision!=owned.LifeRevision||b.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} rows)throw new InvalidOperationException("Resurrection status effect lost its current native actor/revision: "+reason);
  foreach(var status in new[]{owned.Penalty,owned.Immunity}.Where(s=>s!=null).Cast<SimStatus>()){
   var native=rows.Where(s=>s.StatusId==status.StatusId).ToArray();var logical=b.Actor.ActiveStatuses.Where(s=>s.StatusId==status.StatusId).ToArray();
   if(status.IsActive?(native.Length!=1||logical.Length!=1||!ReferenceEquals(logical[0],status)||native[0].SourceEntityId!=owned.Plan.Source.EntityId):(native.Length!=0||logical.Length!=0))throw new InvalidOperationException("Resurrection native/logical status/provider identity changed");
  }
 }
 private void ResurrectionStatusEnded(CombatActorToken target,ResurrectionBinding owned)
 {
  if(owned.Retiring)return;
  try{var b=Get(target);b.Actor.FlushPendingStatuses();ValidateResurrection(target,owned);if(owned.Penalty is{IsActive:false}&&owned.Immunity is{IsActive:false})RetireResurrection(target,owned);}
  catch(Exception error){owned.Failure=error.Message;owned.Native.FailEffectOwnership(owned.Lease,error.Message);throw;}
 }
 private void RetireResurrection(CombatActorToken target,ResurrectionBinding owned)
 {
  if(owned.Retiring)return;if(owned.Failure!=null)throw new InvalidOperationException("Uncertain resurrection blocks false retirement: "+owned.Failure);owned.Retiring=true;
  try{var b=VitalBinding(target,true);if(!owned.Native.EffectOwnershipCurrent(owned.Lease,out var reason))throw new InvalidOperationException(reason);
   if(b.Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} before)throw new InvalidOperationException("Retirement native status readback unavailable");
   foreach(var status in new[]{owned.Penalty,owned.Immunity}.Where(s=>s!=null).Cast<SimStatus>()){
    if(before.Any(s=>s.StatusId==status.StatusId&&(s.SourceEntityId!=owned.Plan.Source.EntityId||!status.IsActive))||b.Actor.ActiveStatuses.Any(s=>s.StatusId==status.StatusId&&!ReferenceEquals(s,status)))throw new InvalidOperationException("Retirement preserves unknown native/logical resurrection statuses");
    if(status.IsActive)status.Despawn();
   }
   b.Actor.FlushPendingStatuses();if(read.ReadCombatStatuses() is not{} after||after.Any(s=>CombatResurrectionRules.Embedded.Statuses.Contains(s.StatusId)))throw new InvalidOperationException("Resurrection retirement did not confirm status absence");
   if(!owned.Native.ReleaseEffectOwnership(owned.Lease,out reason))throw new InvalidOperationException(reason);resurrected.Remove(target);b.Actor.UnregisterLifeCleanup(owned);b.Actor.ActionBegan-=owned.ActionObserver;
  }catch(Exception error){owned.Failure=error.Message;owned.Native.FailEffectOwnership(owned.Lease,error.Message);throw;}finally{owned.Retiring=false;}
 }
 public bool ResurrectionOwnershipPending(CombatActorToken actor)=>resurrected.ContainsKey(actor);
 public bool TryReadResurrectionMana(CombatActorToken actor,out uint mana,out long lifeRevision)
 {mana=0;lifeRevision=0;if(!TryRead(actor,out var alive,out _)||alive is not{Alive:true,PartyMember:true,LocalPlayer:false})return false;var b=Get(actor);if(!resurrectionReceipts.Values.Any(r=>r.Target==actor&&r.LifeRevision==b.Actor.LifeRevision))return false;if(resurrected.TryGetValue(actor,out var owned))ValidateResurrection(actor,owned);mana=b.Proxy.Mana;lifeRevision=b.Actor.LifeRevision;return mana<=b.Proxy.MaxMana;}
 public bool ResurrectionCurrent(CombatConfirmedResurrection receipt)
 {if(!resurrectionReceipts.TryGetValue(receipt.ExecutionId,out var actual)||actual!=receipt||!TryRead(receipt.Target,out var actor,out _)||actor is not{Alive:true})return false;var b=Get(receipt.Target);return b.Actor.LifeRevision==receipt.LifeRevision&&b.Proxy.Mana==receipt.Mana&&b.Proxy.Health==receipt.Health;}
 public CombatNumericProfile ProjectResurrectionAttributes(CombatActorToken actor,CombatNumericProfile original,out int primaryPercent,double? snapshotWorldTime=null)
 {primaryPercent=100;var b=Get(actor);if(resurrected.TryGetValue(actor,out var owned))ValidateResurrection(actor,owned);var time=snapshotWorldTime??world.Events.Elapsed;if(!double.IsFinite(time)||time>world.Events.Elapsed+.001)throw new InvalidOperationException("Primary-attribute snapshot time is outside its observed world clock");var windows=resurrectionAttributes.Where(w=>w.Actor==actor&&(snapshotWorldTime!=null||w.LifeRevision==b.Actor.LifeRevision)&&time>=w.Start&&time<w.End).ToArray();if(windows.Length>1)throw new InvalidOperationException("Overlapping resurrection attribute ownership is unresolved");if(windows.Length==0)return original;primaryPercent=windows[0].Percent;return original with{MainStat=Math.Max(1,(int)((long)original.MainStat*primaryPercent/100)),Source=original.Source+"; owned resurrection primary-attribute penalty"};}
 public void ObserveResurrectedAction(CombatActorToken actor,uint actionId)
 {if(actionId==0||!resurrected.TryGetValue(actor,out var owned)||owned.Immunity is not{IsActive:true})return;ValidateResurrection(actor,owned);owned.Immunity.Despawn();}
 private bool ResurrectionImmune(CombatActorToken actor)=>resurrected.TryGetValue(actor,out var owner)&&owner.Immunity is{IsActive:true};
 private bool TryPrepareResurrectionPrevention(CombatActorToken actor,uint amount,CombatLethalProtectionApplicability applicability,out CombatDeathDamageQuote? quote,out string reason)
 {
  quote=null;reason="No active confirmed resurrection immunity";if(!ResurrectionImmune(actor))return true;
  try{var owner=resurrected[actor];ValidateResurrection(actor,owner);if(applicability==CombatLethalProtectionApplicability.Unknown){reason="Resurrection immunity requires reviewed attack applicability before shield consumption";return false;}if(applicability==CombatLethalProtectionApplicability.Bypass){reason="Explicit bypass retains actual ordinary damage/KO";return true;}
   if(!TryRead(actor,out var target,out _)||target is not{Alive:true})throw new InvalidOperationException("Resurrection immunity recipient is stale or dead");
   var state=new CombatDeathProtectionState(owner.Plan.ExecutionId.ToString("N"),owner.Immunity!.Revision+1,"resurrection-immunity",owner.Immunity.StatusId,owner.Immunity.RemainingTime);
   quote=new(actor,state,target.Health,target.MaxHealth,amount,target.Health,JsonSerializer.SerializeToElement(new{profile=owner.Plan.Profile,execution=owner.Plan.ExecutionId}),true);reason="Confirmed resurrection immunity prevents eligible damage before shields and reactions";return true;
  }catch(Exception error){reason=error.Message;return false;}
 }
 private bool ResurrectionQuoteCurrent(CombatDeathDamageQuote quote)
 {if(!resurrected.TryGetValue(quote.Target,out var owner)||!ResurrectionImmune(quote.Target)||quote.State.Instance!=owner.Plan.ExecutionId.ToString("N")||quote.State.Revision!=owner.Immunity!.Revision+1||quote.State.StatusId!=owner.Immunity.StatusId||!quote.Immune||!TryRead(quote.Target,out var target,out _)||target is not{Alive:true}||target.Health!=quote.BeforeHealth||target.MaxHealth!=quote.Maximum)return false;ValidateResurrection(quote.Target,owner);return true;}
 private void MarkResurrectionUncertain(CombatActorToken target,string reason){if(resurrected.TryGetValue(target,out var owner)){owner.Failure=reason;owner.Native.FailEffectOwnership(owner.Lease,reason);}}

}


