#nullable enable
using System;using System.Collections.Generic;using System.Linq;using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Native.Implementations;
internal sealed unsafe partial class BattleCharaProxy:ICombatEffectOwnership
{
 private readonly CombatActorEffectLeases effectLease=new();private object? effectWorld,effectRun;private nint effectActor;private byte effectJob,effectLevel;
 private static readonly HashSet<BattleCharaProxy> effectContexts=[];
 internal static bool EffectContextsPending=>effectContexts.Count!=0;
 internal static object CaptureEffectContexts()=>effectContexts.SelectMany(p=>p.effectLease.Owners.Select(owner=>new{p.Slot,owner.Active,owner.Identity,owner.NativeSequence,owner.AcceptedInputSequence,owner.ResponseConfirmed,owner.MutationStarted,owner.Failure})).ToArray();
 private string? EffectNativeFailure()
 {
  if(!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true||Plugin.Game?.World.Map.IsInInstance!=true)return "Effect ownership requires its contained Framework context";
  var actor=Ptr;if(actor==null||(nint)actor!=effectActor||!ReferenceEquals(effectWorld,Plugin.Game.World)||!ReferenceEquals(effectRun,Plugin.Game.CombatSession??Plugin.Game.LastRun)||actor->ClassJob!=effectJob||actor->Level!=effectLevel)return "Original effect actor/run/job identity changed";
  return effectLease.Validate(actor->EntityId,actor->GetGameObjectId().Id);
 }
 internal static string? ValidateEffectContexts(){foreach(var p in effectContexts)if(p.EffectNativeFailure() is{} failure)return failure;return null;}
 public bool AcquireEffectOwnership(CombatEffectLeaseIdentity identity,uint sequence,out string reason)=>AcquireEffect(identity,sequence,true,out reason);
 public bool AcquirePendingInputOwnership(CombatEffectLeaseIdentity identity,ushort sequence,out string reason)=>AcquireEffect(identity,sequence,false,out reason);
 private bool AcquireEffect(CombatEffectLeaseIdentity identity,uint sequence,bool responseConfirmed,out string reason)
 {
  reason="Effect preparation requires its actual contained active run";if(!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true||Plugin.Game?.World.Map.IsInInstance!=true||Plugin.Game.CombatSession is not{Ended:false} run)return false;
  if(effectLease.Active && EffectNativeFailure() is {} failure){reason=failure;return false;}
  var actor=Ptr;if(actor==null||!effectLease.Acquire(identity,sequence,actor->EntityId,actor->GetGameObjectId().Id,out reason,responseConfirmed))return false;
  effectWorld=Plugin.Game.World;effectRun=run;effectActor=(nint)actor;effectJob=actor->ClassJob;effectLevel=actor->Level;effectContexts.Add(this);return true;
 }
 public bool EffectOwnershipCurrent(CombatEffectLeaseIdentity identity,out string reason){reason=EffectNativeFailure()??"";return reason.Length==0&&effectLease.Contains(identity);}
 public bool BeginEffectMutation(CombatEffectLeaseIdentity identity,out string reason)
 {if(!EffectOwnershipCurrent(identity,out reason))return false;var actor=Ptr;return effectLease.Begin(identity,actor->EntityId,actor->GetGameObjectId().Id,out reason);}
 public void FailEffectOwnership(CombatEffectLeaseIdentity identity,string reason)=>effectLease.Fail(identity,reason);
 public bool ReleaseEffectOwnership(CombatEffectLeaseIdentity identity,out string reason)
 {
  if(!EffectOwnershipCurrent(identity,out reason))return false;var actor=Ptr;if(!effectLease.Release(identity,actor->EntityId,actor->GetGameObjectId().Id,out reason))return false;if(effectLease.Active)return true;effectContexts.Remove(this);effectWorld=effectRun=null;effectActor=0;return true;
 }
}
