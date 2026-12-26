using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.SimObjects;

public sealed partial class SimParty
{
    private readonly float[] repairDelay = new float[8];
    private readonly (SimNpc Actor, long Life, RoomSeatRestore State)?[] seatRecovery = new (SimNpc, long, RoomSeatRestore)?[8];
    private Guid seatPull;
    private int pendingRoomBindings;

    private bool RecoverableSeat(int index) =>
        slots[index] is SimNpc && Plugin.Multiplayer is { IsLan: true, IsRunning: true } room &&
        room.Session.PullId == seatPull && seatPull != Guid.Empty;

    internal bool RoomSeatsPresent =>
        slots.All(member => member is SimPlayer { IsActive: true } or
            SimNpc { PacketSpawnPending: false, PacketSpawnFailed: false, LostRoomActor: false });

    internal void PrepareRoomSeats(Guid pull)
    {
        seatPull = pull;
        pendingRoomBindings = (1 << slots.Length) - 1;
        Array.Clear(seatRecovery);
        Array.Clear(repairDelay);
        foreach (var member in AllMembers())
        {
            member.BeginRoomPull(pull);
            if (member is SimNpc npc)
            {
                npc.GuardRoomSlot = true;
                npc.AllowReplaySpawnFrames(180);
            }
        }
    }

    // GuardRoomSlot hides a pending proxy until the native entity matches. Bind
    // each batch of arrivals before replay, even if another seat is still loading.
    internal bool TakeReadyRoomBindings(Guid pull)
    {
        if (pendingRoomBindings == 0 || pull == Guid.Empty || pull != seatPull) return false;
        var before = pendingRoomBindings;
        for (var i = 0; i < slots.Length; ++i)
            if ((pendingRoomBindings & (1 << i)) != 0 && slots[i] is (SimPlayer { IsActive: true } or
                SimNpc { PacketSpawnPending: false, PacketSpawnFailed: false, LostRoomActor: false }))
                pendingRoomBindings &= ~(1 << i);
        return before != pendingRoomBindings;
    }

    // The most recent complete framework frame is the only local source for a
    // replacement's vital state. A host must keep the original combat identity.
    internal void RememberRoomSeats(Guid pull, bool host)
    {
        if (pull != seatPull || pull == Guid.Empty) return;
        for (int i = 0; i < slots.Length; ++i)
            if (slots[i] is SimNpc { PacketSpawnPending: false, PacketSpawnFailed: false,
                Proxy: { Exists: true, Slot: >= 0, MaxHealth: > 0 } native } actor &&
                native.EntityId == actor.ExpectedPacketEntityId && native.Health <= native.MaxHealth &&
                actor.Dead == (native.Health == 0))
                seatRecovery[i] = (actor, actor.LifeRevision, new(native.Slot, native.Health,
                    native.MaxHealth, native.Mana, actor.Dead, host));
    }

    internal bool ResumeHostSeats(Guid pull, float elapsed)
    {
        if (pull != seatPull || pull == Guid.Empty) return true;
        for (int i = 0; i < slots.Length; ++i)
            if (slots[i] is SimNpc { PacketSpawnPending: true } pending && seatRecovery[i]?.Actor == pending)
                pending.PollRoomSpawn();
        if (RoomSeatsPresent) return true;
        RepairRoomSeats(pull, false, elapsed);
        return RoomSeatsPresent;
    }

    internal bool RepairRoomSeats(Guid pull, bool opening, float elapsed)
    {
        if (world == null || pull == Guid.Empty || pull != seatPull) return false;
        bool changed = false;
        for (int i = 0; i < slots.Length; ++i)
        {
            if (seated[i] is not (BotSlot or PuppetSlot) || (repairDelay[i] -= elapsed) > 0) continue;
            if (slots[i] == null && opening)
            {
                repairDelay[i] = .25f;
                if (PartyCreator.Spawn(seated[i]!, world, (PartyRole)i, entryPlacements[i]) is not { } replacement) continue;
                SetSlot((PartyRole)i, replacement);
                var created = (SimNpc)replacement;
                created.SimEvents = world.SimEvents;
                created.BeginRoomPull(pull);
                created.GuardRoomSlot = true;
                created.AllowReplaySpawnFrames(180);
            }
            else if (slots[i] is SimNpc { LostRoomActor: true } npc)
            {
                repairDelay[i] = .25f;
                if (Natives.BattleCharas.IsInCharacterManager(npc.ExpectedPacketEntityId)) continue;
                var level = ActionLevelCap ?? Natives.Data.DutyLevel(world.Map.TerritoryId) ?? (byte)100;
                var preset = npc.RoomOutfit ?? PartyCreator.Outfit(seated[i]!, level);
                if (preset == null) continue;
                if (!opening)
                {
                    if (seatRecovery[i] is { } previous && previous.Actor == npc && previous.Life == npc.LifeRevision)
                        preset = preset with { Restore = previous.State };
                    else if (Plugin.Multiplayer?.IsHost == true) continue;
                    else if (npc.Dead) preset = preset with { Restore = new(-1, 0,
                        preset.EncounterMaximumHealth ?? PartyMemberPreset.DefaultMaximumHealth, 0, true, false) };
                }
                var pose = new Placement(npc.Position, npc.Rotation);
                if (Natives.BattleCharas.SpawnDoppel(preset, level, world.Coordinates.ToGlobal(pose),
                    out var entityId) is not { } proxy) continue;
                npc.RebindRoomActor(proxy, entityId, pose, !opening);
            }
            else continue;
            savedVoices[i] = null;
            pendingRoomBindings |= 1 << i;
            changed = true;
        }
        return changed;
    }
}
