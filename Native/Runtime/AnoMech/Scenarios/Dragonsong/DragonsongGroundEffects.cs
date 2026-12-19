using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

// Presentation lifetime follows the mechanic's existing active interval.
public sealed class DragonsongGroundEffects
{
    private readonly List<SimEventObject> objects = [];

    public void Add(SimWorld world, uint id, Vector3 at, float activationDelay = 0f, System.Action<SimEventObject>? onActivated = null)
    {
        if (world.SpawnEventObject(new EventObjectSpawnConfig
            { EObjId = id, Placement = new Placement(at, 0f) }) is not { } obj) return;
        objects.Add(obj);
        // SharedGroup attachment is asynchronous; do not send its active state on the spawn frame.
        world.Events.Add(System.MathF.Max(.2f, activationDelay), () =>
        {
            if (!obj.IsActive) return;
            obj.EObjSetState(1, 0);
            onActivated?.Invoke(obj);
        });
    }

    public void Clear()
    {
        foreach (var obj in objects) obj.Despawn();
        objects.Clear();
    }
}
