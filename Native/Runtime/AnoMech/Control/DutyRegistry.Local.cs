using AnoMech.Core.Game;
using AnoMech.Scenarios.ActionLab;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Training;
using AnoMech.Scenarios.Tea;

namespace AnoMech.Control;

// The control bridge also compiles the registry without the game or any scenarios.
public sealed partial class DutyRegistry
{
    internal static DutyRegistry Local(Game game)
    {
        var registry = new DutyRegistry();
        registry.Register(new DragonsongControlDuty(game));
        registry.Register(new FruControlDuty(game));
        registry.Register(new Scenarios.Umad.UmadControlDuty(game));
        registry.Register(new TrainingControlDuty(game));
        registry.Register(new TopControlDuty(game, TopRun.BeetleHealth));
        registry.Register(new ActionLabDuty(game));
        registry.Register(new TeaControlDuty(game));
        return registry;
    }
}
