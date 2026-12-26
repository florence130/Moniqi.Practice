using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Multiplayer;

internal sealed partial class PacketReplay
{
    private sealed record RetrySpawn(GamePacket Packet, int Frames);
    private readonly Dictionary<uint, RetrySpawn> retrySpawns = [];
    private readonly Dictionary<uint, long> generations = [];
    private readonly Dictionary<uint, int> unloadedCopies = [];
    private readonly HashSet<uint> drawRepairs = [];
    private ushort[]? arenaResting;
    private long sceneRevision;
    private SpawnNpcPacket[]? openingActors;
    internal bool OpeningArrived => OpeningWaitReason == null;
    internal string? OpeningWaitReason
    {
        get
        {
            if (openingActors == null) return "正在等待房主的入场快照。";
            foreach (var npc in openingActors)
            {
                if (GenerationOf(npc.Actor) != npc.Generation || Character(npc.Actor) is not { } actor)
                    return "正在等待场景中的角色生成。";
                if (npc.Visibility != SpawnVisibility.Visible || !npc.Targetable) continue;
                // A streamed, targetable model can stay outside this client's view for the
                // entire opening. Camera visibility must not block the room or change its target.
                if (!actor.HasDrawObject || !actor.IsModelReady) return "正在等待首领模型加载。";
                if ((actor.TargetableStatus & (byte)ObjectTargetableFlags.IsTargetable) == 0)
                    return "正在等待首领可以选中。";
            }
            return null;
        }
    }
    internal bool AwaitingActor(uint actor) => Readiness(actor) == false;
    internal long GenerationOf(uint actor) => generations.GetValueOrDefault(actor);

    private bool BeginSpawn(uint actor, long generation)
    {
        if (!PacketActor.IsSpawned(actor) || generation < 0) return false;
        if (generations.TryGetValue(actor, out var current) && current >= generation) return false;
        if (generation > 0 && generations.Count >= NetGuard.MaxReportedEnemies && !generations.ContainsKey(actor)) return false;
        if (spawned.ContainsKey(actor) || pendingPets.ContainsKey(actor) || retrySpawns.ContainsKey(actor)) Despawn(actor);
        if (generation > 0) generations[actor] = generation;
        return true;
    }

    private bool LostVisibleBoss(uint id, RoomActorFrame row)
    {
        // Only the host can authorize a visible target. A single draw transition, a warp
        // or an invisible helper must never cause an extra local spawn.
        if (row is not { HostDrawn: true, Npc: { Visibility: SpawnVisibility.Visible, Targetable: true, IsHostile: true, PetOwner: 0 } } ||
            row.Controls.Any(c => c is { Category: 0x197, Args: [ActionTimelineId.WarpStart or ActionTimelineId.WarpStart2, ..] }) ||
            waiting.ContainsKey(id) || modelCues.ContainsKey(id) || Character(id) is not { Exists: true } native)
        {
            unloadedCopies.Remove(id);
            return false;
        }
        if (native.HasDrawObject && native.IsModelReady)
        {
            unloadedCopies.Remove(id);
            drawRepairs.Remove(id);
            return false;
        }
        // Allow four consecutive checkpoints for streaming. A slow client gets one
        // replacement, never a reset every two seconds while it is loading.
        if (drawRepairs.Contains(id)) return false;
        var missing = unloadedCopies[id] = unloadedCopies.GetValueOrDefault(id) + 1;
        return missing >= 4;
    }

    private void ReconcileArena(RoomScenePacket frame)
    {
        // The high word of a map effect starts a timeline. Only resting states belong
        // in a checkpoint, and a queued real event always takes precedence.
        if (frame.Arena is { Length: > 0 and <= NetGuard.MaxMapEffectSlots } states &&
            arena.Count == 0 && (arenaResting == null || !states.AsSpan().SequenceEqual(arenaResting)))
            QueueArena(new MapEffectSnapshotPacket(states, false));
        if (frame.Fields is not { Length: <= 64 } active ||
            active.Any(f => f == null || f.Row == 0 || f.Id == 0 || !GroundPresentation.KnownField(f.Row) ||
                !NetGuard.TryPosition(f.X, f.Y, f.Z, out _))) return;
        foreach (var id in fields.Keys.ToArray())
            if (!active.Any(f => f.Id == id && f.ShownBy != myRole)) GroundField(new(id, 0));
        foreach (var field in active)
            if (field.ShownBy != myRole) GroundField(field, repair: true);
    }

