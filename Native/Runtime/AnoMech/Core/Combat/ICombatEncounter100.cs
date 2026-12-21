using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// Shared by the continuous encounter and level-100 training. Retain the accepted context across a cast,
// and recheck the same source and target before each health write (including periodic and pet hits).
public interface ICombatEncounter100
{
    (double TargetableFor, double HiddenFor)? NextIntermission(SimEnemy enemy) => null;
    double? TargetableFor(SimEnemy enemy) => NextIntermission(enemy)?.TargetableFor;
    // A room mirror binds only the local player. The host advances party-wide state.
    bool LocalSeatOnly => false;
    bool PartyPreparation => false;
    // A training target being present does not put the party into combat.
    bool PartyEngaged => false;
    SimEnemy? CountdownTarget => null;
    bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) => false;
    internal CombatParty100 CreateCombat(SimWorld world, Func<bool> current) => new(world, this, current);
    IReadOnlyList<SimEnemy> DamageTargets { get; }
    bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext);

    internal IEnumerable<SimEnemy> EligibleTargets(SimWorld world, SimCharacter source, uint actionId) =>
        DamageTargets.Where(enemy => CombatAttackTarget.Available(enemy) &&
            CanApplyPartyDamage(world, source, enemy, actionId, world.DamageContext));
}
