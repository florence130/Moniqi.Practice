#nullable enable
using AnoMech.Core;
using AnoMech.Core.SimObjects;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private (SimEnemy Caster, long Revision)? playerResistedKnockback;

    // The bots press Arm's Length/Surecast for a watched knockback (DragonsongFight.Knockback); the player's
    // seat under player AI is no bot, so it presses its own in the same window. Without it P2 Sanctity II's
    // Faith Unmoving threw the player 8y off its last tower and the party wiped (Claude, game run 2026-11-13).
    private bool TrySubmitPlayerKnockbackResistance(out (bool Accepted, ushort Before, ushort After)? result)
    {
        result = null;
        if (!PlayerPlanReady || playerModelActor is not { Dead: false, ActionsLocked: false } player ||
            !ReferenceEquals(player, game.Player) || Fight.Of(game.World) is not { } fight ||
            fight.PlayerResistanceDue(game.World, playerModelJob, out var key) is not { } actionId ||
            playerResistedKnockback == key) return false;
        if (SubmitPlayerPartyAbility(actionId, player, player) is not { } input) return false;
        if (input.Accepted && input.After != input.Before) playerResistedKnockback = key;
        DiagnosticLog.Info($"[PlayerAi] Knockback resistance {actionId} against {key.Caster.BNpcBaseId:X}: accepted={input.Accepted}.");
        result = input;
        return true;
    }
}
