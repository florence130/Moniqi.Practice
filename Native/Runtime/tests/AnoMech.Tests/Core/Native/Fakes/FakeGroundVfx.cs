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
    public bool Unavailable { get; set; }
    public List<(uint Owner, int Charges)> Shadows { get; } = [];
    public void ShadowCharges(uint owner, int charges) => Shadows.Add((owner, charges));
    public IDisposable? Place(uint vfxRow, Vector3 worldPosition)
    {
        if (Unavailable) return null;
        var entry = new Entry(vfxRow, worldPosition);
        Instances.Add(entry);
        return entry;
    }
}
