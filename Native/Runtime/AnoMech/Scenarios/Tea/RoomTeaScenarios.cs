using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;

namespace AnoMech.Multiplayer;

internal sealed class RoomTeaPrime() : TeaP3AlexanderPrimeScenario(numerical: true), IRoomScaledEncounter;
internal sealed class RoomTeaOpening(string entry) : TeaRun(entry, numerical: true), IRoomScaledEncounter;
