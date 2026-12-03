#nullable enable
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static SimCharacter? SelectPlayerVitalRecipient(SimCharacter source,IEnumerable<SimCharacter> candidates,
        ulong nativeTarget,CombatJobActionMetadata metadata,bool selfOnly)
    {
        var target=SelectPlayerDispelRecipient(source,candidates,nativeTarget,metadata);
        return target is ISimPartyMember&&(!selfOnly||ReferenceEquals(source,target))?target:null;
    }
}
