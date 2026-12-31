using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// Nobody at the keyboard, unless a test holds a movement key.
internal sealed class FakeLocalPlayerInput : ILocalPlayerInput, IPlayerGroundActionReadback
{
    public event Action<ActionType, uint, ulong>? ActionExecuted { add { } remove { } }

    internal (ushort Sequence, uint Action, System.Numerics.Vector3 Point)? AcceptedGroundAction { get; set; }
    public bool TryGetGroundAction(ushort sequence, uint action, out System.Numerics.Vector3 position)
    {
        position = default;
        if (AcceptedGroundAction is not { } accepted || accepted.Sequence != sequence || accepted.Action != action) return false;
        position = accepted.Point;
        return true;
    }

    public bool MovementInputActive { get; set; }
    public bool IsJumping => false;
    public ulong AutoAttackTargetId { get; set; }
    public void StopAutoAttack(ulong expectedTarget)
    {
        if (AutoAttackTargetId == expectedTarget) AutoAttackTargetId = 0;
    }
    public bool IsAutoAttacking => AutoAttackTargetId != 0;
    public bool PollActionUsed() => false;
    public bool PollCancelCast() => false;
    public IReadOnlyCollection<(uint ActionId, ActionType Type)> RecentActions => [];

    public System.Numerics.Vector2? SteerDirection { get; private set; }
    public float SteerSpeed { get; private set; }
    public System.Numerics.Vector3? SteerDestination { get; private set; }
    public float SteerTolerance { get; private set; }

    public void Steer(System.Numerics.Vector2? direction, float speed)
    {
        SteerDestination = null;
        SteerDirection = direction is { } d && d.LengthSquared() > 0f ? System.Numerics.Vector2.Normalize(d) : null;
        SteerSpeed = speed;
    }
    public void SteerTo(System.Numerics.Vector3 destination, float speed, float tolerance)
    {
        SteerDirection = null;
        SteerDestination = destination;
        SteerSpeed = speed;
        SteerTolerance = tolerance;
    }
    internal Action? Disposing { get; set; }
    public void Dispose() => Disposing?.Invoke();
}
