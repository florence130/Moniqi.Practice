using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AnoMech.Core.UserActions;

// The server interrupts a player's cast on move/jump/cancel by echoing an
// ActorControl(15) back, which the client handles to clear the bar. The sim firewall
// eats that packet, so we synthesize it. No interrupt inside the last
// CastInterruptThreshold seconds (~0.5s = when the server resolves the action): that's
// the slidecast window, where the cast is committed.
internal sealed unsafe class CastInterruptHandler : IUserActionHandler
{
    private readonly ActorControl localPlayer = new(() => BattleCharaProxy.LocalPlayer);

    private System.Numerics.Vector3? origin;
    private uint trackedAction, inputAction;
    private ushort inputSequence;
    private ulong inputTarget;
    internal bool Interrupted { get; private set; }

    internal void Begin(uint action, uint input, ulong target, ushort sequence)
    {
        trackedAction = action;
        inputAction = input;
        inputTarget = target;
        inputSequence = sequence;
        origin = Plugin.ObjectTable.LocalPlayer?.Position;
        Interrupted = false;
    }

    internal void End() => trackedAction = 0;

    public void OnTick(float deltaSeconds)
    {
        // A locally admitted practice cast consumes its own cancel request and
        // applies its own movement rules, including Bard's walking cast.
        if (Plugin.Game?.ActiveScenario is ILocalActionSet { OwnsLocalCast: true }) return;
        var hooks = Natives.PlayerInput;
        var cancelRequested = hooks.PollCancelCast(); // drain every frame so a stale latch can't carry over

        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (player == null || !player->CastInfo.IsCasting) return;

        var remaining = player->CastInfo.TotalCastTime - player->CastInfo.CurrentCastTime;
        if (remaining <= Plugin.Config.CastInterruptThreshold) return;

        var tracked = trackedAction == player->CastInfo.ActionId;
        var displaced = tracked && Combat.CombatCastMovement.Interrupts(origin, Plugin.ObjectTable.LocalPlayer?.Position,
            remaining, Plugin.Config.CastInterruptThreshold);
        if (hooks.MovementInputActive || hooks.IsJumping || cancelRequested || displaced &&
            !PermitsSteeredCast(inputAction, inputTarget, inputSequence))
        {
            if (tracked) Interrupted = true;
            localPlayer.CancelCast(player->CastInfo.ActionId, CastCancelReason.SelfCancelled);
        }
    }

    private static bool PermitsSteeredCast(uint action, ulong target, ushort sequence) =>
        (Natives.UserActions as UserActions)?.DirectResponseResolver?.PermitsSteeredCast(action, target, sequence) == true ||
        Plugin.Game?.PartyCombat?.PermitsSteeredCast(action, target, sequence) == true;
}
