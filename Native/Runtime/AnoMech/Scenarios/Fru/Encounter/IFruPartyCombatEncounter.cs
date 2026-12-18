using System;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

public interface IFruPartyCombatEncounter : ICombatEncounter100
{
    EdenPhase CombatPhase { get; }
    CombatParty100 ICombatEncounter100.CreateCombat(SimWorld world, Func<bool> current) => new FruPartyCombat(world, this, current);
}