    // The native slot pool can be temporarily full during a phase change.
    // Preserve the original packet order, including cast and marker deadlines.
    private void DeferSpawn(uint actor, GamePacket packet)
    {
        if (retrySpawns.Count >= NetGuard.MaxReportedEnemies || retrySpawns.ContainsKey(actor)) return;
        retrySpawns.Add(actor, new(packet, 0));
        DiagnosticLog.Warn($"[Multiplayer] Native spawn pending for 0x{actor:X}.");
    }

    private void RetrySpawns()
    {
        foreach (var (id, retry) in retrySpawns.ToArray())
        {
            if (!retrySpawns.ContainsKey(id)) continue;
            var frames = retry.Frames + 1;
            if (frames >= MaxWaitFrames)
            {
                DiagnosticLog.Warn($"[Multiplayer] Native spawn timed out for 0x{id:X}, awaiting the next checkpoint.");
                Despawn(id);
                continue;
            }
            retrySpawns[id] = retry with { Frames = frames };
            if (frames > 3 && frames % 10 != 0) continue;
            if (retry.Packet is SpawnNpcPacket npc) SpawnNpc(npc, retry: true);
            else if (retry.Packet is SpawnObjPacket obj) SpawnObject(obj, retry: true);
            if (spawned.ContainsKey(id)) retrySpawns.Remove(id);
        }
    }

    private bool PetNeedsRebind(RoomActorFrame row, Spawned copy)
    {
        if (row.Npc is not { PetOwner: not 0 } pet || copy.Enemy is not { } actor) return false;
        // The seat survives a model repair, but its local entity number may change.
        // Keep the old copy while the replacement is streaming, then rebind once.
        if (Character(pet.PetOwner) is { Exists: true, EntityId: not (0 or NoTarget) } owner &&
            actor.SpawnConfig.PetOwnership?.OwnerEntityId != owner.EntityId) return true;
        return actor is { PacketSpawnPending: false, Proxy.IsModelReady: true } && !PacketActor.OwnsPet(actor);
    }

