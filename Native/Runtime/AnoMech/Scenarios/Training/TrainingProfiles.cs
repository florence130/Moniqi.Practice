using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Training;

// Solo i475 uses the same equipment, input and settlement owners as a synchronized
// party. Only the trainee and that trainee's live summons can attack these dummies.
internal sealed class Training80Scenario(int count, bool movement) : TrainingScenario(count, 80, movement), ICombatEncounter90
{
    CombatJobSync ICombatEncounter90.Sync => UsesSelectedProfile ? CombatJobSync.Level80Item475V1 : CombatJobSync.Standalone;
    CombatEquipment90 ICombatEncounter90.Equipment(uint job, IReadOnlyList<uint> party) =>
        party.Count == 1 && party[0] == job ? CombatGear475.For(job, party) :
            throw new InvalidOperationException("The level 80 training profile requires a single trainee.");
    IReadOnlyList<SimEnemy> ICombatEncounter90.TargetsFor(SimCharacter source) =>
        UsesSelectedProfile && World is { Party.Player: { } player } world &&
        OwnsSource(world, player, source) ? Dummies : [];
}

// The unsynced manual player uses the shared 100/i735 action engine without raid inputs or HP sync.
internal sealed class Training100Scenario(int count, bool movement) : TrainingScenario(count, 100, movement), ICombatEncounter100
{
    internal static bool Supports(uint job, int level) => CombatGear100.Find(job, level) != null;
    public IReadOnlyList<SimEnemy> DamageTargets => Dummies;
    public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext) =>
        actionId != 0 && world.DamageContext == acceptedContext && Dummies.Contains(target) &&
        target is { IsActive: true, Dead: false, Targetable: true } && source.Proxy is { Exists: true } &&
        world.Party.Player is { } player && OwnsSource(world, player, source);
}
