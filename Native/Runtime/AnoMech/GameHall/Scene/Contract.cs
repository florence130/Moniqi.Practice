using System.Numerics;

namespace Starlit.World;

// A table occupies a private local visit on the shared practice runtime.
internal readonly record struct Seat(Vector3 Position, float Yaw, string Name);
internal sealed record RoomSpec(string Title, uint Territory, Vector3 Origin, Vector3 Arrival,
    uint BarrierObject, uint BarrierPlacement, uint BarrierGroup, Vector3 Door, float DoorYaw,
    Seat Player, Seat Left, Seat Right);
internal enum VisitPhase { Idle, Entering, Loading, Spawning, Settling, Present, Suspended, Leaving, Ended }
