#nullable enable
using System;
namespace AnoMech.Core.Native.Interfaces;
public sealed record CombatEffectLeaseIdentity(Guid WorldId,long Generation,Guid ActorInstance,Guid LeaseId,uint EntityId,ulong GameObjectId,string Family);
public interface ICombatEffectOwnership
{
 bool AcquireEffectOwnership(CombatEffectLeaseIdentity identity,uint nativeSequence,out string reason);
 bool AcquirePendingInputOwnership(CombatEffectLeaseIdentity identity,ushort acceptedSequence,out string reason);
 bool BeginEffectMutation(CombatEffectLeaseIdentity identity,out string reason);
 bool EffectOwnershipCurrent(CombatEffectLeaseIdentity identity,out string reason);
 void FailEffectOwnership(CombatEffectLeaseIdentity identity,string reason);
 bool ReleaseEffectOwnership(CombatEffectLeaseIdentity identity,out string reason);
}
public sealed class CombatNativeEffectLease
{
 public CombatEffectLeaseIdentity? Identity{get;private set;}public uint NativeSequence{get;private set;}public ushort AcceptedInputSequence{get;private set;}public bool ResponseConfirmed{get;private set;}public bool MutationStarted{get;private set;}public string? Failure{get;private set;}public bool Active=>Identity!=null;
 public bool Acquire(CombatEffectLeaseIdentity identity,uint sequence,uint entity,ulong gameObject,out string reason,bool responseConfirmed=true)
 {
  reason="An exact confirmed owned effect identity is required";
  if(Failure!=null||Active||identity.WorldId==Guid.Empty||identity.Generation<0||identity.ActorInstance==Guid.Empty||identity.LeaseId==Guid.Empty||identity.EntityId!=entity||identity.GameObjectId!=gameObject||entity is 0 or 0xE0000000||gameObject==0||string.IsNullOrWhiteSpace(identity.Family)||identity.Family.Length>128||sequence==0||!responseConfirmed&&sequence>ushort.MaxValue)return false;
  Identity=identity;NativeSequence=responseConfirmed?sequence:0;AcceptedInputSequence=responseConfirmed?(ushort)0:(ushort)sequence;ResponseConfirmed=responseConfirmed;MutationStarted=false;reason=responseConfirmed?"Original response confirmed; no effect mutation has begun":"Original accepted input remains unacknowledged; no effect mutation has begun";return true;
 }
 public string? Validate(uint entity,ulong gameObject)=>Failure??(!Active?"Effect ownership is absent":Identity!.EntityId!=entity||Identity.GameObjectId!=gameObject?"Native effect actor identity changed":null);
 public bool Begin(CombatEffectLeaseIdentity identity,uint entity,ulong gameObject,out string reason)
 {reason=Validate(entity,gameObject)??"";if(reason.Length!=0||Identity!=identity||!ResponseConfirmed)return false;MutationStarted=true;reason="Effect mutation has begun under the captured native owner";return true;}
 public void Fail(CombatEffectLeaseIdentity identity,string reason){if(Identity!=identity)throw new InvalidOperationException("Failure does not belong to this effect lease");Failure??=reason;}
 public bool Release(CombatEffectLeaseIdentity identity,uint entity,ulong gameObject,out string reason)
 {reason=Validate(entity,gameObject)??"";if(reason.Length!=0||Identity!=identity)return false;Identity=null;NativeSequence=0;AcceptedInputSequence=0;ResponseConfirmed=false;MutationStarted=false;reason="Original effect owner retired";return true;}
}
