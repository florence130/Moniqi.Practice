using System.Collections.Generic;
using System.Text.Json.Serialization;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

// What the host's sim sent its own game client in one frame, in order, for every peer to play on
// its own (PacketRecorder, PacketReplay).
public sealed record GamePacketsMessage(List<GamePacket> Packets, RoomEvents? Events = null) : MpMessage, IHostOnlyMessage
{
    public System.Guid Pull { get; init; }
    public float HostTime { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ClockHeld { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomPracticeBatch? Practice { get; init; }
}
public sealed record RoomEvents(System.Guid Pull, int Last, string[] Lines);
// The ordered game stream already carries the matching action effects. Numerical results
// here are solely for guest meters, with no native actor identifier or free-form text.
public sealed record RoomPracticeBatch(int First, RoomPracticeHit[] Hits);
public readonly record struct RoomPracticeHit(int Ms, int Seat, int Job, int Target, uint Action, uint Amount);

// An actor as every client can find it: a party seat, the receiving client's own player, or an
// actor the host spawned, by its entity id on the host. Never a party member's entity id, which
// differs on every client.
internal static class PacketActor
{
    public const uint None = 0;
    private const uint FirstSeat = 1;
    public const uint Self = FirstSeat + 8;

    public static uint Seat(PartyRole role) => FirstSeat + (uint)role;

    public static bool IsSeat(uint actor, out PartyRole role)
    {
        role = (PartyRole)(actor - FirstSeat);
        return actor >= FirstSeat && actor < Self;
    }

    public static bool IsSpawned(uint actor) => actor > Self;

    // Slots can be reused with the same entity number. Verify the actual
    // companion before moving or retiring a room-owned presentation.
    internal static bool OwnsPet(SimEnemy actor) =>
        actor.SpawnConfig.PetOwnership is { } binding &&
        actor.Proxy is ICombatPetReadback read && read.ReadPetIdentity() is { SubKind: 2 } identity &&
        identity.OwnerEntityId == binding.OwnerEntityId && identity.EntityId == actor.ExpectedPacketEntityId &&
        identity.ModelCharaId == actor.SpawnConfig.ModelCharaId;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "k")]
[JsonDerivedType(typeof(SpawnNpcPacket), "npc")]
[JsonDerivedType(typeof(ShadowChargesPacket), "shadowCharges")]
[JsonDerivedType(typeof(GroundFieldPacket), "field")]
[JsonDerivedType(typeof(WaymarksPacket), "waymarks")]
[JsonDerivedType(typeof(SpawnObjPacket), "obj")]
[JsonDerivedType(typeof(DespawnPacket), "despawn")]
[JsonDerivedType(typeof(SetPosPacket), "setPos")]
[JsonDerivedType(typeof(ModelScalePacket), "modelScale")]
[JsonDerivedType(typeof(MovePacket), "move")]
[JsonDerivedType(typeof(NpcKnockbackPacket), "npcKnockback")]
[JsonDerivedType(typeof(CastPacket), "cast")]
[JsonDerivedType(typeof(EffectPacket), "effect")]
[JsonDerivedType(typeof(DirectDamageTextPacket), "damageText")]
[JsonDerivedType(typeof(EffectResultPacket), "effectResult")]
[JsonDerivedType(typeof(ControlPacket), "control")]
[JsonDerivedType(typeof(ControlTargetPacket), "controlTarget")]
[JsonDerivedType(typeof(StatusListPacket), "statuses")]
[JsonDerivedType(typeof(MapEffectPacket), "mapEffect")]
[JsonDerivedType(typeof(MapEffectSnapshotPacket), "mapSnapshot")]
[JsonDerivedType(typeof(DirectorUpdatePacket), "director")]
[JsonDerivedType(typeof(DirectorDataPacket), "directorData")]
[JsonDerivedType(typeof(CommencePacket), "commence")]
[JsonDerivedType(typeof(SpeechPacket), "speech")]
[JsonDerivedType(typeof(LinkedTimelinesPacket), "timelines")]
[JsonDerivedType(typeof(HatersPacket), "haters")]
[JsonDerivedType(typeof(WeatherPacket), "weather")]
[JsonDerivedType(typeof(AfflictionsPacket), "afflictions")]
[JsonDerivedType(typeof(RoomScenePacket), "scene")]
public abstract record GamePacket
{
    // The seat whose own client showed this already, its player's own action: that client skips it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PartyRole? ShownBy { get; init; }
    // Only a cue the host issued against a ready NPC asks for its local model.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresModel { get; init; }
}

// Positions and rotations are world space, as the natives take them.
public sealed record SpawnNpcPacket(
    uint Actor, uint BNpcBaseId, uint NameId, byte Level, bool Targetable, EnemyListMode EnemyList, SpawnVisibility Visibility,
    uint ModelCharaId, byte? InitialModeAttributeFlags, uint? DisplayFlags, bool Engaged, uint LayoutId, bool IsHostile,
    float X, float Y, float Z, float Rotation, byte ModelState, byte ModelScale, NpcAppearance? Appearance, List<SpawnStatus>? Statuses,
    uint PetOwner = 0, uint PetRow = 0, uint? MaxHealth = null, uint? InitialHealth = null,
    bool ProtectWithParty = false, byte? BattalionOverride = null)
    : GamePacket
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Generation { get; init; }
}

// Row zero retires exactly one confirmed placement.
public sealed record ShadowChargesPacket(uint Owner, int Charges) : GamePacket;
public sealed record GroundFieldPacket(uint Id, uint Row, float X = 0, float Y = 0, float Z = 0) : GamePacket;

