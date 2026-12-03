using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// Implemented only by the continuous local encounter. Retain the accepted context across a cast,
// and recheck the same source and target before each health write (including periodic and pet hits).
public interface IFruPartyCombatEncounter
{
    bool PartyPreparation => false;
    SimEnemy? CountdownTarget => null;
    bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) => false;
    EdenPhase CombatPhase { get; }
    IReadOnlyList<SimEnemy> DamageTargets { get; }
    bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext);
}
