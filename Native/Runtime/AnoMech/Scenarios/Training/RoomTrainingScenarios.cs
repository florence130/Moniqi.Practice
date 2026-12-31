using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Training;

namespace AnoMech.Multiplayer;

internal sealed class RoomTrainingScenario(int count, byte level, bool movement)
    : TrainingScenario(count, level, movement), IRoomCombatScenario
{
    public byte RequiredLevel => Level;
    public bool AllowsJobOverride => Level != 100;
}

internal sealed class RoomTraining80Scenario(int count, bool movement)
    : TrainingScenario(count, 80, movement), IRoomScaledEncounter
{
    public CombatJobSync Sync => CombatJobSync.Level80Item475V1;
    public CombatEquipment90 Equipment(uint job, IReadOnlyList<uint> party) => CombatGear475.For(job, party);
    public IReadOnlyList<SimEnemy> TargetsFor(SimCharacter source) => Dummies;
}
