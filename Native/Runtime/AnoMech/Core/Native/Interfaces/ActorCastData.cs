using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Native.Interfaces;

// The server's ActorCast packet: starts the cast bar and the omen. World space.
public readonly record struct ActorCastData(
    uint ActionId,
    ActionType ActionType,
    float CastTime,
    float OmenDelay,
    bool Interruptible,
    float Rotation,
    Vector3 Position,
    GameObjectId? Target = null,
    GameObjectId? Ballista = null)
{
    internal (float Radius, int Steps)? CircleGrowth { get; init; }
    internal long CastRevision { get; init; }
    internal bool OmenReplaced { get; init; }
    // Keep the bar and release, but defer the fixed omen past the bar if a growing one was placed.
    internal byte NativeOmenDelay => OmenReplaced ? byte.MaxValue : (byte)(OmenDelay * 10);
}
