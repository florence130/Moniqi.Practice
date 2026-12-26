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
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Multiplayer;

// What this client's own sim may still send to an actor's native on a peer.
internal enum PeerSeat
{
    // A mirror of an actor the host spawned: only the host's packets reach it.
    Silent,
    // A seat the host's bot plays: this client spawns and despawns it, and gives it the ZoneIn
    // each client makes for a spawn it sees; the rest is the host's.
    Bot,
    // Another player's seat: a bot's, plus the steering from that player's poses (RemoteMotion).
    Remote,
    // Our own player: its movement, falls and the client's own presses are ours; its state (HP,
    // life, statuses, and the casts and actions the run plays on it) is the host's.
    LocalPlayer,
}

// Peer: the host's sim is the server for what the run shows. What this client's own sim sends
// there is dropped, and PacketReplay applies the host's packets to the real natives instead. The
// zone stay, our player's movement and presses, and the zone-in before the first run still go out.
// Installed for the multiplayer stay.
internal sealed class PeerNatives
{
    public IBattleCharas RealCharas { get; }
    public IEventObjects RealObjects { get; }
    public IMapEffects RealMap { get; }
    public IInstanceContentDirector RealDirector { get; }
    public IHaterList RealHaters { get; }
    public IZoneControl RealZone { get; }
    public IPlayerConditions RealConditions { get; }

    public PeerProxy LocalPlayer { get; }

    // From the first run on the arena (map effects, director, weather, enemy list) is the host's;
    // the zone-in and its first phase are each client's own.
    public bool HostOwnsArena { get; set; }

    // Only while this client's own combat seat model is alive. Local settlement then reaches
    // this client's mirrors and presentation; every other peer write remains host-owned.
    public bool LocalOwnsCombat { get; set; }
    internal bool LocalCombatReserved { get; set; }
    internal OwnedWorldCombatTransport? Combat { get; set; }
    internal EventScheduler? StatusClock { get; set; }

    private (IBattleCharaProxy Chara, uint EntityId)? adoptingCharacter;
    private IEventObjectProxy? adoptingObject;

    private PeerNatives()
    {
        RealCharas = Natives.BattleCharas;
        RealObjects = Natives.EventObjects;
        RealMap = Natives.MapEffects;
        RealDirector = Natives.Director;
        RealHaters = Natives.HaterList;
        RealZone = Natives.Zone;
        RealConditions = Natives.PlayerConditions;
        LocalPlayer = new LocalPeerProxy(RealCharas.LocalPlayer, this);
    }

    public static PeerNatives Install()
    {
        var natives = new PeerNatives();
        Natives.BattleCharas = new PeerBattleCharas(natives);
        Natives.EventObjects = new PeerEventObjects(natives);
        Natives.MapEffects = new PeerMapEffects(natives);
        Natives.Director = new PeerDirector(natives);
        Natives.HaterList = new PeerHaterList(natives);
        Natives.Zone = new PeerZone(natives);
        Natives.PlayerConditions = new PeerPlayerConditions(natives);
        return natives;
    }

    public void Uninstall()
    {
        Natives.BattleCharas = RealCharas;
        Natives.EventObjects = RealObjects;
        Natives.MapEffects = RealMap;
        Natives.Director = RealDirector;
        Natives.HaterList = RealHaters;
        Natives.Zone = RealZone;
        Natives.PlayerConditions = RealConditions;
    }

    // A mirror's spawn through the sim's own path, onto the actor the replay already spawned.
    public T Adopting<T>(IBattleCharaProxy chara, uint entityId, Func<T> spawn)
    {
        adoptingCharacter = (chara, entityId);
        try { return spawn(); }
        finally { adoptingCharacter = null; }
    }

    public T Adopting<T>(IEventObjectProxy obj, Func<T> spawn)
    {
        adoptingObject = obj;
        try { return spawn(); }
        finally { adoptingObject = null; }
    }

