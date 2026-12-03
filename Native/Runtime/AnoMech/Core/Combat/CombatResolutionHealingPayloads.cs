#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public interface ICombatHealingPayloadTransport:ICombatPeriodicTransport
{
    CombatLayeredRecipientModifiers ReadHealingPayloadModifiers(CombatActorToken target);
    bool CanAttachPayloadStatus(CombatActorToken source,CombatActorToken target,ushort status,IReadOnlyList<ushort> conflicts,out string reason);
}
public sealed partial class OwnedWorldCombatTransport:ICombatHealingPayloadTransport
{
    public CombatLayeredRecipientModifiers ReadHealingPayloadModifiers(CombatActorToken target)=>ReadLayeredModifiers(target);
    public bool CanAttachPayloadStatus(CombatActorToken source,CombatActorToken target,ushort status,IReadOnlyList<ushort> conflicts,out string reason)
    {
        reason="Recovery status requires its living owned friendly source and actual recipient.";
        if(!IsFrameworkThread||!Ready||!TryRead(source,out var from,out _)||from is not{Alive:true,Hostile:false}||
            !TryRead(target,out var to,out _)||to is not{Alive:true,Hostile:false})return false;
        reason="An existing conflicting status is preserved; replacement ordering is not established.";
        if(Get(target).Actor.ActiveStatuses.Any(s=>s.IsActive&&conflicts.Contains(s.StatusId)))return false;
        var existing=Get(target).Actor.FindStatus(status,Get(source).Actor.GameObjectId);
        if(existing!=null&&(!periodicStatuses.TryGetValue((source,target,status),out var tracked)||tracked!=existing))return false;
        reason="Owned periodic recovery may attach or refresh its exact source/recipient status.";return true;
    }
}