    private void Reconcile(RoomScenePacket frame, float batchAge)
    {
        if (frame.Revision <= sceneRevision || frame.Actors is not { Length: <= NetGuard.MaxReportedEnemies } ||
            frame.Seats is not { Length: <= 8 }) return;
        var live = new Dictionary<uint, RoomActorFrame>();
        // Validate the complete actor list before treating omissions as despawns.
        // A damaged checkpoint must not evict the last good copy or advance its revision.
        foreach (var row in frame.Actors)
        {
            if (row == null || (row.Npc == null) == (row.Object == null) || row.Controls is not { Length: <= 12 }) return;
            var id = row.Npc?.Actor ?? row.Object!.Actor;
            var generation = row.Npc?.Generation ?? row.Object!.Generation;
            if (generation <= 0 || generation < generations.GetValueOrDefault(id) ||
                (row.Npc is { } npc ? !TryNpcConfig(npc, out _, out _) : !TryObjectPosition(row.Object!, out _)) ||
                row.Controls.Any(c => c == null || c.Actor != id || c.Args is not { Length: 8 } || !PacketRecorder.DurableControl(c)) ||
                row.Scale is { } scale && (scale.Actor != id || scale.Scale is not (> 0 and <= 10)) ||
                row.Status is { } status && (status.Actor != id || status.Vital != null || !ValidStatus(status))) return;
            if ((row.Npc?.ShownBy ?? row.Object?.ShownBy) == myRole) continue;
            if (!live.TryAdd(id, row)) return;
        }
        sceneRevision = frame.Revision;
        ReconcileArena(frame);
        if (frame.Opening)
            openingActors = live.Values.Select(row => row.Npc).OfType<SpawnNpcPacket>()
                .Where(npc => npc is { IsHostile: true, PetOwner: 0 }).ToArray();
        foreach (var id in generations.Keys.ToArray())
            if (!live.ContainsKey(id)) Despawn(id);

        // Register every identity before applying statuses whose sources may
        // occur later in the same checkpoint. Healthy actors keep their native slot.
        var repaired = new HashSet<uint>();
        foreach (var (id, row) in live)
        {
            var generation = row.Npc?.Generation ?? row.Object!.Generation;
            var same = generations.GetValueOrDefault(id) == generation;
            var redraw = same && LostVisibleBoss(id, row);
            if (same && !redraw &&
                (retrySpawns.ContainsKey(id) || pendingPets.ContainsKey(id) ||
                    spawned.TryGetValue(id, out var copy) && !PetNeedsRebind(row, copy) && (copy.Enemy?.PacketSpawnPending == true ||
                        Readiness(id) == true && copy.Enemy?.IsActive != false && copy.Prop?.IsActive != false))) continue;
            if (same) Despawn(id);
            Apply((GamePacket?)row.Npc ?? row.Object!);
            if (redraw) drawRepairs.Add(id);
            repaired.Add(id);
        }
        foreach (var (id, row) in live)
        {
            if (generations.GetValueOrDefault(id) != (row.Npc?.Generation ?? row.Object!.Generation)) continue;
            if (repaired.Contains(id))
            {
                foreach (var control in row.Controls) Apply(control);
                if (row.Scale is { } scale) Apply(scale);
            }
            if (row.Npc is { IsHostile: true } npc && spawned.GetValueOrDefault(id)?.Enemy is { } enemy)
            {
                if (!frame.Opening && row.HealthFloor <= NetGuard.MaxHp) enemy.HealthFloor = row.HealthFloor;
                if (row.Stationary && npc.Visibility != SpawnVisibility.InvisibleHelper &&
                    !waiting.ContainsKey(id) && !modelCues.ContainsKey(id) && !latePoses.ContainsKey(id) &&
                    Character(id) is { IsModelReady: true } native &&
                    NetGuard.TryPosition(npc.X, npc.Y, npc.Z, out var position) &&
                    Vector3.DistanceSquared(position, native.Position) > 1)
                    Apply(new SetPosPacket(id, position.X, position.Y, position.Z, NetGuard.Rotation(npc.Rotation)));
                if (enemy.Targetable != npc.Targetable || Readiness(id) == false || Character(id) is { } proxy &&
                    ((proxy.TargetableStatus & (byte)ObjectTargetableFlags.IsTargetable) != 0) != npc.Targetable)
                    Apply(new ControlPacket(id, 0x36, [npc.Targetable ? 1u : 0u, 0, 0, 0, 0, 0, 0, 0]));
            }
            if (row.Status is { } status) Apply(status, batchAge);
        }
        foreach (var seat in frame.Seats)
            if (seat?.Status is { Vital: null } status && PacketActor.IsSeat(status.Actor, out var role) &&
                world.Party.Get(role) is SimCharacter member && member.LifeRevision == seat.Life &&
                member.Dead == (status.Health == 0) && ValidStatus(status))
            {
                Apply(status with { SeatLife = seat.Life }, batchAge);
                // A bot's last walk can have been lost while its native doppel was absent.
                // All real players, including delegated ones, keep their own pose stream.
                if (role != myRole && member.Proxy is PeerProxy { Seat: PeerSeat.Bot } &&
                    seat.RestingBot is { } resting && resting.Actor == status.Actor &&
                    NetGuard.TryPosition(resting.X, resting.Y, resting.Z, out var spot) &&
                    !waiting.ContainsKey(status.Actor) && !latePoses.ContainsKey(status.Actor) &&
                    Character(status.Actor) is { Exists: true } native && Vector3.DistanceSquared(native.Position, spot) > 1 &&
                    Vector3.DistanceSquared(world.Coordinates.ToGlobal(member.Position), spot) > 1)
                    Apply(resting);
            }
    }

    private static bool ValidStatus(StatusListPacket packet) =>
        packet.Slots is { Count: <= StatusSlots } && packet.MaxHealth is > 0 and <= NetGuard.MaxHp &&
        packet.Health <= packet.MaxHealth && packet.Shield <= 100 && packet.Slots.All(s => s != null && s.Slot < StatusSlots);
}
