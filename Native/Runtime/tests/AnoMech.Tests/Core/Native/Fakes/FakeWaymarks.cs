using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

internal sealed class FakeWaymarks : IWaymarks, IRoomTargetSigns
{
    public ulong[]? NativeSigns { get; set; }
    public bool TryReadTargetSigns(System.Span<ulong> targets)
    {
        if (NativeSigns is not { } signs || targets.Length != signs.Length) return false;
        signs.CopyTo(targets);
        return true;
    }

    public bool Available { get; set; } = true;
    public Dictionary<WaymarkSlot, Vector3> Visible { get; } = [];
    public int Placements { get; private set; }
    public int Clears { get; private set; }

    public bool Place(IReadOnlyList<(WaymarkSlot Slot, Vector3 Position)> markers)
    {
        if (!Available) return false;
        ++Placements;
        Visible.Clear();
        foreach (var (slot, position) in markers) Visible.Add(slot, position);
        return true;
    }

    public void ClearAll()
    {
        ++Clears;
        Visible.Clear();
    }
}
