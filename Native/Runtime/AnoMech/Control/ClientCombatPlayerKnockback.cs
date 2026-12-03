#nullable enable
using AnoMech.Core;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private (SimEnemy Caster, long Revision)? playerResistedKnockback;

    // The bots press Arm's Length/Surecast for a watched knockback (DragonsongFight.Knockback); the player's
    // seat under player AI is no bot, so it presses its own in the same window. Without it P2 Sanctity II's
    // Faith Unmoving threw the player 8y off its last tower and the party wiped (Claude, game run 2026-11-13).
    private unsafe bool TrySubmitPlayerKnockbackResistance(out (bool Accepted, ushort Before, ushort After)? result)
    {
        result = null;
        if (!PlayerAiEnabled || !DragonsongPlayerReady || playerModelActor is not { Dead: false, ActionsLocked: false } player ||
            !ReferenceEquals(player, game.Player) || Fight.Of(game.World) is not { } fight ||
            fight.PlayerResistanceDue(game.World, playerModelJob, out var key) is not { } actionId ||
            playerResistedKnockback == key) return false;
        var manager = ActionManager.Instance();
        if (manager == null || ActionManager.Addresses.GetActionStatus.Value == 0 ||
            manager->GetActionStatus(ActionType.Action, actionId, player.GameObjectId.Id) != 0) return false;
        var before = manager->LastUsedActionSequence;
        var accepted = manager->UseAction(ActionType.Action, actionId, player.GameObjectId.Id);
        if (accepted) playerResistedKnockback = key;
        if (accepted && manager->LastUsedActionSequence != before)
            lastPlayerAiRequest = (actionId, player.GameObjectId.Id, manager->LastUsedActionSequence);
        DiagnosticLog.Info($"[PlayerAi] Knockback resistance {actionId} against {key.Caster.BNpcBaseId:X}: accepted={accepted}.");
        result = (accepted, before, manager->LastUsedActionSequence);
        return true;
    }
}
