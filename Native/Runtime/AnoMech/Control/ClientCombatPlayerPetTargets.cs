#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static SimCharacter? SelectPlayerPetCommandRecipient(SimCharacter source,IEnumerable<SimCharacter> party,
        ulong nativeTarget,CombatPetCommandRule rule,CombatJobActionMetadata metadata)
    {
        if(!metadata.HasTargetPermissions)return null;
        var recipient=party.SingleOrDefault(member=>member.GameObjectId.Id==nativeTarget);
        if(recipient is not ISimPartyMember||!recipient.IsActive||recipient.Dead||recipient.Proxy is not{Exists:true,Health:>0})return null;
        var self=ReferenceEquals(source,recipient);
        if(!(self?metadata.CanTargetSelf:metadata.CanTargetParty))return null;
        return rule.InputTarget switch
        {
            "self" when self&&metadata.Range==0=>recipient,
            "selected"=>recipient,
            _=>null
        };
    }
}
