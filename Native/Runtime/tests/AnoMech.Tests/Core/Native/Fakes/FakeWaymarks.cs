using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

internal sealed class FakeWaymarks : IWaymarks
{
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
