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
 private readonly System.Collections.Generic.Dictionary<CombatActorToken,string> sourceLifeBlocks=[];
 public string? ReadSourceLifeBlock(CombatActorToken actor){_ = Get(actor);return sourceLifeBlocks.GetValueOrDefault(actor);}
 public void RetainSourceLifeBlock(CombatActorToken actor,string reason){_ = Get(actor);if(string.IsNullOrWhiteSpace(reason))throw new ArgumentException("Source life block needs its exact observed context");sourceLifeBlocks.TryAdd(actor,reason);}
 public void RegisterSourceLifeObserver(CombatActorToken actor,object owner,Action retire)=>Get(actor).Actor.RegisterLifeCleanup(owner,retire);
 public void UnregisterSourceLifeObserver(CombatActorToken actor,object owner){if(bindings.TryGetValue(actor.InstanceId,out var b)&&b.Token==actor)b.Actor.UnregisterLifeCleanup(owner);}
}
