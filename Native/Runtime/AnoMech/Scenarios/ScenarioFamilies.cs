using AnoMech.Multiplayer;
using AnoMech.Scenarios.ActionLab;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Training;
using AnoMech.Scenarios.Ucob;
using AnoMech.Scenarios.Umad;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Scenarios;

// Each projection has its own stable order. Local discovery must not instantiate menu scenarios.
internal static class ScenarioFamilies
{
    internal static IScenario[] Menu() =>
    [
        .. UmadRegistration.Scenarios(),
        .. FruRegistration.Scenarios(),
        .. TopRegistration.Scenarios(),
        .. UwuRegistration.Scenarios(),
        .. UcobRegistration.Scenarios(),
        .. DragonsongRegistration.Scenarios(),
        // Append local exercises to keep existing catalog indices stable for peers.
        .. TopRegistration.LocalExercises(),
        .. TeaRegistration.Scenarios(),
    ];

    internal static LocalDutyRegistration[] Local() =>
    [
        DragonsongRegistration.Local,
        FruRegistration.Local,
        UmadRegistration.Local,
        TrainingRegistration.Local,
        TopRegistration.Local,
        ActionLabRegistration.Local,
        TeaRegistration.Local
    ];

    internal static ProjectRoomDuty[] Rooms() =>
    [
        DragonsongRegistration.Full,
        FruRegistration.Full,
        .. UmadRegistration.Rooms(),
        .. DragonsongRegistration.Stages(),
        .. FruRegistration.Stages(),
        DragonsongRegistration.Mechanics,
        .. FruRegistration.Drills(),
        .. DragonsongRegistration.Drills(),
        DragonsongRegistration.Rescue,
        .. TopRegistration.Rooms(),
        .. TeaRegistration.Rooms(),
        .. TrainingRegistration.Rooms(),
        UwuRegistration.Legacy
    ];
}
