using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

internal sealed partial class PacketRecorder
{
    private SceneRegistry? scene;

    internal long EnemyGeneration(uint actor) =>
        scene?.Actors.GetValueOrDefault(actor)?.Spawn is SpawnNpcPacket npc ? npc.Generation : 0;

    // A missing native has no Despawn callback. Retire just that presentation
    // generation before the slot can be advertised as a new summon.
    internal void ForgetMissingPet(PartyRole role, uint entity, long generation)
    {
        if (generation > 0 && scene?.Actors.GetValueOrDefault(entity)?.Spawn is SpawnNpcPacket pet &&
            pet.Generation == generation && pet.PetOwner == PacketActor.Seat(role) && pet.ShownBy == role)
            RecordDespawn(entity);
    }

    internal void BeginLanPull()
    {
        // A recorder can outlive the pull. Never tag the previous teardown with the new pull ID.
        Recording = false;
        pending.Clear();
        spawned.Clear();
        gone.Clear();
        afflictions.Clear();
        scene = new();
    }

    private StatusListPacket StatusPacket(uint actor, IReadOnlyList<StatusSlot> statuses, uint health,
        uint maximum, uint mana, byte shield)
    {
        var slots = new List<StatusSlotPacket>();
        for (var i = 0; i < statuses.Count; i++)
            if (statuses[i] is { StatusId: not 0 } s)
                slots.Add(new StatusSlotPacket((byte)i, s.StatusId, s.Param, s.RemainingTime, SourceOf(s.SourceEntityId)));
        return new(actor, slots, health, maximum, mana, shield);
    }

    private StatusListPacket? CurrentStatus(uint actor, SimCharacter member)
    {
        if (member.Proxy is not { Exists: true, MaxHealth: > 0 } proxy) return null;
        var (slots, shield) = member.CaptureStatusList(proxy.MaxHealth);
        return StatusPacket(actor, slots, proxy.Health, proxy.MaxHealth, proxy.Mana, shield)
            with { TimerHoldSlot = member.TimerHoldSlot };
    }

    // The host scatters bots around the entrance. Peers independently seat
    // puppets on a fixed ring. Once all seats exist, send the actual bot poses
    // through their ordinary stream, without publishing pre-combat vitals.
    internal void RecordOpeningBotPositions(SimWorld world)
    {
        foreach (var (role, member) in world.Party.FilledSlots())
            if (member is SimPartyNpc { Proxy: { Exists: true } proxy, MoveDestination: null, IsForcedMoving: false } bot &&
                seats.TryGetValue(proxy, out var tagged) && tagged.Role == role && tagged.Kind == SeatKind.Bot)
            {
                var point = world.Coordinates.ToGlobal(bot.Position);
                Add(new SetPosPacket(PacketActor.Seat(role), point.X, point.Y, point.Z, bot.Rotation));
            }
    }

