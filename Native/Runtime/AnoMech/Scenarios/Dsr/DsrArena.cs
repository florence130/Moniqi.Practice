using System.Numerics;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrArena
{
    internal static Vector3 Position(Vec2 point) => new(point.X, 0, point.Y);
}