    // After every seating: which seats another player holds; the rest are the host's bots.
    public void TagSeats(SimParty party, IReadOnlySet<PartyRole> remoteSeats)
    {
        foreach (var role in Enum.GetValues<PartyRole>())
            if (party.Get(role)?.Proxy is PeerProxy proxy && proxy.Seat != PeerSeat.LocalPlayer)
                proxy.Seat = remoteSeats.Contains(role) ? PeerSeat.Remote : PeerSeat.Bot;
    }

    // Only the local entry recipe may place this temporary actor. The host's
    // original packet replaces it when the room starts. No peer simulation runs.
    internal static void StageOpening(SimWorld world, EnemySpawnConfig config)
    {
        if (Natives.BattleCharas is not PeerBattleCharas peer) { world.StageEnemy(config); return; }
        peer.Preview = config with { Engaged = false, Visibility = SpawnVisibility.Visible };
        try { world.StageEnemy(config); }
        finally { peer.Preview = null; }
    }

    private sealed class PeerBattleCharas(PeerNatives natives) : IBattleCharas, ICombatPetRegistry, ICombatPetCommandContext
    {
        internal EnemySpawnConfig? Preview;
        public ICombatPetRetirement? PetRetirement => natives.RealCharas.PetRetirement;
        public IReadOnlyList<CombatPetIdentity>? ReadOwnedPets(uint ownerEntityId) => (natives.RealCharas as ICombatPetRegistry)?.ReadOwnedPets(ownerEntityId);
        public CombatPetCommandContext ReadPetCommandContext(uint ownerEntityId) => (natives.RealCharas as ICombatPetCommandContext)?.ReadPetCommandContext(ownerEntityId)
            ?? new(ownerEntityId, null, false, null, null, null, null, "Pet observation unavailable.");

        public IBattleCharaProxy LocalPlayer => natives.LocalPlayer;
        public PartyAppearance? ReadPartyAppearance() => natives.RealCharas.ReadPartyAppearance();
        public void UpdateDoppelVoice(int slot, uint entityId, bool mute, ref ushort? original)
            => natives.RealCharas.UpdateDoppelVoice(slot, entityId, mute, ref original);

        // The host spawns encounter actors. A local job can also place its
        // own reviewed ground prop or summon through the normal lifecycle.
        public IBattleCharaProxy? SpawnBattleNpcFromPacket(EnemySpawnConfig config, Placement placement, out uint entityId)
        {
            if (Preview == config)
            {
                Preview = null;
                return natives.RealCharas.SpawnBattleNpcFromPacket(config, placement, out entityId);
            }
            if (natives.adoptingCharacter is { } adopted)
            {
                entityId = adopted.EntityId;
                return new PeerProxy(adopted.Chara, PeerSeat.Silent, natives);
            }
            if (natives.LocalOwnsCombat && LocalPlayer is { Exists: true, Level: 80 or 90 or 100 } player &&
                config.Level == player.Level && config.HasValidHealth &&
                (GroundPresentation.OwnedProp(config, player.ClassJob) ||
                 config.PetOwnership is { } pet && pet.OwnerEntityId == player.EntityId &&
                 config.BattalionOverride == null && !config.ProtectWithParty && (pet.PetRowId != 46 || config.Level == 100) &&
                 CombatJobModelBridge.MatchesSummon(pet.PetRowId, config.BNpcBaseId, config.ModelCharaId, config.NameId, player.ClassJob)))
                return natives.RealCharas.SpawnBattleNpcFromPacket(config, placement, out entityId);
            entityId = 0;
            DiagnosticLog.Warn($"[Multiplayer] Peer: refused unowned local spawn of BNpcBase {config.BNpcBaseId}.");
            return null;
        }

        public IBattleCharaProxy? SpawnDoppel(PartyMemberPreset preset, byte level, Placement placement, out uint entityId)
            => natives.RealCharas.SpawnDoppel(preset, level, placement, out entityId) is { } chara ? new PeerProxy(chara, PeerSeat.Bot, natives) : null;

        public bool IsInCharacterManager(uint entityId) => natives.RealCharas.IsInCharacterManager(entityId);

        public void ReleaseSlot(int slot) => natives.RealCharas.ReleaseSlot(slot);
    }

