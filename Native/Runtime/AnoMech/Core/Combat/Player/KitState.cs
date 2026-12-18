using System;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.Player;

// What a kit reads and writes while the server answers an action: the caster's level and
// statuses, the job gauge's server bytes, and the scheduler for later server events.
public sealed unsafe class KitState(SimWorld world, SimPlayer player)
{
    public SimWorld World { get; } = world;
    public SimPlayer Player { get; } = player;
    internal byte[]? SimulatedGauge { get; init; }
    // The effective (duty-synced) level, refreshed before each response.
    public int Level { get; internal set; }

    // Bumped when the run resets, so a delayed event from the previous one does nothing.
    public int Generation { get; internal set; }
    // A kit's own timer identity (Life of the Dragon), so a superseded timer's end does nothing.
    public int TimerGeneration { get; set; }

    public bool HasStatus(ushort statusId) => Player.FindStatus(statusId, Player.GameObjectId) != null;

    public void RemoveStatus(ushort statusId) => Player.RemoveStatus(statusId, Player.GameObjectId);

    // One of the 14 gauge bytes the server sends (JobGaugeManager from +0x10).
    public byte Gauge(int index)
    {
        if (SimulatedGauge is { } values) return values[index];
        var live = FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager.Instance();
        return live == null ? (byte)0 : ((byte*)live + ActorGaugePacket.ManagerValuesOffset)[index];
    }

    public void EditGauge(Action<Span<byte>> edit)
    {
        if (SimulatedGauge is { } values)
        {
            edit(values);
            return;
        }
        using var scope = JobGaugeEdit.Begin();
        if (scope.Gauge == null) return;
        edit(new Span<byte>((byte*)scope.Gauge + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength));
    }

    // Runs on the run's own clock; dropped if the run has reset meanwhile.
    public void After(float delay, Action action)
    {
        var generation = Generation;
        World.Events.AddUnowned(delay, () => { if (generation == Generation) action(); });
    }
}
