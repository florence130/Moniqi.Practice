using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Interfaces;

// An isolated practice run may consume action buttons before the ordinary job queue.
internal interface ILocalActionSet
{
    bool OfferAction(uint button);
    bool ProjectHotbar { get; }
    bool OwnsLocalCast => false;
    LocalActionSlot Slot(int index);
}

// A snapshot for one native hotbar cell. The simulator owns replacements and recasts.
internal readonly record struct LocalActionSlot(uint Action, uint Icon, bool Enabled,
    float Remaining = 0, float Total = 0, bool Highlight = false, int Charges = 0, int Capacity = 0);

internal interface IPracticeHotbar
{
    bool Available { get; }
    void Release(ILocalActionSet run);
}

// The real player's input: what they're doing, and the locks a mechanic puts on it.
public interface ILocalPlayerInput : IDisposable
{
    bool CanReadNativeCombo => false;
    // Raised after the player successfully executes an action: type, action id, target id.
    event Action<ActionType, uint, ulong>? ActionExecuted;

    bool MovementInputActive { get; }
    bool IsJumping { get; }
    bool IsAutoAttacking { get; }
    ulong AutoAttackTargetId => 0;
    void StopAutoAttack(ulong expectedTarget) { }

    // True once per action used since the last poll.
    bool PollActionUsed();

    // True once per cast-cancel request (cancel keybind) since the last poll.
    bool PollCancelCast();

    // Actions the player pressed, oldest first; a bounded debug history.
    IReadOnlyCollection<(uint ActionId, ActionType Type)> RecentActions { get; }

    // Walks the player along a world XZ direction as if the stick were held, over the keyboard;
    // null lets go. The game moves them at its own speed; `speed` is the run
    // or sprint speed the sim expects, which a headless client moves them at.
    void Steer(System.Numerics.Vector2? direction, float speed);

    // Bounded analog approach to a world-space point. Ordinary Steer(null, 0) releases it too.
    void SteerTo(System.Numerics.Vector3 destination, float speed, float tolerance);
}
