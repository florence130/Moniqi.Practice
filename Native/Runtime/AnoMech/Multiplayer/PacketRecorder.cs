using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Multiplayer;

// Host: what its sim sends its own game client, recorded as it goes out so every peer can play it
// on its own. Installed over Natives for the multiplayer stay; every call reaches the real client
// first. Recording starts with the first run: the zone-in each client makes for itself (zone,
// spawn wall, first phase, party seating) is not the host's to send.
internal sealed partial class PacketRecorder
{
    private const uint NoTarget = 0xE0000000;

    private readonly IBattleCharas realCharas;
    internal IRoomEmotes? RoomEmotes => realCharas as IRoomEmotes;
    private readonly IEventObjects realObjects;
    private readonly IMapEffects realMap;
    private readonly IInstanceContentDirector realDirector;
    private readonly IHaterList realHaters;
    private readonly IZoneControl realZone;
    private readonly IGroundVfx realGround;
    private uint nextField;

    private readonly List<GamePacket> pending = [];
    // Host entity ids of the actors spawned while recording: the only ones peers have.
    private readonly HashSet<uint> spawned = [];
    // Those despawned since, which a status still names as its applier.
    private readonly HashSet<uint> gone = [];
    private readonly Dictionary<IBattleCharaProxy, (PartyRole Role, SeatKind Kind)> seats = new();
    private readonly Dictionary<PartyRole, (bool Status, bool Control)> afflictions = new();
    private readonly HashSet<uint> unruled = [];
    private readonly RecordingBattleChara localPlayer;
    private PartyRole? shownBy;

    public bool Recording { get; set; }
    public bool HasPending => pending.Count > 0;

    // Reuse the model's release and its real targets. Only this seat may attach its input sequence on replay.
    internal bool AcknowledgeRelease(uint global, PartyRole seat, uint issued, uint resolved, ushort input)
    {
        for (var i = pending.Count - 1; i >= 0; --i)
        {
            if (pending[i] is not EffectPacket { ShownBy: null, OwnerInput: 0 } effect ||
                effect.Sequence != global || effect.Actor != PacketActor.Seat(seat) ||
                effect.ActionId != issued && effect.ActionId != resolved) continue;
            pending[i] = effect with { ShownBy = seat, OwnerInput = input, IssuedAction = issued == effect.ActionId ? 0 : issued };
            return true;
        }
        return false;
    }

    private PacketRecorder()
    {
        realCharas = Natives.BattleCharas;
        realObjects = Natives.EventObjects;
        realMap = Natives.MapEffects;
        realDirector = Natives.Director;
        realHaters = Natives.HaterList;
        realZone = Natives.Zone;
        realGround = Natives.GroundVfx;
        localPlayer = new RecordingBattleChara(realCharas.LocalPlayer, this, 0);
    }

    public static PacketRecorder Install()
    {
        var recorder = new PacketRecorder();
        Natives.BattleCharas = new RecordingBattleCharas(recorder);
        Natives.EventObjects = new RecordingEventObjects(recorder);
        Natives.MapEffects = new RecordingMapEffects(recorder);
        Natives.Director = new RecordingDirector(recorder);
        Natives.HaterList = new RecordingHaterList(recorder);
        Natives.Zone = new RecordingZone(recorder);
        Natives.GroundVfx = new RecordingGround(recorder);
        return recorder;
    }

    public void Uninstall()
    {
        Natives.BattleCharas = realCharas;
        Natives.EventObjects = realObjects;
        Natives.MapEffects = realMap;
        Natives.Director = realDirector;
        Natives.HaterList = realHaters;
        Natives.Zone = realZone;
        Natives.GroundVfx = realGround;
    }

    private sealed class RecordingGround(PacketRecorder recorder) : IGroundVfx
    {
        // The cast packet already owns this tell on every client.
        public ICircleOmen? PlaceCircleOmen(string name, Vector3 worldPosition, float radius)
            => recorder.realGround.PlaceCircleOmen(name, worldPosition, radius);

        public IDisposable? Place(uint vfxRow, Vector3 worldPosition)
        {
            var local = recorder.realGround.Place(vfxRow, worldPosition);
            if (!recorder.Recording || !GroundPresentation.KnownField(vfxRow)) return local;
            // A missing effect on one client must not hide the confirmed placement on others.
            var id = ++recorder.nextField;
            recorder.Add(new GroundFieldPacket(id, vfxRow, worldPosition.X, worldPosition.Y, worldPosition.Z));
            if (local == null) DiagnosticLog.Warn($"[Multiplayer] Local field VFX {vfxRow} unavailable.");
            return new FieldLease(recorder, id, local);
        }
    }

