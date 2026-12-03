#nullable enable
using System.Collections.Generic;using System.Linq;using AnoMech.Core.Combat;using AnoMech.Core.SimObjects;
namespace AnoMech.Control;
public sealed partial class ClientCombatRuntime
{
    internal static SimCharacter? SelectPlayerDispelRecipient(SimCharacter source,IEnumerable<SimCharacter> candidates,ulong nativeTarget,CombatJobActionMetadata metadata)
    {
        if(!metadata.HasTargetPermissions||nativeTarget is 0 or 0xE0000000)return null;
        var matches=candidates.Distinct().Where(member=>member.GameObjectId.Id==nativeTarget).ToArray();
        if(matches.Length!=1)return null;var target=matches[0];
        if(!target.IsActive||target.Dead||target.Proxy is not{Exists:true,Health:>0}||target is SimEnemy{SpawnConfig.IsHostile:true})return null;
        return ReferenceEquals(source,target)?metadata.CanTargetSelf?target:null:
            target is ISimPartyMember?metadata.CanTargetParty?target:null:metadata.CanTargetAlly?target:null;
    }
}