    // The spawn wall is the zone stay's, each client's own.
    private sealed class PeerEventObjects(PeerNatives natives) : IEventObjects
    {
        public IEventObjectProxy? Spawn(EventObjectSpawnConfig config, Placement placement)
            => natives.adoptingObject is { } adopted ? new SilentEventObject(adopted) : natives.RealObjects.Spawn(config, placement);
    }

    private sealed class SilentEventObject(IEventObjectProxy inner) : IEventObjectProxy
    {
        public int Slot => inner.Slot;
        public uint EntityId => inner.EntityId;
        public Vector3 Position => inner.Position;
        public float Rotation => inner.Rotation;
        public void ActorControl(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0, uint arg7 = 0, uint arg8 = 0) { }
        public void Despawn() { }
    }

    // Taken as applied, so the caller's retry doesn't keep it.
    private sealed class PeerMapEffects(PeerNatives natives) : IMapEffects
    {
        public bool Loaded
        {
            get => natives.RealMap.Loaded;
            set => natives.RealMap.Loaded = value;
        }

        public bool Apply(uint packetFlags, byte index) => natives.HostOwnsArena || natives.RealMap.Apply(packetFlags, index);

        public bool ApplySnapshot(ReadOnlySpan<ushort> states, bool zoneIn) => natives.HostOwnsArena || natives.RealMap.ApplySnapshot(states, zoneIn);

        public void LogAllSlots(string label) => natives.RealMap.LogAllSlots(label);

        public void Dispose() => natives.RealMap.Dispose();
    }

    private sealed class PeerDirector(PeerNatives natives) : IInstanceContentDirector
    {
        public bool ProcessDirectorUpdate(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0)
            => natives.HostOwnsArena || natives.RealDirector.ProcessDirectorUpdate(category, arg1, arg2, arg3, arg4, arg5, arg6);

        public void SetDirectorData(byte sequence, byte unknown, byte[] unionData)
        {
            if (!natives.HostOwnsArena) natives.RealDirector.SetDirectorData(sequence, unknown, unionData);
        }

        public bool ProcessNpcYell(uint entityId, uint npcYellId, uint nameId = 0)
            => natives.HostOwnsArena || natives.RealDirector.ProcessNpcYell(entityId, npcYellId, nameId);

        public bool OpenYellBalloon(uint entityId, uint npcYellId)
            => natives.HostOwnsArena || natives.RealDirector.OpenYellBalloon(entityId, npcYellId);

        public bool ShowBattleTalk(uint textRow, uint nameRow, bool residentName, float duration, byte style)
            => natives.HostOwnsArena || natives.RealDirector.ShowBattleTalk(textRow, nameRow, residentName, duration, style);

        public void Commence()
        {
            if (!natives.HostOwnsArena) natives.RealDirector.Commence();
        }
    }

    private sealed class PeerHaterList(PeerNatives natives) : IHaterList
    {
        public void Receive(IReadOnlyList<Hater> haters)
        {
            if (!natives.HostOwnsArena) natives.RealHaters.Receive(haters);
        }
    }

    private sealed class PeerZone(PeerNatives natives) : IZoneControl
    {
        private IZoneControl Real => natives.RealZone;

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
            if (!natives.HostOwnsArena) Real.ApplyWeather(weatherId);
        }

        public void SetWeather(byte weatherId, float transition = 0.5f)
        {
            if (!natives.HostOwnsArena) Real.SetWeather(weatherId, transition);
        }

        public void TickWeather() => Real.TickWeather();

        public bool InjectIncomingPacket(uint sourceEntityId, ushort opcode, ReadOnlySpan<byte> body, string what)
            => Real.InjectIncomingPacket(sourceEntityId, opcode, body, what);

        public void HoldSendFirewall(bool hold) => Real.HoldSendFirewall(hold);
        public uint MaxActionEffectCounter => Real.MaxActionEffectCounter;
        public void Dispose() => Real.Dispose();
    }

    // Our player's afflictions are the host's: it holds the statuses that cause them.
    private sealed class PeerPlayerConditions(PeerNatives natives) : IPlayerConditions
    {
        public bool StatusAffliction => natives.RealConditions.StatusAffliction;
        public bool ControlAffliction => natives.RealConditions.ControlAffliction;
        public void SetAfflictions(bool status, bool control) { }
        public void EndClientLoad() => natives.RealConditions.EndClientLoad();
    }
}

