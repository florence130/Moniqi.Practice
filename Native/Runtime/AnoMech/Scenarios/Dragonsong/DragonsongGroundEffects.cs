using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

// Presentation lifetime follows the mechanic's existing active interval.
public sealed class DragonsongGroundEffects
{
    public const uint Twister = 0x1E8910;
    public const uint LiquidHeaven = 0x1EB684;
    public const uint WingsOfSalvation = 0x1EB685;
    public const uint MeteorVisual = 0x1EB687;
    public const uint AkhMorn = 0x1EB683;
    public const uint Fire = 0x1EB686;
    public const uint Ice = 0x1EB682;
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
