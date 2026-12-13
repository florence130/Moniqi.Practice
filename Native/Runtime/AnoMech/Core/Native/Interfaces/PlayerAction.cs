using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Interfaces;

// A step of the player's own action: a cast bar starting (CastSeconds long), then resolving or
// interrupted; an instant action only resolves. TargetId is the GameObjectId it was aimed at.
public sealed record PlayerAction(PlayerActionStep Step, ActionType ActionType, uint ActionId, ulong TargetId, float CastSeconds = 0f,
    ushort SourceSequence = 0, System.Numerics.Vector3? GroundPosition = null);

public enum PlayerActionResponseDisposition { Fallback, Owned, Uncertain }
public interface IPreparedPlayerActionResponse { PlayerActionResponseDisposition Commit(); }
public interface IPlayerActionResponseResolver
{
    bool OwnsJobState => false;
    bool OwnsAction(PlayerAction action) => false;
    bool PermitsSteeredCast(uint action, ulong target, ushort sequence) => false;
    void ObserveAccepted(PlayerAction action) { }
    void ObserveInterrupted(PlayerAction action) { }
    IPreparedPlayerActionResponse? Prepare(PlayerAction action);
}

public enum PlayerActionStep
{
    CastStarted,
    Resolved,
    Interrupted,
}
