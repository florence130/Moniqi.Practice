using AnoMech.Core.Game;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Training;

namespace AnoMech.Control;

// The control bridge also compiles the registry without the game or any scenarios.
public sealed partial class DutyRegistry
{
    internal static DutyRegistry Local(Game game)
    {
        var registry = new DutyRegistry();
        registry.Register(new DragonsongControlDuty(game));
        registry.Register(new FruControlDuty(game));
        registry.Register(new TrainingControlDuty(game));
        return registry;
    }
}
