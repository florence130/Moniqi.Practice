#nullable enable

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal bool UsesSynchronized90(int level, bool numerical)
        => numerical && level == 90 && (LocalEncounter90 != null || SelectedTrainingRun || RoomCombatPeer ||
            DragonsongFight && game.Opening != null || AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) != null);
    internal bool UsesSynchronizedEncounter(int level, bool numerical)
        => numerical && level is 80 or 90 && LocalEncounter90 != null;
}
