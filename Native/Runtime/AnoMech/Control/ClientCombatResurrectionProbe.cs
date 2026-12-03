#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal SimCharacter? PlayerResurrectionProbeRecipient(uint actionId,SimCharacter candidate)
    {
        if(!OwnsJobState||playerModel is not{Faulted:false}||playerModelFailure!=null||
            ConfirmedPracticeProfile is not{} profile||profile.JobId!=playerModelJob||playerModelActor==null)return null;
        return SelectPlayerResurrectionProbeRecipient(playerModelActor,game.World.Party.AllMembers(),candidate,
            playerModel.Actions(),ModelActionMetadata,CombatJobCatalog.Find(playerModelJob)?.Key??"",profile.Level,actionId);
    }
    internal static SimCharacter? SelectPlayerResurrectionProbeRecipient(SimCharacter source,IEnumerable<SimCharacter> party,
        SimCharacter candidate,IReadOnlyList<CombatJobModelAction> actions,Func<uint,CombatJobActionMetadata?> metadata,
        string job,int level,uint actionId)
    {
        if(SelectSupportProbeAction(actions,metadata,job,actionId,level,false) is not{Resurrection:true}||metadata(actionId) is not{} row)return null;
        var selected=SelectPlayerResurrectionRecipient(source,party,candidate.GameObjectId.Id,row,job,level);
        return ReferenceEquals(selected,candidate)?selected:null;
    }
}
