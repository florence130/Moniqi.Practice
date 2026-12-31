#nullable enable
using System;
using System.Numerics;

namespace AnoMech.Core.Native.Interfaces;

// Owns a static client effect for exactly one confirmed world placement.
public interface IGroundVfx
{
    IDisposable? Place(uint vfxRow, Vector3 worldPosition);
    ICircleOmen? PlaceCircleOmen(string name, Vector3 worldPosition, float radius);
}

public interface ICircleOmen : IDisposable
{
    void SetRadius(float radius);
}