    internal RoomScenePacket? CaptureScene(SimWorld world, bool opening, bool includeOpeningSeats = false)
    {
        if (scene == null || !Recording || scene.Actors.Count > NetGuard.MaxReportedEnemies) return null;
        var actors = new List<RoomActorFrame>(scene.Actors.Count);
        var members = new List<RoomSeatFrame>(8);
        var enemies = new Dictionary<uint, SimEnemy>();
        foreach (var child in world.Children)
            if (child is SimEnemy { IsActive: true, PacketSpawnPending: false, PacketSpawnFailed: false } enemy &&
                enemy.EntityId == enemy.ExpectedPacketEntityId) enemies[enemy.EntityId] = enemy;
        foreach (var (id, state) in scene.Actors)
        {
            var npc = state.Spawn as SpawnNpcPacket;
            StatusListPacket? status = null;
            bool drawn = false, stationary = false;
            uint floor = 0;
            if (npc != null && enemies.TryGetValue(id, out var enemy))
            {
                var point = world.Coordinates.ToGlobal(enemy.Position);
                npc = npc with { X = point.X, Y = point.Y, Z = point.Z, Rotation = enemy.Rotation, Targetable = enemy.Targetable };
                if (enemy is { Health: > 0, MaxHealth: > 0 } && npc.MaxHealth != null)
                    npc = npc with { MaxHealth = enemy.MaxHealth, InitialHealth = enemy.Health };
                status = CurrentStatus(id, enemy);
                floor = enemy.HealthFloor;
                // HostDrawn authorizes recovery even when the host isn't looking at the target.
                drawn = enemy.Proxy is { Exists: true, HasDrawObject: true, IsModelReady: true };
                stationary = enemy.MoveDestination == null && !enemy.IsForcedMoving;
            }
            actors.Add(new(npc, state.Spawn as SpawnObjPacket, [.. state.Controls.Values], state.Scale, status, floor)
                { HostDrawn = drawn, Stationary = stationary });
        }
        // Initial entry still has provisional HP and seats. Once everyone
        // is seated an opening checkpoint can also recover a missed buff.
        if (!opening || includeOpeningSeats)
            foreach (var (role, member) in world.Party.FilledSlots())
                if (member is SimCharacter character && CurrentStatus(PacketActor.Seat(role), character) is { } status)
                {
                    SetPosPacket? resting = null;
                    if (character is SimPartyNpc { MoveDestination: null, IsForcedMoving: false, Proxy: { } proxy } &&
                        seats.TryGetValue(proxy, out var tagged) && tagged.Kind == SeatKind.Bot)
                    {
                        var point = world.Coordinates.ToGlobal(character.Position);
                        resting = new(status.Actor, point.X, point.Y, point.Z, character.Rotation);
                    }
                    members.Add(new(character.LifeRevision, status) { RestingBot = resting });
                }
        return new(++scene.Revision, opening, [.. actors], [.. members])
        {
            Arena = scene.Arena?.ToArray(),
            Fields = scene.Fields.Count <= 64 ? [.. scene.Fields.Values] : null,
        };
    }

    internal static bool DurableControl(ControlPacket control) => control is
        { Category: 0x00 or 0x02 or 0x04 or 0x24 or 0x31 or 0x36 or 0x3E or 0x3F or 0x199 } or
        { Category: 0x197, Args: [ActionTimelineId.WarpEnd or ActionTimelineId.WarpEnd2 or
            ActionTimelineId.WarpStart or ActionTimelineId.WarpStart2, ..] };

    private sealed class SceneRegistry
    {
        internal sealed class Actor(GamePacket spawn)
        {
            internal readonly GamePacket Spawn = spawn;
            internal readonly Dictionary<uint, ControlPacket> Controls = [];
            internal ModelScalePacket? Scale;
        }
        internal readonly Dictionary<uint, Actor> Actors = [];
        internal readonly Dictionary<uint, GroundFieldPacket> Fields = [];
        internal ushort[]? Arena;
        internal long Revision;
        private long generation;

        internal GamePacket Track(GamePacket packet)
        {
            switch (packet)
            {
                case SpawnNpcPacket npc:
                    packet = npc with { Generation = ++generation };
                    Actors[npc.Actor] = new(packet);
                    break;
                case SpawnObjPacket prop:
                    packet = prop with { Generation = ++generation };
                    Actors[prop.Actor] = new(packet);
                    break;
                case DespawnPacket gone: Actors.Remove(gone.Actor); break;
                case GroundFieldPacket field:
                    if (field.Row == 0) Fields.Remove(field.Id);
                    else Fields[field.Id] = field;
                    break;
                case ModelScalePacket scale when Actors.TryGetValue(scale.Actor, out var scaled):
                    scaled.Scale = scale;
                    break;
                case ControlPacket control when DurableControl(control) && Actors.TryGetValue(control.Actor, out var actor):
                    if (control.Category == 0x24) actor.Controls.Remove(0x197);
                    if (control.Category == 0x197) actor.Controls.Remove(0x24);
                    actor.Controls[control.Category] = control;
                    break;
            }
            return packet;
        }
    }
}
