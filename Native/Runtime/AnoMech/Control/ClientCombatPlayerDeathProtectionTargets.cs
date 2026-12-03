#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static SimCharacter? SelectPlayerDeathProtectionRecipient(SimCharacter source,IEnumerable<SimCharacter> candidates,
        ulong nativeTarget,CombatJobActionMetadata metadata,string job,int level)
    {
        var rule=CombatDeathProtectionRule.Find(job,metadata.ActionId,level);
        if(rule==null||!metadata.HasTargetPermissions||source is not ISimPartyMember||!source.IsActive||
            source.Dead||source.Proxy is not{Exists:true,Health:>0}||nativeTarget is 0 or 0xE0000000)return null;
        if(source.GameObjectId.Id==nativeTarget)return SelectPlayerVitalRecipient(source,candidates,nativeTarget,metadata,selfOnly:true);
        if(!rule.AllowHostileBinding||!metadata.CanTargetHostile)return null;
        var matches=candidates.Distinct().Where(candidate=>candidate.GameObjectId.Id==nativeTarget).ToArray();
        return matches.Length==1&&matches[0] is SimEnemy{IsActive:true,Dead:false,Targetable:true,SpawnConfig.IsHostile:true,Proxy:{Exists:true,Health:>0}} target?target:null;
    }
}
