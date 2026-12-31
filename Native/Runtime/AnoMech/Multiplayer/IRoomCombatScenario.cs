using AnoMech.Core.Combat;
using AnoMech.Scenarios;

namespace AnoMech.Multiplayer;

internal interface IRoomCombatScenario : IScenario
{
    byte RequiredLevel { get; }
    bool AllowsJobOverride { get; }
}

internal interface IRoomScaledEncounter : IRoomCombatScenario, ICombatEncounter90
{
    byte IRoomCombatScenario.RequiredLevel => Sync.IsLevel80() ? (byte)80 : (byte)90;
    bool IRoomCombatScenario.AllowsJobOverride => true;
}
