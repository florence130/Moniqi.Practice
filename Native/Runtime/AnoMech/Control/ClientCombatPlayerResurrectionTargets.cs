#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static SimCharacter? SelectPlayerResurrectionRecipient(SimCharacter source,IEnumerable<SimCharacter> candidates,
        ulong nativeTarget,CombatJobActionMetadata metadata,string job,int level,OwnedWorldCombatTransport? transport=null)
    {
        var rule=CombatResurrectionRules.Embedded.Find(job,metadata.ActionId,level);
        if(rule==null||!metadata.HasTargetPermissions||!metadata.CanTargetParty||metadata.DeadTargetBehaviour!=rule.DeadTargetBehaviour||
            source is not ISimPartyMember||!source.IsActive||source.Dead||source.Proxy is not{Exists:true,Health:>0} proxy||
            CombatJobCatalog.Find(proxy.ClassJob)?.Key!=job||nativeTarget is 0 or 0xE0000000||source.GameObjectId.Id==nativeTarget)return null;
        var matches=candidates.Distinct().Where(candidate=>candidate.GameObjectId.Id==nativeTarget).ToArray();
        if(matches.Length!=1||!PlayerTargeting.IsResurrectionCandidate(source,matches[0]))return null;
        var target=matches[0];
        if(transport==null)return target is SimPartyNpc?target:null;
        // Being present in the party or world alone never grants ownership of a player corpse.
        return transport.TryBind(target,out var token)&&token!=null&&token.GameObjectId==nativeTarget&&
            transport.ReadResurrectionDeathRevision(token)==target.LifeRevision?target:null;
    }
}
