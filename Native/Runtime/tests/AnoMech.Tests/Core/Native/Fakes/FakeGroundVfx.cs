using System.Numerics;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

internal sealed class FakeGroundVfx : IGroundVfx
{
    public sealed record Entry(uint Row, Vector3 Position) : IDisposable
    {
        public int Releases { get; private set; }
        public void Dispose() => Releases++;
    }
    public List<Entry> Instances { get; } = [];
    public sealed record Omen(string Name, Vector3 Position) : ICircleOmen
    {
        public List<float> Radii { get; } = [];
        public int Releases { get; private set; }
        public void SetRadius(float radius) => Radii.Add(radius);
        public void Dispose() => Releases++;
    }
    public List<Omen> Omens { get; } = [];
    public bool Unavailable { get; set; }
    public ICircleOmen? PlaceCircleOmen(string name, Vector3 worldPosition, float radius)
    {
        if (Unavailable) return null;
        var omen = new Omen(name, worldPosition);
        omen.SetRadius(radius);
        Omens.Add(omen);
        return omen;
    }

    public IDisposable? Place(uint vfxRow, Vector3 worldPosition)
    {
        if (Unavailable) return null;
        var entry = new Entry(vfxRow, worldPosition);
        Instances.Add(entry);
        return entry;
    }
}