public sealed record SpawnObjPacket(
    uint Actor, uint EObjId, sbyte ObjectIndex, byte TargetableStatus, bool Hidden, uint EntityId, uint LayoutId, uint EventId,
    uint Owner, uint GimmickId, float Radius, ushort FateId, byte EventState, uint Arg2, ushort TimelineState,
    float X, float Y, float Z, float Rotation) : GamePacket
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Generation { get; init; }
}

// Only durable state travels in a checkpoint. Executions, damage, casts and one-shot
// effects continue to use the numbered event stream.
public sealed record RoomScenePacket(long Revision, bool Opening, RoomActorFrame[] Actors, RoomSeatFrame[] Seats) : GamePacket
{
    public ushort[]? Arena { get; init; }
    public GroundFieldPacket[]? Fields { get; init; }
}
public sealed record RoomActorFrame(SpawnNpcPacket? Npc, SpawnObjPacket? Object, ControlPacket[] Controls,
    ModelScalePacket? Scale, StatusListPacket? Status, uint HealthFloor)
{
    public bool HostDrawn { get; init; }
    public bool Stationary { get; init; }
}
public sealed record RoomSeatFrame(long Life, StatusListPacket Status)
{
    public SetPosPacket? RestingBot { get; init; }
}

public sealed record DespawnPacket(uint Actor) : GamePacket;

public sealed record SetPosPacket(uint Actor, float X, float Y, float Z, float Rotation) : GamePacket;
public sealed record ModelScalePacket(uint Actor, float Scale) : GamePacket;

public sealed record MovePacket(uint Actor, float X, float Y, float Z, float Rotation, ActorMoveFlags Flags, float Speed) : GamePacket;

public sealed record NpcKnockbackPacket(uint Actor, float X, float Y, float Z, float Rotation, float DurationSeconds) : GamePacket;

public sealed record CastPacket(
    uint Actor, uint ActionId, ActionType ActionType, float CastTime, float OmenDelay, bool Interruptible, float Rotation,
    float X, float Y, float Z, uint Target, uint Ballista) : GamePacket
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long CastRevision { get; init; }
}

// Sequence is the host's global one, which its EffectResults name.
public sealed record EffectPacket(
    uint Actor, uint Sequence, uint ActionId, ActionType ActionType, float AnimationLock, ushort SpellId, byte AnimationVariation,
    byte Flags, float Rotation, float X, float Y, float Z, uint AnimationTarget, List<EffectTargetPacket>? Targets, uint Ballista, ushort OwnerInput = 0, uint IssuedAction = 0) : GamePacket;

public sealed record EffectTargetPacket(uint Target, List<ActionEffectEntry>? Effects);

// Health is on the host's scale, MaxHealth that actor's maximum on the host.
public sealed record DirectDamageTextPacket(uint Actor, uint Target, uint ActionId, uint Amount, byte Flags) : GamePacket;
public sealed record EffectResultPacket(uint Actor, uint Sequence, byte TargetIndex, uint Health, uint MaxHealth) : GamePacket;

// An argument that names an actor goes as ArgActor, at Args[ArgIndex]. OwnerOnly: an ActorControlSelf
// only the seat's own client acts on.
public sealed record ControlPacket(uint Actor, uint Category, uint[] Args, int ArgIndex = -1, uint ArgActor = 0, bool OwnerOnly = false) : GamePacket;

public sealed record ControlTargetPacket(uint Actor, uint Category, uint Target, uint[] Args, int ArgIndex = -1, uint ArgActor = 0) : GamePacket;

public sealed record StatusListPacket(uint Actor, List<StatusSlotPacket> Slots, uint Health, uint MaxHealth, uint Mana, byte Shield) : GamePacket
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomVitalChange? Vital { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? SeatLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public byte? TimerHoldSlot { get; init; }
}

public sealed record RoomVitalChange(System.Guid Mutation, System.Guid Lease, uint Source, long SourceLife, long TargetLife,
    ushort Status, uint Baseline, uint Before, uint Sequence, bool Retiring, bool Release);

public sealed record StatusSlotPacket(byte Slot, ushort StatusId, ushort Param, float RemainingTime, uint Source);

public sealed record MapEffectPacket(uint PacketFlags, byte Index) : GamePacket;

public sealed record MapEffectSnapshotPacket(ushort[] States, bool ZoneIn) : GamePacket;

public sealed record DirectorUpdatePacket(uint Category, uint Arg1, uint Arg2, uint Arg3, uint Arg4, uint Arg5, uint Arg6) : GamePacket;

public sealed record DirectorDataPacket(byte Sequence, byte Unknown, byte[] Data) : GamePacket;

public sealed record CommencePacket : GamePacket;

public enum SpeechKind : byte { Voice, Yell, Balloon, BattleTalk }
public sealed record SpeechPacket(SpeechKind Kind, uint Actor, uint Row, uint Name = 0,
    bool Resident = false, float Duration = 0, byte Style = 0) : GamePacket;
public sealed record TimelineTrack(uint Actor, ushort Timeline);
public sealed record LinkedTimelinesPacket(uint RequiredModel, float Start, float LatestStart,
    List<TimelineTrack> Tracks, bool RequireAllModels = false) : GamePacket;

public sealed record HatersPacket(List<HaterPacket> Haters) : GamePacket;

public sealed record HaterPacket(uint Actor, byte Enmity);

// AfterLoad: IZoneControl.ApplyWeather, which waits for a fresh load to settle.
public sealed record WeatherPacket(byte WeatherId, float Transition, bool AfterLoad) : GamePacket;

// The server's PlayerStateFlags for a seat's own client: the host computes it from the statuses
// it holds on that seat, as SimPlayer does for the local player.
public sealed record AfflictionsPacket(uint Actor, bool Status, bool Control) : GamePacket;
