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

// Weakness can outlast a tank cooldown. Each effect keeps its original transport identity
// and lifetime. No other pair, pending input or duplicate family may share a native actor.
public sealed class CombatActorEffectLeases
{
    private readonly CombatNativeEffectLease first = new();
    private readonly CombatNativeEffectLease second = new();
    public CombatNativeEffectLease Primary => first.Active ? first : second;
    public bool Active => first.Active || second.Active;
    public System.Collections.Generic.IEnumerable<CombatNativeEffectLease> Owners
    {
        get { if (first.Active) yield return first; if (second.Active) yield return second; }
    }
    public bool Contains(CombatEffectLeaseIdentity id) => first.Identity == id || second.Identity == id;
    private CombatNativeEffectLease For(CombatEffectLeaseIdentity id) => first.Identity == id ? first : second;
    public string? Validate(uint entity, ulong obj)
    {
        if (!Active) return "Effect ownership is absent";
        if (first.Active && first.Validate(entity, obj) is { } error) return error;
        return second.Active ? second.Validate(entity, obj) : null;
    }
    public bool Acquire(CombatEffectLeaseIdentity id, uint sequence, uint entity, ulong obj, out string reason, bool confirmed = true)
    {
        reason = "An exact confirmed owned effect identity is required";
        if (Active && (!confirmed || Validate(entity, obj) != null || first.Active && second.Active ||
            !Primary.ResponseConfirmed || !Primary.MutationStarted || Primary.Identity!.Family != "source-resurrection-reference" ||
            id.Family != "source-death-protection" || id.LeaseId == Primary.Identity.LeaseId)) return false;
        return (first.Active ? second : first).Acquire(id, sequence, entity, obj, out reason, confirmed);
    }
    public bool Begin(CombatEffectLeaseIdentity id, uint entity, ulong obj, out string reason) => For(id).Begin(id, entity, obj, out reason);
    public void Fail(CombatEffectLeaseIdentity id, string reason) => For(id).Fail(id, reason);
    public bool Release(CombatEffectLeaseIdentity id, uint entity, ulong obj, out string reason) => For(id).Release(id, entity, obj, out reason);
}