    private sealed class FieldLease(PacketRecorder recorder, uint id, IDisposable? local) : IDisposable
    {
        private bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            recorder.Add(new GroundFieldPacket(id, 0));
            local?.Dispose();
        }
    }

    public List<GamePacket> Drain()
    {
        var packets = pending.ToList();
        pending.Clear();
        return packets;
    }

    // The first preparation is local on each client. A manual command during
    // that preparation must still produce the same ordered sign packets as a pull.
    internal bool ToggleSign(SimParty party, Sign sign, SimCharacter target, uint? placedBy)
    {
        if (target.Proxy is not { Exists: true } proxy || ActorOf(proxy.EntityId) == PacketActor.None) return false;
        var previous = Recording;
        try
        {
            Recording = true;
            return party.ToggleMark(sign, proxy, placedBy);
        }
        finally { Recording = previous; }
    }

    internal void RecordWaymarks(IReadOnlyList<Waymark> layout) =>
        pending.Add(new WaymarksPacket(RoomWaymark.Encode(layout)));

    // After every seating: which seat each doppel and the local player stand in, and who plays it.
    public void TagSeats(SimParty party, IReadOnlyDictionary<PartyRole, Guid>? claimed = null)
    {
        seats.Clear();
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            var member = party.Get(role);
            if (member?.Proxy is not { } proxy) continue;
            seats[proxy] = (role, member switch
            {
                SimPlayer => SeatKind.LocalPlayer,
                SimNetworkPuppet => SeatKind.Remote,
                // A delegated seat still has a remote player. Use role poses and owner-only statuses.
                SimPartyNpc when claimed?.ContainsKey(role) == true => SeatKind.Remote,
                _ => SeatKind.Bot,
            });
        }
    }

    // The PlayerStateFlags each remote seat's own client would get: the same rule SimPlayer applies
    // for the local player, from the statuses the host holds on that seat.
    public void RecordAfflictions(SimParty party)
    {
        foreach (var (proxy, seat) in seats)
        {
            if (seat.Kind != SeatKind.Remote || party.Get(seat.Role) is not { } member) continue;
            var now = (Status: false, Control: false);
            foreach (var status in member.ActiveStatuses)
            {
                if (Natives.Data.Status(status.StatusId) is not { } row) continue;
                now.Status |= row.LockMovement || row.LockActions;
                now.Control |= row.LockControl;
            }
            if (afflictions.GetValueOrDefault(seat.Role) == now) continue;
            afflictions[seat.Role] = now;
            Add(new AfflictionsPacket(PacketActor.Seat(seat.Role), now.Status, now.Control));
        }
    }

    private void Add(GamePacket packet)
    {
        if (!Recording) return;
        if (shownBy is { } seat) packet = packet with { ShownBy = seat };
        pending.Add(scene == null ? packet : scene.Track(packet));
    }

    // What `show` sends is the seat's own action, which its client showed already: tagged so that
    // client skips it, and kept off the host's own player.
    public void ShownBy(PartyRole seat, Action show)
    {
        var previous = shownBy;
        shownBy = seat;
        try { show(); }
        finally { shownBy = previous; }
    }

    private bool AlreadyShown(RecordingBattleChara proxy) => shownBy != null && ReferenceEquals(proxy, localPlayer);

    // ── Addressing ───────────────────────────────────────────────────────────

    private enum SeatKind { Bot, Remote, LocalPlayer }

    private const uint SetTetherCategory = 0x23;

    private bool TryAddress(IBattleCharaProxy proxy, Delivery delivery, out uint actor, out bool ownerOnly)
    {
        actor = PacketActor.None;
        ownerOnly = false;
        if (!Recording) return false;
        if (seats.TryGetValue(proxy, out var seat))
        {
            switch (seat.Kind)
            {
                case SeatKind.Bot when delivery != Delivery.ZoneIn:
                    actor = PacketActor.Seat(seat.Role);
                    return true;
                case SeatKind.Remote when delivery is Delivery.Everyone or Delivery.SeatOwner or Delivery.EachOwnPlayer:
                    actor = PacketActor.Seat(seat.Role);
                    ownerOnly = delivery != Delivery.Everyone;
                    return true;
                case SeatKind.LocalPlayer when delivery == Delivery.Everyone:
                    actor = PacketActor.Seat(seat.Role);
                    return true;
                case SeatKind.LocalPlayer when delivery == Delivery.EachOwnPlayer:
                    actor = PacketActor.Self;
                    return true;
                default:
                    return false;
            }
        }
        var entityId = proxy.EntityId;
        if (!spawned.Contains(entityId)) return false;
        actor = entityId;
        return true;
    }

    internal uint ActorOf(uint entityId)
    {
        if (entityId is 0 or NoTarget) return PacketActor.None;
        if (spawned.Contains(entityId)) return entityId;
        foreach (var (proxy, seat) in seats)
            if (proxy.EntityId == entityId) return PacketActor.Seat(seat.Role);
        return PacketActor.None;
    }

    private uint ActorOf(GameObjectId? id) => id is { } objectId ? ActorOf(objectId.ObjectId) : PacketActor.None;

    // The server's status list keeps naming an applier that has since despawned.
    private uint SourceOf(uint entityId)
    {
        var actor = ActorOf(entityId);
        return actor == PacketActor.None && gone.Contains(entityId) ? entityId : actor;
    }

    // An unknown entity goes out as no target rather than as an id that means nothing elsewhere.
    private (uint[] Args, int Index, uint Actor) WithEntityArg(uint[] args, int index)
    {
        if (index < 0 || args[index] == NoTarget) return (args, -1, PacketActor.None);
        var actor = ActorOf(args[index]);
        args[index] = actor == PacketActor.None ? NoTarget : 0;
        return (args, actor == PacketActor.None ? -1 : index, actor);
    }

    // ── Recording ────────────────────────────────────────────────────────────

    // A call to an actor the host's own client doesn't have yet does nothing there; peers get
    // only what that client got.
    private void Record(IBattleCharaProxy proxy, Delivery delivery, Func<uint, bool, GamePacket> packet)
    {
        if (!proxy.Exists || !TryAddress(proxy, delivery, out var actor, out var ownerOnly)) return;
        Add(packet(actor, ownerOnly));
    }

    // No peer would take a category without a rule.
    private ControlRule? Rule(IReadOnlyDictionary<uint, ControlRule> rules, uint category, string what)
    {
        if (rules.TryGetValue(category, out var rule)) return rule;
        if (Recording && unruled.Add(category))
            DiagnosticLog.Warn($"[Multiplayer] Host: {what} category 0x{category:X} has no PacketRules entry -- peers won't see it.");
        return null;
    }

    private void RecordControl(IBattleCharaProxy proxy, uint category, uint[] args)
    {
        if (Rule(PacketRules.Controls, category, "ActorControl") is not { } rule) return;
        if (!proxy.Exists || !TryAddress(proxy, rule.Delivery, out var actor, out var ownerOnly)) return;
        if (category == SetTetherCategory) SimAssets.WarnIfUnknown(SimAssetKind.Tether, args[1], "tether");
        var (sent, index, argActor) = WithEntityArg(args, rule.ActorArg);
        Add(new ControlPacket(actor, category, sent, index, argActor, ownerOnly)
        {
            RequiresModel = category is 0x197 or 0x24 && PacketActor.IsSpawned(actor) && proxy.IsModelReady
        });
    }

    private void RecordControlTarget(IBattleCharaProxy proxy, uint category, GameObjectId target, uint[] args)
    {
        if (Rule(PacketRules.TargetControls, category, "ActorControlTarget") is not { } rule) return;
        if (!proxy.Exists || !TryAddress(proxy, rule.Delivery, out var actor, out var ownerOnly)) return;
        if (ownerOnly) return;
        var (sent, index, argActor) = WithEntityArg(args, rule.ActorArg);
        Add(new ControlTargetPacket(actor, category, ActorOf(target), sent, index, argActor));
    }

    private void RecordCast(IBattleCharaProxy proxy, ActorCastData cast)
        => Record(proxy, Delivery.Everyone, (actor, _) =>
        {
            SimAssets.WarnIfUnplayable(cast.ActionId, "cast");
            return new CastPacket(actor, cast.ActionId, cast.ActionType, cast.CastTime, cast.OmenDelay,
                cast.Interruptible, cast.Rotation, cast.Position.X, cast.Position.Y, cast.Position.Z, ActorOf(cast.Target), ActorOf(cast.Ballista))
                { RequiresModel = PacketActor.IsSpawned(actor) && proxy.IsModelReady, CastRevision = cast.CastRevision };
        });

    // SourceSequence is local. The host can subsequently associate a verified peer release with its request.
    private void RecordEffect(IBattleCharaProxy proxy, uint sequence, ActionEffectData effect)
        => Record(proxy, Delivery.Everyone, (actor, _) =>
        {
            SimAssets.WarnIfUnplayable(effect.ActionId, "effect");
            return new EffectPacket(actor, sequence, effect.ActionId, effect.ActionType, effect.AnimationLock,
                effect.SpellId, effect.AnimationVariation, effect.Flags, effect.Rotation, effect.Position.X, effect.Position.Y, effect.Position.Z,
                ActorOf(effect.AnimationTarget),
                effect.Targets?.Select(t => new EffectTargetPacket(ActorOf(t.Id), t.Effects?.ToList())).ToList(),
                ActorOf(effect.Ballista)) { RequiresModel = PacketActor.IsSpawned(actor) && proxy.IsModelReady };
        });

    private void RecordStatusList(IBattleCharaProxy proxy, IReadOnlyList<StatusSlot> statuses, uint health, uint mana, byte shield,
        CombatVitalWrite? write = null)
        => Record(proxy, Delivery.Everyone, (actor, _) =>
        {
            var packet = StatusPacket(actor, statuses, health, proxy.MaxHealth, mana, shield);
            if (scene == null && write == null || !PacketActor.IsSeat(actor, out var recipient) ||
                Plugin.Game?.World.Party is not { } party || party.Get(recipient) is not { } member ||
                !ReferenceEquals(member.Proxy, proxy))
                return packet;
            if (scene != null)
                packet = packet with { SeatLife = member.LifeRevision, TimerHoldSlot = member.TimerHoldSlot };
            if (write == null || !PacketActor.IsSeat(ActorOf(write.SourceEntityId), out var sourceRole) ||
                party.Get(sourceRole) is not { } source) return packet;
            return packet with
            {
                Vital = new(write.MutationId, write.Identity.LeaseId, PacketActor.Seat(sourceRole),
                    source.LifeRevision, member.LifeRevision, write.StatusId, write.BaselineMaximum,
                    write.ExpectedMaximum, write.ConfirmedGlobalSequence, write.Retirement, write.Release)
            };
        });

    // A despawn always goes out: a peer's copy of an actor the host dropped before it arrived
    // would otherwise stay.
    private void RecordDespawn(uint entityId)
    {
        if (!spawned.Remove(entityId)) return;
        gone.Add(entityId);
        Add(new DespawnPacket(entityId));
    }

    private IBattleCharaProxy? SpawnNpc(EnemySpawnConfig config, Placement placement, out uint entityId)
    {
        if (realCharas.SpawnBattleNpcFromPacket(config, placement, out entityId) is not { } chara) return null;
        RecordSpawn(config, placement, entityId);
        return new RecordingBattleChara(chara, this, entityId, shareScale: config.IsHostile);
    }

    internal void RecordOpening(SimWorld world)
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>())
            if (enemy.IsActive && (enemy.IsOpeningTarget && world.HasStagedEnemy(enemy.BNpcBaseId) ||
                enemy.SpawnConfig.PetOwnership is { } pet && pet.OwnerEntityId == world.Party.Player?.EntityId))
                RecordSpawn(enemy.SpawnConfig, world.Coordinates.ToGlobal(enemy.SpawnConfig.Placement), enemy.ExpectedPacketEntityId);
    }

    private void RecordSpawn(EnemySpawnConfig config, Placement placement, uint entityId)
    {
        if (Recording && spawned.Add(entityId))
        {
            SimAssets.WarnIfUnknown(SimAssetKind.BNpcBase, config.BNpcBaseId, "NPC spawn");
            SimAssets.WarnIfUnknown(SimAssetKind.ModelChara, config.ModelCharaId, "NPC spawn model");
            SimAssets.WarnIfUnknown(SimAssetKind.Layout, config.LayoutId, "NPC spawn layout");
            Add(new SpawnNpcPacket(entityId, config.BNpcBaseId, config.NameId, config.Level, config.Targetable, config.EnemyList,
                config.Visibility, config.ModelCharaId, config.InitialModeAttributeFlags, config.DisplayFlags, config.Engaged, config.LayoutId,
                config.IsHostile, placement.Position.X, placement.Position.Y, placement.Position.Z, placement.Rotation,
                config.ModelState, config.ModelScale, config.Appearance, config.Statuses?.ToList(),
                ActorOf(config.PetOwnership?.OwnerEntityId ?? 0), config.PetOwnership?.PetRowId ?? 0,
                config.MaxHealth, config.InitialHealth, config.ProtectWithParty, config.BattalionOverride));
        }
    }

    private IBattleCharaProxy? SpawnDoppel(PartyMemberPreset preset, byte level, Placement placement, out uint entityId)
        => realCharas.SpawnDoppel(preset, level, placement, out entityId) is { } chara ? new RecordingBattleChara(chara, this, entityId) : null;

    private IEventObjectProxy? SpawnObject(EventObjectSpawnConfig config, Placement placement)
    {
        if (realObjects.Spawn(config, placement) is not { } obj) return null;
        if (Recording)
        {
            SimAssets.WarnIfUnknown(SimAssetKind.EObj, config.EObjId, "event object spawn");
            SimAssets.WarnIfUnknown(SimAssetKind.Layout, config.LayoutId, "event object layout");
            SimAssets.WarnIfUnknown(SimAssetKind.EventId, (uint)config.EventId, "event object EventId");
            spawned.Add(obj.EntityId);
            Add(new SpawnObjPacket(obj.EntityId, config.EObjId, config.ObjectIndex, config.TargetableStatus, config.Hidden, config.EntityId,
                config.LayoutId, (uint)config.EventId, ActorOf(config.OwnerId), config.GimmickId, config.Radius, config.FateId, config.EventState,
                config.Arg2, config.TimelineState, placement.Position.X, placement.Position.Y, placement.Position.Z, placement.Rotation));
        }
        return new RecordingEventObject(obj, this);
    }

    private void RecordObjectControl(IEventObjectProxy obj, uint category, uint[] args)
    {
        var entityId = obj.EntityId;
        if (!Recording || !spawned.Contains(entityId) || Rule(PacketRules.Controls, category, "ActorControl") is not { } rule) return;
        var (sent, index, argActor) = WithEntityArg(args, rule.ActorArg);
        Add(new ControlPacket(entityId, category, sent, index, argActor));
    }

    private void RecordWorld(GamePacket packet) => Add(packet);

    private void RecordHaters(IReadOnlyList<Hater> haters)
    {
        var sent = new List<HaterPacket>();
        foreach (var hater in haters)
            if (ActorOf(hater.EntityId) is var actor and not PacketActor.None)
                sent.Add(new HaterPacket(actor, hater.Enmity));
        Add(new HatersPacket(sent));
    }

    // ── The recording natives ────────────────────────────────────────────────

    private sealed class RecordingBattleCharas(PacketRecorder recorder) : IBattleCharas, ICombatPetRegistry, ICombatPetCommandContext
    {
        public ICombatPetRetirement? PetRetirement => recorder.realCharas.PetRetirement;
        public bool TryRetirePendingPet(CombatPetRetirementRequest request)
        {
            if (!recorder.realCharas.TryRetirePendingPet(request)) return false;
            // The native owner has taken the pending slot. There will be no proxy Despawn call.
            recorder.RecordDespawn(request.EntityId);
            return true;
        }
        public IReadOnlyList<CombatPetIdentity>? ReadOwnedPets(uint ownerEntityId) => (recorder.realCharas as ICombatPetRegistry)?.ReadOwnedPets(ownerEntityId);
        public CombatPetCommandContext ReadPetCommandContext(uint ownerEntityId) => (recorder.realCharas as ICombatPetCommandContext)?.ReadPetCommandContext(ownerEntityId)
            ?? new(ownerEntityId, null, false, null, null, null, null, "Pet observation unavailable.");

        public IBattleCharaProxy LocalPlayer => recorder.localPlayer;
        public PartyAppearance? ReadPartyAppearance() => recorder.realCharas.ReadPartyAppearance();
        public void UpdateDoppelVoice(int slot, uint entityId, bool mute, ref ushort? original)
            => recorder.realCharas.UpdateDoppelVoice(slot, entityId, mute, ref original);

        public IBattleCharaProxy? SpawnBattleNpcFromPacket(EnemySpawnConfig config, Placement placement, out uint entityId)
            => recorder.SpawnNpc(config, placement, out entityId);

        public IBattleCharaProxy? SpawnDoppel(PartyMemberPreset preset, byte level, Placement placement, out uint entityId)
            => recorder.SpawnDoppel(preset, level, placement, out entityId);

        public bool IsInCharacterManager(uint entityId) => recorder.realCharas.IsInCharacterManager(entityId);

        public void ReleaseSlot(int slot) => recorder.realCharas.ReleaseSlot(slot);
    }

    // spawnedEntityId: the spawn packet's, for a despawn before the actor arrived; 0 for the local
    // player.
    private sealed class RecordingBattleChara(IBattleCharaProxy inner, PacketRecorder recorder, uint spawnedEntityId,
        bool shareScale = false) : IBattleCharaProxy, IRoomEffectOwner, IActorModelScale, ICombatVitalState
    {
        public bool TryWriteVitalState(CombatVitalWrite write, IReadOnlyList<StatusSlot> statuses, uint mana, byte shield, out string reason)
        {
            reason = "Native vital state is unavailable";
            if (inner is not ICombatVitalState vital || !vital.TryWriteVitalState(write, statuses, mana, shield, out reason)) return false;
            recorder.RecordStatusList(this, statuses, write.Health, mana, shield, write);
            return true;
        }

        public float ModelScale => (inner as IActorModelScale)?.ModelScale ?? 1f;
        public bool TrySetModelScale(float scale)
        {
            if ((inner as IActorModelScale)?.TrySetModelScale(scale) != true) return false;
            if (shareScale)
                recorder.Record(this, Delivery.Movement, (actor, _) => new ModelScalePacket(actor, scale) { RequiresModel = true });
            return true;
        }
        public IBattleCharaProxy Inner => inner;
        public bool ConfigurePracticeMaxHealth(uint maximum) => inner.ConfigurePracticeMaxHealth(maximum);
        public bool TrySetEdenPlayerMaxHealth(uint entity, uint expected, uint maximum) => inner.TrySetEdenPlayerMaxHealth(entity, expected, maximum);
        public bool TrySetDragonsongPlayerMaxHealth(uint entity, uint expected, uint maximum) => inner.TrySetDragonsongPlayerMaxHealth(entity, expected, maximum);
        public bool Exists => inner.Exists;
        public int Slot => inner.Slot;
        public uint EntityId => inner.EntityId;
        public GameObjectId GameObjectId => inner.GameObjectId;
        public string Name => inner.Name;
        public byte ClassJob => inner.ClassJob;
        public byte Level => inner.Level;
        public Vector3 Position => inner.Position;
        public float Rotation => inner.Rotation;
        public float HitboxRadius => inner.HitboxRadius;
        public bool HasDrawObject => inner.HasDrawObject;
        public bool IsDrawObjectVisible => inner.IsDrawObjectVisible;
        public bool IsModelReady => inner.IsModelReady;
        public byte ModelState => inner.ModelState;
        public bool IsCasting => inner.IsCasting;
        public uint CastActionId => inner.CastActionId;
        public float CurrentCastTime => inner.CurrentCastTime;
        public float TotalCastTime => inner.TotalCastTime;
        public uint Health => inner.Health;
        public uint MaxHealth => inner.MaxHealth;
        public uint Mana => inner.Mana;
        public uint MaxMana => inner.MaxMana;
        public byte TargetableStatus => inner.TargetableStatus;
        public ushort GetTetherId(byte slot) => inner.GetTetherId(slot);
        public string DescribeDrawState() => inner.DescribeDrawState();
        public string DescribeActionTimeline() => inner.DescribeActionTimeline();
        public string DescribeTimelineSlotIds() => inner.DescribeTimelineSlotIds();
        public string DescribeModelSlots() => inner.DescribeModelSlots();

        public void SetPos(Vector3 position, float rotation)
        {
            recorder.Record(this, Delivery.Movement, (actor, _) => new SetPosPacket(actor, position.X, position.Y, position.Z, rotation));
            inner.SetPos(position, rotation);
        }

        public void Move(Vector3 position, float rotation, ActorMoveFlags flags, float speed)
        {
            recorder.Record(this, Delivery.Movement, (actor, _) => new MovePacket(actor, position.X, position.Y, position.Z, rotation, flags, speed)
                { RequiresModel = PacketActor.IsSpawned(actor) && IsModelReady });
            inner.Move(position, rotation, flags, speed);
        }

        public void NpcKnockback(Vector3 position, float rotation, float durationSeconds)
        {
            recorder.Record(this, Delivery.Movement, (actor, _) => new NpcKnockbackPacket(actor, position.X, position.Y, position.Z, rotation, durationSeconds)
                { RequiresModel = PacketActor.IsSpawned(actor) && IsModelReady });
            inner.NpcKnockback(position, rotation, durationSeconds);
        }

        public void ReceiveActorCast(ActorCastData cast)
        {
            recorder.RecordCast(this, cast);
            if (!recorder.AlreadyShown(this)) inner.ReceiveActorCast(cast);
        }

        public uint ReceiveActionEffect(ActionEffectData effect)
        {
            var sequence = recorder.AlreadyShown(this) ? 0 : inner.ReceiveActionEffect(effect);
            recorder.RecordEffect(this, sequence, effect);
            return sequence;
        }

        public void ShowDirectDamage(IBattleCharaProxy target, uint action, uint amount, byte flags)
        {
            if (ReferenceEquals(this, recorder.localPlayer))
            {
                if (!recorder.AlreadyShown(this)) inner.ShowDirectDamage(target, action, amount, flags);
                return;
            }
            if (recorder.seats.TryGetValue(this, out var seat) && seat.Kind == SeatKind.Remote &&
                recorder.ActorOf(target.EntityId) is var id && id != PacketActor.None)
                recorder.Add(new DirectDamageTextPacket(PacketActor.Seat(seat.Role), id, action, amount, flags));
        }

        public void ReceiveEffectResult(uint globalSequence, byte targetIndex, uint health)
        {
            recorder.Record(this, Delivery.Everyone, (actor, _) => new EffectResultPacket(actor, globalSequence, targetIndex, health, inner.MaxHealth));
            inner.ReceiveEffectResult(globalSequence, targetIndex, health);
        }

        public void ActorControl(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0, uint arg7 = 0, uint arg8 = 0)
        {
            recorder.RecordControl(this, category, [arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8]);
            if (!recorder.AlreadyShown(this)) inner.ActorControl(category, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8);
        }

        public void ActorControlTarget(uint category, GameObjectId target, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0)
        {
            recorder.RecordControlTarget(this, category, target, [arg1, arg2, arg3, arg4]);
            inner.ActorControlTarget(category, target, arg1, arg2, arg3, arg4);
        }

        public void ForcedFollow(uint? targetEntityId) => inner.ForcedFollow(targetEntityId);

        public void StopForcedMove() => inner.StopForcedMove();

        public void ReceiveStatusList(IReadOnlyList<StatusSlot> statuses, uint health, uint mana, byte shield)
        {
            recorder.RecordStatusList(this, statuses, health, mana, shield);
            inner.ReceiveStatusList(statuses, health, mana, shield);
        }

        public void Despawn()
        {
            recorder.RecordDespawn(spawnedEntityId != 0 ? spawnedEntityId : inner.EntityId);
            inner.Despawn();
        }
    }

    private sealed class RecordingEventObjects(PacketRecorder recorder) : IEventObjects
    {
        public IEventObjectProxy? Spawn(EventObjectSpawnConfig config, Placement placement) => recorder.SpawnObject(config, placement);
    }

    private sealed class RecordingEventObject(IEventObjectProxy inner, PacketRecorder recorder) : IEventObjectProxy
    {
        public int Slot => inner.Slot;
        public uint EntityId => inner.EntityId;
        public Vector3 Position => inner.Position;
        public float Rotation => inner.Rotation;

        public void ActorControl(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0, uint arg7 = 0, uint arg8 = 0)
        {
            recorder.RecordObjectControl(inner, category, [arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8]);
            inner.ActorControl(category, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8);
        }

        public void Despawn()
        {
            recorder.RecordDespawn(inner.EntityId);
            inner.Despawn();
        }
    }

    // Only what the client took: a call refused while the zone streams in is retried, and goes out
    // when it lands.
    private sealed class RecordingMapEffects(PacketRecorder recorder) : IMapEffects
    {
        public bool Loaded
        {
            get => recorder.realMap.Loaded;
            set => recorder.realMap.Loaded = value;
        }

        public bool Apply(uint packetFlags, byte index)
        {
            if (!recorder.realMap.Apply(packetFlags, index)) return false;
            if (recorder.scene?.Arena is { } resting && index < resting.Length)
                resting[index] = (ushort)packetFlags;
            recorder.RecordWorld(new MapEffectPacket(packetFlags, index));
            return true;
        }

        public bool ApplySnapshot(ReadOnlySpan<ushort> states, bool zoneIn)
        {
            if (!recorder.realMap.ApplySnapshot(states, zoneIn)) return false;
            if (recorder.scene is { } scene && states.Length <= NetGuard.MaxMapEffectSlots)
            {
                scene.Arena = new ushort[NetGuard.MaxMapEffectSlots];
                states.CopyTo(scene.Arena);
            }
            recorder.RecordWorld(new MapEffectSnapshotPacket(states.ToArray(), zoneIn));
            return true;
        }

        public void LogAllSlots(string label) => recorder.realMap.LogAllSlots(label);

        public void Dispose() => recorder.realMap.Dispose();
    }

    private sealed class RecordingDirector(PacketRecorder recorder) : IInstanceContentDirector, IEncounterPresentationRecorder
    {
        public bool ProcessDirectorUpdate(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0)
        {
            // A captured battle-talk ID can belong to no actor in this pull.
            // Use the director's unbound speaker on both clients in that case.
            var wireSpeaker = arg4;
            if (recorder.Recording && category == 0x80000027 && arg4 is not (0 or NoTarget))
            {
                wireSpeaker = recorder.ActorOf(arg4);
                if (wireSpeaker == PacketActor.None) arg4 = wireSpeaker = NoTarget;
            }
            if (!recorder.realDirector.ProcessDirectorUpdate(category, arg1, arg2, arg3, arg4, arg5, arg6)) return false;
            recorder.RecordWorld(new DirectorUpdatePacket(category, arg1, arg2, arg3, wireSpeaker, arg5, arg6));
            return true;
        }

        public void SetDirectorData(byte sequence, byte unknown, byte[] unionData)
        {
            recorder.realDirector.SetDirectorData(sequence, unknown, unionData);
            recorder.RecordWorld(new DirectorDataPacket(sequence, unknown, unionData.ToArray()));
        }

        private void Speech(SpeechPacket cue)
        {
            if (!recorder.Recording) return;
            if (SimAssets.AllowsSpeech(cue)) recorder.RecordWorld(cue);
            else DiagnosticLog.Warn($"[Multiplayer] Unregistered {cue.Kind} row={cue.Row} name={cue.Name} speaker={cue.Actor:X}.");
        }

        public void RecordVoice(uint speaker, uint row) =>
            Speech(new(SpeechKind.Voice, recorder.ActorOf(speaker), row));

        public bool ProcessNpcYell(uint entityId, uint npcYellId, uint nameId = 0)
        {
            if (!recorder.realDirector.ProcessNpcYell(entityId, npcYellId, nameId)) return false;
            Speech(new(SpeechKind.Yell, recorder.ActorOf(entityId), npcYellId, nameId));
            return true;
        }

        public bool OpenYellBalloon(uint entityId, uint npcYellId)
        {
            if (!recorder.realDirector.OpenYellBalloon(entityId, npcYellId)) return false;
            Speech(new(SpeechKind.Balloon, recorder.ActorOf(entityId), npcYellId));
            return true;
        }

        public bool ShowBattleTalk(uint textRow, uint nameRow, bool residentName, float duration, byte style)
        {
            if (!recorder.realDirector.ShowBattleTalk(textRow, nameRow, residentName, duration, style)) return false;
            Speech(new(SpeechKind.BattleTalk, PacketActor.None, textRow, nameRow, residentName, duration, style));
            return true;
        }

        public void LinkedTimelines(uint requiredModel, float start, float latestStart, Action submit, bool requireAllModels)
        {
            var first = recorder.pending.Count;
            submit();
            if (!recorder.Recording || recorder.pending.Count == first) return;
            // Only coalesce an explicit, uninterrupted set of ordinary timeline
            // controls. A different operation keeps its original stream order.
            var tracks = new List<TimelineTrack>();
            for (var i = first; i < recorder.pending.Count; i++)
            {
                if (recorder.pending[i] is not ControlPacket { Category: 0x197, Args.Length: 8, ShownBy: null,
                    OwnerOnly: false, ArgIndex: -1 } p || p.Args[0] is 0 or > ushort.MaxValue ||
                    !PacketActor.IsSpawned(p.Actor) || p.Args.Skip(1).Any(arg => arg != 0) ||
                    !SimAssets.IsKnown(SimAssetKind.Timeline, p.Args[0])) return;
                tracks.Add(new(p.Actor, (ushort)p.Args[0]));
            }
            var required = recorder.ActorOf(requiredModel);
            if (tracks.Count is < 2 or > 8 || !tracks.Any(t => t.Actor == required)) return;
            recorder.pending.RemoveRange(first, tracks.Count);
            recorder.RecordWorld(new LinkedTimelinesPacket(required, start, latestStart, tracks, requireAllModels));
        }

        public void Commence()
        {
            recorder.realDirector.Commence();
            recorder.RecordWorld(new CommencePacket());
        }
    }

    private sealed class RecordingHaterList(PacketRecorder recorder) : IHaterList
    {
        public void Receive(IReadOnlyList<Hater> haters)
        {
            recorder.realHaters.Receive(haters);
            recorder.RecordHaters(haters);
        }
    }

    private sealed class RecordingZone(PacketRecorder recorder) : IZoneControl
    {
        private IZoneControl Real => recorder.realZone;

        public bool IsInInn() => Real.IsInInn();
        public string? StartBlockedReason(out string? settling) => Real.StartBlockedReason(out settling);
        public void EndSpeedBuffs() => Real.EndSpeedBuffs();
        public bool IsActive => Real.IsActive;
        public bool IsReady(uint territoryId) => Real.IsReady(territoryId);
        public bool IsReadyForEntry(uint territoryId, bool needsMapEffects) => Real.IsReadyForEntry(territoryId, needsMapEffects);
        public void TickGuard() => Real.TickGuard();
        public bool Enter(uint territoryId, Vector3 playerSpawn, bool dutySync = true) => Real.Enter(territoryId, playerSpawn, dutySync);
        public void InitializeArenaView(Vector3 worldCenter) => Real.InitializeArenaView(worldCenter);
        public void Revert() => Real.Revert();

        public void ApplyWeather(byte weatherId)
        {
            Real.ApplyWeather(weatherId);
            recorder.RecordWorld(new WeatherPacket(weatherId, 0f, AfterLoad: true));
        }

        public void SetWeather(byte weatherId, float transition = 0.5f)
        {
            Real.SetWeather(weatherId, transition);
            recorder.RecordWorld(new WeatherPacket(weatherId, transition, AfterLoad: false));
        }

        public void TickWeather() => Real.TickWeather();

        public bool InjectIncomingPacket(uint sourceEntityId, ushort opcode, ReadOnlySpan<byte> body, string what)
            => Real.InjectIncomingPacket(sourceEntityId, opcode, body, what);

        public void HoldSendFirewall(bool hold) => Real.HoldSendFirewall(hold);
        public uint MaxActionEffectCounter => Real.MaxActionEffectCounter;
        public void Dispose() => Real.Dispose();
    }
}