// Both room wrappers must preserve all read-only combat observations. The wrapped
// actor is still responsible for validating native identities and lifetimes.
internal interface IRoomCombatReadback : ICombatStatusReadback, ICombatShieldReadback, ICombatPetReadback, ICombatLifeReadback
{
    IBattleCharaProxy Inner { get; }
    IReadOnlyList<CombatStatusReadback>? ICombatStatusReadback.ReadCombatStatuses() =>
        (Inner as ICombatStatusReadback)?.ReadCombatStatuses();
    byte? ICombatShieldReadback.ReadCombatShieldPercent() => (Inner as ICombatShieldReadback)?.ReadCombatShieldPercent();
    CombatPetIdentity? ICombatPetReadback.ReadPetIdentity() => (Inner as ICombatPetReadback)?.ReadPetIdentity();
    bool ICombatLifeReadback.TryReadCombatLife(out CombatNativeLifeReadback state)
    {
        if (Inner is ICombatLifeReadback reader) return reader.TryReadCombatLife(out state);
        state = null!;
        return false;
    }
}

internal interface IRoomEffectOwner : IRoomCombatReadback, ICombatEffectOwnership
{
    bool CanAcquireEffect => true;
    private ICombatEffectOwnership Effects => Inner as ICombatEffectOwnership ??
        throw new InvalidOperationException("Native effect ownership is unavailable");
    bool ICombatEffectOwnership.AcquireEffectOwnership(CombatEffectLeaseIdentity identity, uint sequence, out string reason)
    {
        reason = "Only the active local combat owner may acquire a native effect.";
        return CanAcquireEffect && Effects.AcquireEffectOwnership(identity, sequence, out reason);
    }
    bool ICombatEffectOwnership.AcquirePendingInputOwnership(CombatEffectLeaseIdentity identity, ushort sequence, out string reason)
    {
        reason = "Only the active local combat owner may acquire a pending input.";
        return CanAcquireEffect && Effects.AcquirePendingInputOwnership(identity, sequence, out reason);
    }
    bool ICombatEffectOwnership.BeginEffectMutation(CombatEffectLeaseIdentity identity, out string reason) =>
        Effects.BeginEffectMutation(identity, out reason);
    bool ICombatEffectOwnership.EffectOwnershipCurrent(CombatEffectLeaseIdentity identity, out string reason) =>
        Effects.EffectOwnershipCurrent(identity, out reason);
    void ICombatEffectOwnership.FailEffectOwnership(CombatEffectLeaseIdentity identity, string reason) =>
        Effects.FailEffectOwnership(identity, reason);
    bool ICombatEffectOwnership.ReleaseEffectOwnership(CombatEffectLeaseIdentity identity, out string reason) =>
        Effects.ReleaseEffectOwnership(identity, out reason);
}

// The original lease remains releasable during retirement, after input has been disabled.
internal sealed class LocalPeerProxy(IBattleCharaProxy inner, PeerNatives owner)
    : PeerProxy(inner, PeerSeat.LocalPlayer, owner), IRoomEffectOwner
{
    bool IRoomEffectOwner.CanAcquireEffect => IsCurrentLocalCombatant;
}

// An actor's native as this client's own sim reaches it on a peer (see PeerSeat). Reads always go
// through: the sim reads what its client shows.
internal class PeerProxy(IBattleCharaProxy inner, PeerSeat seat, PeerNatives? owner = null) : IBattleCharaProxy, IActorModelScale, IRoomCombatReadback, IRoomSeatMirror
{
    private bool LocalOwnsCombat => owner?.LocalOwnsCombat == true;
    protected bool IsCurrentLocalCombatant => owner is { LocalOwnsCombat: true } && ReferenceEquals(owner.LocalPlayer, this) &&
        Seat == PeerSeat.LocalPlayer && Exists && owner.RealCharas.LocalPlayer.GameObjectId.Id == GameObjectId.Id;

