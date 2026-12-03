#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal CombatJobModelAction? PlayerBarrageProbeAction(uint actionId)
    {
        if (actionId is not (107 or 7409) || playerModelJob!=23 || playerModelClock?.Profile!=CombatPlayerModelClock.Actual90 ||
            !OwnsJobState || playerModel is not { Faulted:false } || playerModelFailure!=null ||
            playerModel.BarrageProfileId!=CombatBarrageSettlement.Level90 ||
            (actionId==7409 ? playerModel.Resource("BARRAGE")<=0 : playerModel.Resource("BARRAGE")>0)) return null;
        return playerModel.Actions().SingleOrDefault(action=>action.ActionId==actionId && action.Ready && action.ComboReady && action.HotbarEntry);
    }

    internal bool TryBindBarrageProbe(SimEnemy enemy,out CombatActorToken? source,out CombatActorToken? target)
    {
        source=target=null;
        return OwnsJobState && playerModelActor is { Dead:false,Proxy:{Exists:true} } actor &&
            enemy is { IsActive:true,Dead:false,Targetable:true,Proxy:{Exists:true} } && enemy.SpawnConfig.IsHostile &&
            transport!=null && transport.TryBind(actor,out source) && transport.TryBind(enemy,out target);
    }

    internal bool PlayerProbeInputConfirmed(uint action,ushort sequence) => playerModel is { Faulted:false } &&
        playerModelFailure==null && playerSourceInputs.TryGetValue(sequence,out var input) && input.Action==action &&
        playerModelCommitted.Contains(input.Sequence);
}
