#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

public interface ICombatConditionalHealingTransport:ICombatPeriodicTransport
{
    bool CanAttachHealingStatus(CombatActorToken source,CombatActorToken target,ushort status,out string reason);
    bool AttachHealingStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration);
}

public sealed partial class OwnedWorldCombatTransport:ICombatConditionalHealingTransport
{
    public bool CanAttachHealingStatus(CombatActorToken source,CombatActorToken target,ushort status,out string reason)
    {
        reason="Conditional status requires current owned friendly actors and an explicit versioned effect.";
        if(!Ready||!TryRead(source,out var from,out _)||from is not{Alive:true,Hostile:false}||
            !TryRead(target,out var to,out _)||to is not{Alive:true,Hostile:false}||target!=source&&!to.PartyMember||
            !CombatConditionalHealingRules.Embedded.Rules.Any(rule=>rule.StatusId==status||rule.Companions?.Any(c=>c.StatusId==status)==true))return false;
        reason="An existing same-status effect is preserved; overwrite priority has not been calibrated.";
        if(Get(target).Actor.ActiveStatuses.Any(active=>active.StatusId==status))return false;
        reason="No conflicting attached status is present.";return true;
    }
    public bool AttachHealingStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)
        =>CanAttachHealingStatus(source,target,status,out _)&&AddPeriodicStatus(source,target,status,duration);
}
