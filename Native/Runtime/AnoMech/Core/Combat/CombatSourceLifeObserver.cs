#nullable enable
using System;using System.Collections.Generic;
namespace AnoMech.Core.Combat;
public interface ICombatSourceLifeObserver
{
 string? ReadSourceLifeBlock(CombatActorToken actor);
 void RetainSourceLifeBlock(CombatActorToken actor,string reason);
 void RegisterSourceLifeObserver(CombatActorToken actor,object owner,Action retire);
 void UnregisterSourceLifeObserver(CombatActorToken actor,object owner);
}
public sealed partial class OwnedWorldCombatTransport:ICombatSourceLifeObserver
{
 internal long? BoundLife(CombatActorToken token) => CurrentProxyBinding(token)?.Actor.LifeRevision;
 // MarkDead advances the revision before native HP is written. A zero HP read alone
 // (for instance during teardown) is not an observed death.
 internal long? CurrentSourceDeath(CombatActorToken token)
 {
  if(!TryRead(token,out var member,out _)||member is not{PartyMember:true,Hostile:false,Alive:false})return null;
  var actor=Get(token).Actor;
  return actor.Dead ? actor.LifeRevision : null;
 }
 internal bool TryReadRevivedSource(CombatActorToken token,long death,out uint mana)
 {
  mana=0;
  if(!Ready||!TryRead(token,out var member,out _)||member is not{PartyMember:true,Hostile:false,Alive:true})return false;
  var b=Get(token);
  if(b.Actor.LifeRevision!=death+1||b.Proxy.Mana>b.Proxy.MaxMana)return false;
  // A partially committed spell raise must never be mistaken for a limit break.
  if(b.Actor.SpellResurrectionLife==b.Actor.LifeRevision&&b.Actor.ConfirmedResurrectionLife!=b.Actor.LifeRevision)return false;
  if(resurrected.TryGetValue(token,out var binding))
  {
   if(binding.Failure!=null||binding.Plan.DeathRevision!=death||!resurrectionReceipts.ContainsKey(binding.Plan.ExecutionId))return false;
   ValidateResurrection(token,binding);
  }
  mana=b.Proxy.Mana;
  return true;
 }
 private readonly System.Collections.Generic.Dictionary<CombatActorToken,string> sourceLifeBlocks=[];
 public string? ReadSourceLifeBlock(CombatActorToken actor){_ = Get(actor);return sourceLifeBlocks.GetValueOrDefault(actor);}
 public void RetainSourceLifeBlock(CombatActorToken actor,string reason){_ = Get(actor);if(string.IsNullOrWhiteSpace(reason))throw new ArgumentException("Source life block needs its exact observed context");sourceLifeBlocks.TryAdd(actor,reason);}
 public void RegisterSourceLifeObserver(CombatActorToken actor,object owner,Action retire)=>Get(actor).Actor.RegisterLifeCleanup(owner,retire);
 public void UnregisterSourceLifeObserver(CombatActorToken actor,object owner){if(bindings.TryGetValue(actor.InstanceId,out var b)&&b.Token==actor)b.Actor.UnregisterLifeCleanup(owner);}
}