    public float ModelScale => (inner as IActorModelScale)?.ModelScale ?? 1f;
    public bool TrySetModelScale(float scale) => (inner as IActorModelScale)?.TrySetModelScale(scale) == true;
    private const int StatusSlots = 60;
    private const uint GainEffectCategory = 0x14;
    private const uint LoseEffectCategory = 0x15;

    public IBattleCharaProxy Inner => inner;
    public PeerSeat Seat { get; set; } = seat;

    private bool Moves => Seat is PeerSeat.Remote or PeerSeat.LocalPlayer;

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
    public bool ConfigurePracticeMaxHealth(uint maximum) => inner.ConfigurePracticeMaxHealth(maximum);
    public bool TrySetEdenPlayerMaxHealth(uint entity, uint expected, uint maximum) => inner.TrySetEdenPlayerMaxHealth(entity, expected, maximum);
    public bool TrySetDragonsongPlayerMaxHealth(uint entity, uint expected, uint maximum) => inner.TrySetDragonsongPlayerMaxHealth(entity, expected, maximum);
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
        if (Moves) inner.SetPos(position, rotation);
    }

    public void Move(Vector3 position, float rotation, ActorMoveFlags flags, float speed)
    {
        if (Moves) inner.Move(position, rotation, flags, speed);
    }

    public void NpcKnockback(Vector3 position, float rotation, float durationSeconds) { }

    // Our player's own presses reach the client without coming through here.
    public void ReceiveActorCast(ActorCastData cast) { }

    public void ShowDirectDamage(IBattleCharaProxy target, uint action, uint amount, byte flags)
    {
        if (Seat == PeerSeat.LocalPlayer && LocalOwnsCombat) inner.ShowDirectDamage(target, action, amount, flags);
    }
    public uint ReceiveActionEffect(ActionEffectData effect)
        => Seat == PeerSeat.LocalPlayer && LocalOwnsCombat ? inner.ReceiveActionEffect(effect) : 0;

    public void ReceiveEffectResult(uint globalSequence, byte targetIndex, uint health)
    {
        if (LocalOwnsCombat) inner.ReceiveEffectResult(globalSequence, targetIndex, health);
    }

    public void ActorControl(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0, uint arg7 = 0, uint arg8 = 0)
    {
        var passes = PacketRules.Controls.TryGetValue(category, out var rule) && Seat switch
        {
            PeerSeat.Bot or PeerSeat.Remote => rule.Delivery == Delivery.ZoneIn,
            // A status reported to the host is the host's to show (see WriteStatuses), and to announce.
            PeerSeat.LocalPlayer => rule.OwnPlayer
                                    && !(category is GainEffectCategory or LoseEffectCategory && HostReport.IsReported((ushort)arg1)),
            _ => false,
        };
        if (passes) inner.ActorControl(category, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8);
    }

    public void ActorControlTarget(uint category, GameObjectId target, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0) { }

    public void ForcedFollow(uint? targetEntityId)
    {
        if (Seat == PeerSeat.LocalPlayer) inner.ForcedFollow(targetEntityId);
    }

    public void StopForcedMove()
    {
        if (Seat == PeerSeat.LocalPlayer) inner.StopForcedMove();
    }

    public void Despawn()
    {
        if (Seat != PeerSeat.Silent) inner.Despawn();
    }

    // ── Our player's status list ─────────────────────────────────────────────

    private StatusSlot[] hostStatuses = new StatusSlot[StatusSlots];
    private StatusSlot[] ownStatuses = new StatusSlot[StatusSlots];
    private double hostStatusesAt, ownStatusesAt;
    private double StatusNow => owner?.StatusClock?.CombatElapsed ?? 0;
    private byte? timerHoldSlot;
    private double heldBeforeHostSample;
    private double HeldSinceSample(double now) => timerHoldSlot is { } index
        ? Math.Clamp(now - hostStatusesAt, 0, hostStatuses[index].RemainingTime) : 0;
    private double LocalStatusTime(double now) => now - heldBeforeHostSample - HeldSinceSample(now);

    private void StoreHostStatuses(StatusSlot[] statuses, byte? holdSlot)
    {
        var now = StatusNow;
        heldBeforeHostSample += HeldSinceSample(now);
        hostStatusesAt = now;
        hostStatuses = statuses;
        timerHoldSlot = holdSlot;
    }

    private readonly HashSet<ushort> localGrants = [];
    private byte hostShield;
    private byte exactShieldDisplay;
    private bool UsesShieldLedger => LocalOwnsCombat && owner?.Combat != null;

    // The native player proxy spans the stay. Grants from a previous job or
    // pull must stop masking host statuses once that pull's leases have retired.
    internal void ResetPullStatuses()
    {
        Array.Clear(hostStatuses);
        Array.Clear(ownStatuses);
        hostStatusesAt = ownStatusesAt = heldBeforeHostSample = 0;
        timerHoldSlot = null;
        localGrants.Clear();
        hostShield = exactShieldDisplay = 0;
    }

    // From our own sim: only what our presses put on us, since every status the run puts on us
    // is on the host's copy of the seat.
    public void ReceiveStatusList(IReadOnlyList<StatusSlot> statuses, uint health, uint mana, byte shield)
    {
        // End-of-pull lobby state closes input before the deferred game reset.
        // A field also owns grants on OTHER party members. Let the old model
        // withdraw just those grants without overwriting their final vitals.
        if (!LocalOwnsCombat && localGrants.Count != 0 && owner != null)
        {
            var source = owner.LocalPlayer.EntityId;
            for (var i = 0; i < ownStatuses.Length; i++)
            {
                var slot = ownStatuses[i];
                if (slot.StatusId == 0) continue;
                if (slot.SourceEntityId != source || !localGrants.Contains(slot.StatusId) ||
                    !statuses.Any(s => s.StatusId == slot.StatusId && s.SourceEntityId == source))
                    ownStatuses[i] = default;
            }
            WriteStatuses(inner.Health, inner.Mana, (inner as ICombatShieldReadback)?.ReadCombatShieldPercent() ?? hostShield);
            return;
        }
        if (Seat == PeerSeat.LocalPlayer || UsesShieldLedger)
        {
            ownStatuses = Fill(statuses);
            ownStatusesAt = LocalStatusTime(StatusNow);
            if (UsesShieldLedger)
                foreach (var slot in ownStatuses)
                    if (slot.StatusId != 0 && slot.SourceEntityId == owner!.LocalPlayer.EntityId)
                        localGrants.Add(slot.StatusId);
            exactShieldDisplay = shield;
            if (LocalOwnsCombat) WriteStatuses(health, mana, UsesShieldLedger ? exactShieldDisplay : Math.Max(hostShield, shield));
            else WriteStatuses(inner.Health, inner.Mana, Math.Max(hostShield, shield));
            return;
        }
        if (LocalOwnsCombat) inner.ReceiveStatusList(statuses, health, mana, shield);
    }

    // The host's statuses for our seat, with its health already on our scale.
    public void ApplyHostStatuses(IReadOnlyList<StatusSlot> statuses, uint health, uint mana, byte shield, byte? holdSlot = null)
    {
        StoreHostStatuses(Fill(statuses), holdSlot);
        hostShield = shield;
        // The host owns shared HP and status changes. A locally settling seat
        // spends MP on its own clock, even when a delayed snapshot arrives.
        if (health == 0)
        {
            ResetPullStatuses();
            shield = 0;
        }
        WriteStatuses(health, Seat == PeerSeat.LocalPlayer && (LocalOwnsCombat || owner?.LocalCombatReserved == true) &&
            health > 0 && inner.Health > 0 ? inner.Mana : mana,
            UsesShieldLedger ? exactShieldDisplay : shield);
    }

    // Ending a pull stops new input before all the native leases retire.
    // Until their last local write, an older echo cannot restore a removed grant.
    private void WriteStatuses(uint health, uint mana, byte shield) =>
        inner.ReceiveStatusList(CombinedStatuses(), health, mana, shield);

    void IRoomSeatMirror.RestorePresentation(bool dead)
    {
        if (Seat == PeerSeat.LocalPlayer || !inner.Exists) return;
        WriteStatuses(inner.Health, inner.Mana, hostShield);
        if (!dead) inner.ActorControl(0x04, 1);
    }

    internal void ApplyHostVital(CombatVitalWrite write, StatusSlot[]? statuses, byte shield, byte? holdSlot = null)
    {
        if (inner is not ICombatVitalState native || inner.EntityId != write.Identity.EntityId ||
            inner.GameObjectId.Id != write.Identity.GameObjectId)
            throw new InvalidOperationException("Room maximum HP lost its original native recipient.");
        if (statuses != null) StoreHostStatuses(statuses, holdSlot);
        else
            for (var slot = 0; slot < hostStatuses.Length; slot++)
                if (MultiplayerManager.IsVitalStatus(hostStatuses[slot].StatusId)) hostStatuses[slot] = default;
        if (!native.TryWriteVitalState(write, CombinedStatuses(), inner.Mana, shield, out var reason))
            throw new InvalidOperationException("Room maximum HP native readback failed: " + reason);
        exactShieldDisplay = shield;
    }

    private StatusSlot[] CombinedStatuses()
    {
        // Refreshing either half of a seat must not restart the other half's
        // timers. Zero in a received slot is permanent, never an expired buff.
        var now = StatusNow;
        var hostAge = (float)Math.Max(0, now - hostStatusesAt);
        var runningAge = (float)Math.Max(0, now - hostStatusesAt - HeldSinceSample(now));
        var ownAge = (float)Math.Max(0, LocalStatusTime(now) - ownStatusesAt);
        var combined = hostStatuses.ToArray();
        if (hostAge > 0)
            for (var i = 0; i < combined.Length; i++)
                combined[i] = AgedStatus(combined[i], i == timerHoldSlot ? hostAge : runningAge);
        if (UsesShieldLedger || localGrants.Count != 0)
            for (var i = 0; i < combined.Length; i++)
            {
                var entry = combined[i];
                if (entry.StatusId != 0 && (UsesShieldLedger && owner!.Combat!.RoomShieldStatus(entry.StatusId) ||
                    entry.SourceEntityId == owner!.LocalPlayer.EntityId &&
                    (localGrants.Contains(entry.StatusId) ||
                     UsesShieldLedger && CombatLayeredBarrierRules.Embedded.Rules.Any(rule => rule.CounterStatus == entry.StatusId))))
                    combined[i] = default;
            }
        for (var i = 0; i < ownStatuses.Length; i++)
        {
            var own = AgedStatus(ownStatuses[i], ownAge);
            if (own.StatusId == 0) continue;
            var exact = UsesShieldLedger && owner!.Combat!.RoomShieldStatus(own.StatusId);
            var local = localGrants.Contains(own.StatusId) && own.SourceEntityId == owner!.LocalPlayer.EntityId;
            if (!exact && !local && HostReport.IsReported(own.StatusId)) continue;
            var same = Array.FindIndex(combined, s => s.StatusId == own.StatusId &&
                (!UsesShieldLedger || s.SourceEntityId == own.SourceEntityId));
            if (same >= 0)
            {
                if (local) combined[same] = own;
                continue;
            }
            var slot = combined[i].StatusId == 0 ? i : Array.FindIndex(combined, s => s.StatusId == 0);
            if (slot >= 0) combined[slot] = own;
        }
        return combined;
    }

    private StatusSlot AgedStatus(StatusSlot slot, float age)
    {
        if (slot.StatusId == 0 || slot.RemainingTime <= 0 || age <= 0 ||
            MultiplayerManager.IsVitalStatus(slot.StatusId) || owner?.Combat?.RoomShieldStatus(slot.StatusId) == true)
            return slot;
        return slot.RemainingTime <= age ? default : slot with { RemainingTime = slot.RemainingTime - age };
    }

    private static StatusSlot[] Fill(IReadOnlyList<StatusSlot> statuses)
    {
        var slots = new StatusSlot[StatusSlots];
        for (var i = 0; i < statuses.Count && i < StatusSlots; i++) slots[i] = statuses[i];
        return slots;
    }
}
