using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.Map;

// A player layout belongs to this stay, including the time before a pull. An empty
// manual layout is intentional and must survive the same transitions as a full one.
public sealed class SimWaymarks : ISimObject
{
    private readonly Coordinates coordinates;
    private Waymark[]? layout;
    internal bool Edited { get; private set; }
    internal IReadOnlyList<Waymark> Current => layout ?? [];

    internal SimWaymarks(Coordinates coordinates)
    {
        this.coordinates = coordinates;
    }

    public bool IsActive => layout != null;

    internal void Prepare(IPhase phase, int selected = 0)
    {
        if (Edited) return;
        var presets = phase.Zone.WaymarkPresetsFor(phase);
        Place(presets.Count == 0 ? [] : presets[(uint)selected < presets.Count ? selected : 0].Markers);
    }

    public void Place(IReadOnlyList<Waymark> markers)
    {
        if (!Replace(markers, edited: false))
            Plugin.Log.Warning("Waymarks: unable to apply the scenario layout");
    }

    // A single-slot edit carries zero or one point. A preset replaces all eight.
    internal bool Edit(WaymarkSlot? only, IReadOnlyList<Waymark> points)
    {
        if (only is not { } slot) return Replace(points, edited: true);
        if (!Enum.IsDefined(slot) || points.Count > 1 || points.Count == 1 && points[0]?.Slot != slot) return false;
        return Replace(Current.Where(w => w.Slot != slot).Concat(points).ToArray(), edited: true);
    }

    private bool Replace(IReadOnlyList<Waymark> next, bool edited)
    {
        if (next.Count > 8) return false;
        var mask = 0;
        foreach (var point in next)
        {
            if (point == null || !Enum.IsDefined(point.Slot) || (mask & (1 << (int)point.Slot)) != 0) return false;
            mask |= 1 << (int)point.Slot;
            var p = coordinates.ToGlobal(point.Offset);
            if (!(MathF.Abs(p.X) <= 4096 && MathF.Abs(p.Y) <= 4096 && MathF.Abs(p.Z) <= 4096)) return false;
        }
        var sorted = next.OrderBy(w => w.Slot).ToArray();
        // A confirmed manual command still needs a native acknowledgement if
        // it repeats the previous layout. Preparing a pull can reuse it.
        if (edited || layout == null || !layout.SequenceEqual(sorted))
        {
            if (!Natives.Waymarks.Place(sorted.Select(w => (w.Slot, coordinates.ToGlobal(w.Offset))).ToArray()))
                return false;
            layout = sorted;
        }
        Edited = edited;
        return true;
    }

    internal void EndRun()
    {
        if (!Edited) Despawn();
    }

    public void Tick(float deltaSeconds) { }

    public void Despawn()
    {
        if (layout == null) return;
        layout = null;
        Edited = false;
        Natives.Waymarks.ClearAll();
    }
}
