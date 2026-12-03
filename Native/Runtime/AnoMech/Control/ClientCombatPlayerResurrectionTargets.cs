#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static SimCharacter? SelectPlayerResurrectionRecipient(SimCharacter source,IEnumerable<SimCharacter> candidates,
        ulong nativeTarget,CombatJobActionMetadata metadata,string job,int level)
    {
        var rule=CombatResurrectionRules.Embedded.Find(job,metadata.ActionId,level);
        if(rule==null||!metadata.HasTargetPermissions||!metadata.CanTargetParty||metadata.DeadTargetBehaviour!=rule.DeadTargetBehaviour||
            source is not ISimPartyMember||!source.IsActive||source.Dead||source.Proxy is not{Exists:true,Health:>0} proxy||
            CombatJobCatalog.Find(proxy.ClassJob)?.Key!=job||nativeTarget is 0 or 0xE0000000||source.GameObjectId.Id==nativeTarget)return null;
        var matches=candidates.Distinct().Where(candidate=>candidate.GameObjectId.Id==nativeTarget).ToArray();
        return matches.Length==1&&matches[0] is SimPartyNpc{IsActive:true,Dead:true,Health:0,Proxy:{Exists:true,Health:0}} target?target:null;
    }
}
