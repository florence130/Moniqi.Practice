using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private string? EncounterTargetProfileFor(int level, bool numerical)
        => numerical && level == 90 && game.CombatSession?.Scenario is DragonsongRun &&
            (RoomCombatPeer || DragonsongFight && game.Opening != null || Fight.Of(game.World) != null)
            ? CombatEncounterTargetGrant.Profile90 : null;
}
