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
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterModes = FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes;

namespace AnoMech.Multiplayer;

// Peer: plays the host's packets on this client. Each actor a packet names is resolved to this
// client's own -- a seat to its doppel or to our player, a spawned actor to the copy spawned here
// from the same packet -- and a packet naming one that hasn't arrived yet waits for it, behind
// the earlier packets for its own actor.
//
// What it spawns also gets a mirror in this client's world (SimEnemy, SimEventObject, SimTether
// on silent proxies), and the host's bots' seats follow their packets there: a debug bot here
// reads that world, so it acts on what this client was shown.
internal sealed partial class PacketReplay(PeerNatives natives, SimWorld world, PartyRole myRole)
{
    private const uint NoTarget = 0xE0000000;
    private const uint ReviveCategory = 0x5F9;
    private const uint SetTetherCategory = 0x23;
    private const uint ClearTetherCategory = 0x2F;
    private const uint MarkingCategory = 0x1F6;
    private const int StatusSlots = 60;
    // As many as a spawn packet carries.
    private const int SpawnStatuses = 30;
    private const int SignCount = 17;
    private const int MaxEffectTargets = 64;
    private const int MaxEntriesPerTarget = 8;
    private const int MaxDirectorDataBytes = 256;
    private const int MaxHaters = 32;
    // An actor that hasn't arrived by then never will; MapController gives the zone as long.
    private const int MaxWaitFrames = 300;
    private const int RememberedEffects = 4096;

    private sealed class Spawned
    {
        public uint LocalEntityId;
        public IBattleCharaProxy? Character;
        public IEventObjectProxy? Object;
        public SimEnemy? Enemy;
        public SimEventObject? Prop;
    }

    private readonly Dictionary<uint, Spawned> spawned = new();
    private readonly Dictionary<uint, IDisposable> fields = new();
    private uint lastField;
    private readonly Dictionary<PartyRole, GroundPresentation> shadows = new();

    private void ShadowCharges(ShadowChargesPacket packet)
    {
        if (!PacketActor.IsSeat(packet.Owner, out var seat) || packet.Charges is < 0 or > 5) return;
        if (packet.Charges == 0)
        {
            if (shadows.Remove(seat, out var old)) old.Dispose();
            return;
        }
        if (world.Party.Get(seat) is not { Proxy: { Exists: true, ClassJob: 30 } proxy } owner) return;
        if (!shadows.TryGetValue(seat, out var view) || view.Disposed)
        {
            view = new GroundPresentation(world, owner, CombatJobModelBridge.ShadowCharges, proxy.Position,
                reason => DiagnosticLog.Warn($"[Multiplayer] Peer Bunshin: {reason}"));
            view.Start(proxy.Level);
            shadows[seat] = view;
        }
        view.SetShadowCharges(packet.Charges);
    }

    private void GroundField(GroundFieldPacket packet)
    {
        if (packet.Id == 0) return;
        try
        {
            if (packet.Row == 0)
            {
                if (fields.Remove(packet.Id, out var field)) field.Dispose();
                return;
            }
            // Ordered delivery lets us reject duplicates even after a field expired.
            if (packet.Id <= lastField || fields.Count >= 64 || !GroundPresentation.KnownField(packet.Row) ||
                !NetGuard.TryPosition(packet.X, packet.Y, packet.Z, out var point)) return;
            lastField = packet.Id;
            if (Natives.GroundVfx.Place(packet.Row, point) is { } lease) fields.Add(packet.Id, lease);
            else DiagnosticLog.Warn($"[Multiplayer] Peer field VFX {packet.Row} unavailable.");
        }
        catch (Exception error) { DiagnosticLog.Warn($"[Multiplayer] Peer field {packet.Id} failed: {error.Message}"); }
    }
    // Each status's source as this client was first shown it, kept while the status lasts: the
    // host's list goes on naming an applier that has despawned, or whose id a later spawn took.
    private readonly Dictionary<(uint Actor, ushort StatusId, uint Source), uint> statusSources = new();
    private readonly Dictionary<uint, SimTether> tethers = new();
    private readonly Dictionary<uint, uint> effectSequences = new();
    private readonly Queue<uint> effectOrder = new();
    // An effect waiting for its caster holds back the results that name it.
    private readonly Dictionary<uint, uint> waitingEffects = new();
    private readonly record struct Deferred(GamePacket Packet, float At);
    private readonly Dictionary<uint, (Queue<Deferred> Packets, int Frames)> waiting = new();
    // Map effects and director updates, in the host's order, each retried until the zone takes it.
    private readonly Queue<GamePacket> arena = new();
    private int arenaFrames;

    public IReadOnlyDictionary<int, SimEnemy> Enemies
        => spawned.Where(s => s.Value.Enemy != null).ToDictionary(s => (int)s.Key, s => s.Value.Enemy!);

    public IReadOnlyDictionary<int, SimEventObject> Props
        => spawned.Where(s => s.Value.Prop != null).ToDictionary(s => (int)s.Key, s => s.Value.Prop!);

    public int Waiting => waiting.Values.Sum(w => w.Packets.Count) + arena.Count + linked.Count;

    // A copy spawned here: its entity id, and the host actor it stands for.
    public event Action<uint, uint>? Copied;

    public uint HostActorOf(SimEnemy mirror)
    {
        foreach (var (actor, copy) in spawned)
            if (ReferenceEquals(copy.Enemy, mirror)) return actor;
        return PacketActor.None;
    }

    // An actor here, by its GameObjectId, as the host's packets name it.
    public uint HostActorOfObject(ulong gameObjectId)
    {
        var entityId = (uint)gameObjectId;
        if (entityId is 0 or NoTarget) return PacketActor.None;
        foreach (var (role, member) in world.Party.FilledSlots())
            if (member.EntityId == entityId) return PacketActor.Seat(role);
        foreach (var (actor, copy) in spawned)
            if (copy.LocalEntityId == entityId) return actor;
        return PacketActor.None;
    }

    // The host's enemy (by its entity id) or seat, as this client's world has it.
    public SimCharacter? MirrorOfHost(uint actor) => actor == PacketActor.None ? null : MirrorOf(actor);

    // A host sequence is global. Only a matching outstanding request on this seat can answer native input.
    private readonly Dictionary<ushort, uint> responses = new();
    private readonly Queue<ushort> responseOrder = new();

    internal void ExpectResponse(ushort sequence, uint action)
    {
        if (sequence == 0 || responseOrder.Contains(sequence)) return;
        responses.Add(sequence, action);
        responseOrder.Enqueue(sequence);
        if (responseOrder.Count > 64) responses.Remove(responseOrder.Dequeue());
    }

    private bool MatchesResponse(EffectPacket effect) => effect.ShownBy == myRole && effect.OwnerInput != 0 &&
        effect.Actor == PacketActor.Seat(myRole) && effect.ActionType == FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action &&
        responses.TryGetValue(effect.OwnerInput, out var issued) &&
        (effect.IssuedAction == 0 ? issued == effect.ActionId : issued == effect.IssuedAction &&
            MultiplayerManager.IsJobButton(issued) && MultiplayerManager.IsJobButton(effect.ActionId));

    public void Apply(GamePacket packet)
    {
        if (packet.ShownBy == myRole && (packet is not EffectPacket response || !MatchesResponse(response))) return;
        switch (packet)
        {
            case LinkedTimelinesPacket p: QueueTimelines(p); return;
            case SpeechPacket p when !SimAssets.AllowsSpeech(p): return;
            case SpeechPacket { Kind: SpeechKind.BattleTalk } p: Speech(p); return;
            case DespawnPacket p when PacketActor.IsSpawned(p.Actor): Despawn(p.Actor); return;
            case ShadowChargesPacket p: ShadowCharges(p); return;
            case GroundFieldPacket p: GroundField(p); return;
            case SpawnNpcPacket p: SpawnNpc(p); return;
            case SpawnObjPacket p: SpawnObject(p); return;
            case DirectorUpdatePacket { Category: 0x80000027, Arg4: not (0 or NoTarget) }:
                break; // Speaker must arrive before this line, independently of arena layout.
            case MapEffectPacket or MapEffectSnapshotPacket or DirectorUpdatePacket:
                QueueArena(packet);
                return;
            case DirectorDataPacket p:
                if (p.Data.Length <= MaxDirectorDataBytes) natives.RealDirector.SetDirectorData(p.Sequence, p.Unknown, p.Data);
                return;
            case CommencePacket:
                natives.RealDirector.Commence();
                return;
            case WeatherPacket p: Weather(p); return;
        }

        var actor = ActorOf(packet);
        if (packet is EffectResultPacket result && waitingEffects.TryGetValue(result.Sequence, out var caster)) actor = caster;
        if (waiting.ContainsKey(actor) || !Arrived(packet) || !ModelReady(packet))
        {
            Wait(actor, packet);
            return;
        }
        Play(packet);
    }

    public void Tick()
    {
        foreach (var actor in waiting.Keys.ToList())
        {
            if (!waiting.TryGetValue(actor, out var queue)) continue;
            var (packets, frames) = queue;
            while (packets.TryPeek(out var deferred))
            {
                var head = deferred.Packet;
                if (frames < MaxWaitFrames && (!Arrived(head) ||
                    !ModelReady(head) && world.Events.Elapsed - deferred.At < ModelGraceSeconds)) break;
                packets.Dequeue();
                if (head is EffectPacket effect) waitingEffects.Remove(effect.Sequence);
                if (Readiness(ActorOf(head)) == false)
                    DiagnosticLog.Warn($"[Multiplayer] Peer: dropping the host's {head.GetType().Name} for actor 0x{ActorOf(head):X} -- it never arrived here.");
                // Keep the actor visible when an entrance animation has expired.
                // Cast/effect packets still carry independent state and result IDs.
                if (!ModelReady(head))
                {
                    DiagnosticLog.Warn($"[Multiplayer] Model wait expired for {head.GetType().Name} actor=0x{ActorOf(head):X}.");
                    if (head is ControlPacket { Category: 0x197 }) { frames = 0; continue; }
                    if (head is ControlPacket { Category: 0x24 } show) head = show with { Args = new uint[8] };
                }
                Play(head);
                frames = 0;
            }
            if (packets.Count == 0) waiting.Remove(actor);
            else waiting[actor] = (packets, frames + 1);
        }
        DrainTimelines();
        CorrectLatePoses();
        DrainArena();
    }

    // Past MaxWaitFrames a named actor still missing is no target, and a packet whose own actor
    // is missing is dropped. One bad packet must not take down the tick.
    private void Play(GamePacket packet)
    {
        try
        {
            if (packet is HatersPacket haters) Haters(haters);
            else if (Readiness(ActorOf(packet)) == true) ApplyTo(packet);
        }
        catch (Exception e)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: error playing the host's {packet.GetType().Name}: {e}");
        }
    }

    private (SimPlayer Player, long Life, float At)? localRise;

    internal void ClearResurrectionProtection()
    {
        if (localRise is { } rise) rise.Player.RemoteResurrectionProtectionUntil = 0;
        localRise = null;
    }

    // Whatever the host's own despawns didn't reach: the run ended, the host left, or we did.
    public void Clear()
    {
        ClearResurrectionProtection();
        responses.Clear();
        responseOrder.Clear();
        foreach (var shadow in shadows.Values) shadow.Dispose();
        shadows.Clear();
        lastField = 0;
        foreach (var id in fields.Keys.ToArray()) GroundField(new(id, 0));
        foreach (var actor in spawned.Keys.ToList()) Despawn(actor);
        foreach (var tether in tethers.Values) tether.Despawn();
        tethers.Clear();
        waiting.Clear();
        waitingEffects.Clear();
        ClearPresentation();
        arena.Clear();
        effectSequences.Clear();
        effectOrder.Clear();
        statusSources.Clear();
    }

    // ── Actors ───────────────────────────────────────────────────────────────

    private static uint ActorOf(GamePacket packet) => packet switch
    {
        SpeechPacket p => p.Actor,
        DirectorUpdatePacket { Category: 0x80000027 } p => p.Arg4,
        DespawnPacket p => p.Actor,
        SetPosPacket p => p.Actor,
        MovePacket p => p.Actor,
        NpcKnockbackPacket p => p.Actor,
        CastPacket p => p.Actor,
        EffectPacket p => p.Actor,
        DirectDamageTextPacket p => p.Actor,
        EffectResultPacket p => p.Actor,
        ControlPacket p => p.Actor,
        ControlTargetPacket p => p.Actor,
        StatusListPacket p => p.Actor,
        AfflictionsPacket p => p.Actor,
        _ => PacketActor.None,
    };

    // Every actor the packet names besides its own, which it can't show without.
    private static IEnumerable<uint> Named(GamePacket packet) => packet switch
    {
        DirectDamageTextPacket p => [p.Target],
        CastPacket p => [p.Target, p.Ballista],
        EffectPacket p => [p.AnimationTarget, p.Ballista, .. NetGuard.Cap(p.Targets, MaxEffectTargets).Select(t => t?.Target ?? PacketActor.None)],
        ControlPacket p => [p.ArgActor],
        ControlTargetPacket p => [p.Target, p.ArgActor],
        StatusListPacket p => NetGuard.Cap(p.Slots, StatusSlots).Select(s => s?.Source ?? PacketActor.None),
        HatersPacket p => NetGuard.Cap(p.Haters, MaxHaters).Select(h => h?.Actor ?? PacketActor.None),
        _ => [],
    };

    // Whether every actor the packet names is here, or never will be.
    private bool Arrived(GamePacket packet) => Readiness(ActorOf(packet)) != false && Named(packet).All(actor => Readiness(actor) != false);

    // Null: nothing here stands for it, or ever will.
    private bool? Readiness(uint actor)
    {
        if (actor == PacketActor.None) return null;
        if (actor == PacketActor.Self) return true;
        if (PacketActor.IsSeat(actor, out var role))
        {
            if (role == myRole) return true;
            return world.Party.Get(role) is { } member ? member.Proxy is { Exists: true } : null;
        }
        if (!spawned.TryGetValue(actor, out var copy)) return null;
        if (copy.Object != null) return copy.Object.EntityId == copy.LocalEntityId ? true : null;
        if (copy.Enemy?.PacketSpawnFailed == true) return null;
        if (copy.Enemy?.PacketSpawnPending == true) return false;
        if (copy.Character is not { Exists: true } character) return false;
        return character.EntityId == copy.LocalEntityId ? true : null;
    }

    private bool IsOurSeat(uint actor) => actor == PacketActor.Self || (PacketActor.IsSeat(actor, out var role) && role == myRole);

    private void Wait(uint actor, GamePacket packet)
    {
        if (!waiting.TryGetValue(actor, out var queue)) waiting[actor] = queue = (new Queue<Deferred>(), 0);
        if (queue.Packets.Count >= NetGuard.MaxQueuedMessages) return;
        queue.Packets.Enqueue(new(packet, world.Events.Elapsed));
        if (packet is EffectPacket effect) waitingEffects[effect.Sequence] = actor;
    }

    // The real native: our player, a seat's doppel, or an actor spawned from the host's packet.
    private IBattleCharaProxy? Character(uint actor)
    {
        if (IsOurSeat(actor)) return natives.LocalPlayer.Inner;
        if (PacketActor.IsSeat(actor, out var role))
            return world.Party.Get(role)?.Proxy is PeerProxy seat ? seat.Inner : null;
        return Readiness(actor) == true ? spawned.GetValueOrDefault(actor)?.Character : null;
    }

    internal uint EntityOf(uint actor)
    {
        if (actor == PacketActor.None) return NoTarget;
        if (Character(actor) is { Exists: true } chara) return chara.EntityId;
        return spawned.GetValueOrDefault(actor)?.Object?.EntityId ?? NoTarget;
    }

    private GameObjectId? ObjectIdOf(uint actor)
    {
        if (actor == PacketActor.None) return null;
        if (Character(actor) is { Exists: true } chara) return chara.GameObjectId;
        return spawned.GetValueOrDefault(actor)?.Object is { } obj ? new GameObjectId { ObjectId = obj.EntityId, Type = 0 } : null;
    }

    // What this client's world shows for an actor: a seat's member, or a spawned actor's mirror.
    private SimCharacter? MirrorOf(uint actor)
    {
        if (actor == PacketActor.Self) return world.Party.Get(myRole);
        if (PacketActor.IsSeat(actor, out var role)) return world.Party.Get(role);
        return spawned.GetValueOrDefault(actor)?.Enemy;
    }

    private static uint Scale(uint health, uint hostMax, uint localMax)
    {
        if (hostMax == 0 || localMax == 0 || hostMax == localMax) return Math.Min(health, NetGuard.MaxHp);
        return (uint)Math.Min(Math.Round((double)Math.Min(health, hostMax) * localMax / hostMax), localMax);
    }

    // ── Spawns ───────────────────────────────────────────────────────────────

    private void SpawnNpc(SpawnNpcPacket p)
    {
        if (!PacketActor.IsSpawned(p.Actor) || !NetGuard.TryPosition(p.X, p.Y, p.Z, out var position)) return;
        if (!Enum.IsDefined(p.EnemyList) || !Enum.IsDefined(p.Visibility)) return;
        if (!SimAssets.Allow(SimAssetKind.BNpcBase, p.BNpcBaseId, "NPC spawn")) return;
        if (p.ModelCharaId != 0 && !SimAssets.Allow(SimAssetKind.ModelChara, p.ModelCharaId, "NPC spawn model")) return;
        if (p.LayoutId != 0 && !SimAssets.Allow(SimAssetKind.Layout, p.LayoutId, "NPC spawn layout")) return;
        CombatPetSpawnOwnership? pet = null;
        if (p.PetOwner != 0 || p.PetRow != 0)
        {
            if (!PacketActor.IsSeat(p.PetOwner, out _) || p.Targetable || p.IsHostile || p.EnemyList != EnemyListMode.Never ||
                !CombatJobModelBridge.MatchesSummon(p.PetRow, p.BNpcBaseId, p.ModelCharaId, p.NameId)) return;
            var owner = EntityOf(p.PetOwner);
            if (owner is 0 or NoTarget) return;
            pet = new(owner, p.PetRow);
        }
        var placement = new Placement(position, NetGuard.Rotation(p.Rotation));
        var config = new EnemySpawnConfig(p.BNpcBaseId, p.NameId, p.Level, p.Targetable, p.EnemyList, p.Visibility,
            world.Coordinates.ToLocal(placement), p.ModelCharaId, p.InitialModeAttributeFlags, p.DisplayFlags, p.Engaged, p.LayoutId, p.IsHostile,
            p.Appearance, p.Statuses is { } statuses ? NetGuard.Cap(statuses, SpawnStatuses).ToList() : null, p.ModelState, p.ModelScale,
            MaxHealth: p.MaxHealth, InitialHealth: p.InitialHealth, PetOwnership: pet,
            ProtectWithParty: p.ProtectWithParty, BattalionOverride: p.BattalionOverride);
        if (!config.HasValidHealth || p.MaxHealth > NetGuard.MaxHp || p.BattalionOverride is not (null or 4) ||
            p.BattalionOverride != null && (p.IsHostile || pet != null) ||
            p.ProtectWithParty && (p.IsHostile || pet != null)) return;
        if (spawned.ContainsKey(p.Actor)) Despawn(p.Actor);
        if (natives.RealCharas.SpawnBattleNpcFromPacket(config, placement, out var entityId) is not { } chara)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: the host's BNpcBase {p.BNpcBaseId} (0x{p.Actor:X}) didn't spawn here -- its packets will be dropped.");
            return;
        }
        var enemy = natives.Adopting(chara, entityId, () => world.SpawnEnemy(config));
        if (enemy == null)
        {
            if (!chara.Exists || chara.EntityId == entityId) chara.Despawn();
            return;
        }
        enemy.AllowReplaySpawnFrames(MaxWaitFrames);
        spawned[p.Actor] = new Spawned { LocalEntityId = entityId, Character = chara, Enemy = enemy };
        Copied?.Invoke(entityId, p.Actor);
    }

    private void SpawnObject(SpawnObjPacket p)
    {
        if (!PacketActor.IsSpawned(p.Actor) || !NetGuard.TryPosition(p.X, p.Y, p.Z, out var position)) return;
        if (!SimAssets.Allow(SimAssetKind.EObj, p.EObjId, "event object spawn")) return;
        if (p.LayoutId != 0 && !SimAssets.Allow(SimAssetKind.Layout, p.LayoutId, "event object layout")) return;
        if (p.EventId != 0 && !SimAssets.Allow(SimAssetKind.EventId, p.EventId, "event object EventId")) return;
        if (spawned.ContainsKey(p.Actor)) Despawn(p.Actor);
        var placement = new Placement(position, NetGuard.Rotation(p.Rotation));
        var config = new EventObjectSpawnConfig
        {
            EObjId = p.EObjId,
            Placement = world.Coordinates.ToLocal(placement),
            ObjectIndex = p.ObjectIndex,
            TargetableStatus = p.TargetableStatus,
            Hidden = p.Hidden,
            EntityId = p.EntityId,
            LayoutId = p.LayoutId,
            EventId = p.EventId,
            OwnerId = EntityOf(p.Owner),
            GimmickId = p.GimmickId,
            Radius = NetGuard.Clamp(p.Radius, 0f, 100f, 1f),
            FateId = p.FateId,
            EventState = p.EventState,
            Arg2 = p.Arg2,
            TimelineState = p.TimelineState,
        };
        if (natives.RealObjects.Spawn(config, placement) is not { } obj)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: the host's EObj 0x{p.EObjId:X} didn't spawn here -- its packets will be dropped.");
            return;
        }
        var prop = natives.Adopting(obj, () => world.SpawnEventObject(config));
        spawned[p.Actor] = new Spawned { LocalEntityId = obj.EntityId, Object = obj, Prop = prop };
        Copied?.Invoke(obj.EntityId, p.Actor);
    }

    private void Despawn(uint actor)
    {
        RetirePresentation(actor);
        if (tethers.Remove(actor, out var tether)) tether.Despawn();
        ForgetStatusSources(actor, null);
        if (!spawned.Remove(actor, out var copy)) return;
        // The adopted enemy uses a silent proxy. Replay owns the real copy unless a pending
        // pet was handed to retirement, the packet timed out or the slot changed occupants.
        copy.Enemy?.Despawn();
        if (copy.Enemy?.PacketSpawnFailed != true && copy.Character is { } chara &&
            (!chara.Exists || chara.EntityId == copy.LocalEntityId)) chara.Despawn();
        copy.Prop?.Despawn();
        copy.Object?.Despawn();
    }

    // ── Per-actor packets ────────────────────────────────────────────────────

    private void ApplyTo(GamePacket packet)
    {
        switch (packet)
        {
            case SpeechPacket p: Speech(p); break;
            case DirectorUpdatePacket { Category: 0x80000027 } p:
                QueueArena(p);
                break;
            // Claimed AI seats follow pull-scoped poses, never unscoped NPC movement.
            case SetPosPacket s when s.Actor != PacketActor.Self && IsOurSeat(s.Actor):
            case MovePacket move when move.Actor != PacketActor.Self && IsOurSeat(move.Actor):
            case NpcKnockbackPacket kb when kb.Actor != PacketActor.Self && IsOurSeat(kb.Actor):
                break;
            case SetPosPacket p when NetGuard.TryPosition(p.X, p.Y, p.Z, out var position):
                ObserveLatePose(p.Actor, position, NetGuard.Rotation(p.Rotation), 0);
                Character(p.Actor)?.SetPos(position, NetGuard.Rotation(p.Rotation));
                Follow(p.Actor, position, NetGuard.Rotation(p.Rotation));
                break;
            case MovePacket p when NetGuard.TryPosition(p.X, p.Y, p.Z, out var position):
                ObserveLatePose(p.Actor, position, NetGuard.Rotation(p.Rotation), TravelSeconds(p.Actor, position, p.Speed));
                Character(p.Actor)?.Move(position, NetGuard.Rotation(p.Rotation), p.Flags, NetGuard.Clamp(p.Speed, 0f, 100f));
                Follow(p.Actor, position, NetGuard.Rotation(p.Rotation));
                break;
            case NpcKnockbackPacket p when NetGuard.TryPosition(p.X, p.Y, p.Z, out var position):
                ObserveLatePose(p.Actor, position, NetGuard.Rotation(p.Rotation), NetGuard.Clamp(p.DurationSeconds, 0f, 10f));
                Character(p.Actor)?.NpcKnockback(position, NetGuard.Rotation(p.Rotation), NetGuard.Clamp(p.DurationSeconds, 0f, 10f));
                Follow(p.Actor, position, NetGuard.Rotation(p.Rotation));
                break;
            case CastPacket p: Cast(p); break;
            case EffectPacket p: Effect(p); break;
            case DirectDamageTextPacket p:
                if (p.Actor == PacketActor.Seat(myRole) && p.Amount is > 0 and <= 0xFFFFFF && (p.Flags & ~0x60) == 0 &&
                    Character(p.Target) is { Exists: true } target && SimAssets.AllowAction(p.ActionId, "damageText"))
                    natives.LocalPlayer.Inner.ShowDirectDamage(target, p.ActionId, p.Amount, p.Flags);
                break;
            case EffectResultPacket p: EffectResult(p); break;
            case ControlPacket p: Control(p); break;
            case ControlTargetPacket p: ControlTarget(p); break;
            case StatusListPacket p: StatusList(p); break;
            case AfflictionsPacket p:
                if (IsOurSeat(p.Actor)) natives.RealConditions.SetAfflictions(p.Status, p.Control);
                break;
        }
    }

    // A spawned actor's mirror and a bot seat's puppet stand where the host's packets put them.
    private void Follow(uint actor, Vector3 worldPosition, float rotation)
    {
        var local = world.Coordinates.ToLocal(worldPosition);
        if (spawned.GetValueOrDefault(actor)?.Enemy is { } enemy)
            enemy.SetPosition(new Placement(local, rotation));
        else if (PacketActor.IsSeat(actor, out var role) && role != myRole && world.Party.Get(role) is SimNetworkPuppet puppet)
            puppet.ApplyNetworkPose(local, rotation, Vector3.Zero, jumping: false);
    }

    private void Cast(CastPacket p)
    {
        if (!Enum.IsDefined(p.ActionType) || !NetGuard.TryPosition(p.X, p.Y, p.Z, out var position)) return;
        if (!SimAssets.AllowAction(p.ActionId, "cast")) return;
        Character(p.Actor)?.ReceiveActorCast(new ActorCastData(p.ActionId, p.ActionType, NetGuard.Clamp(p.CastTime, 0f, 600f),
            NetGuard.Clamp(p.OmenDelay, 0f, 60f), p.Interruptible, NetGuard.Rotation(p.Rotation), position,
            ObjectIdOf(p.Target), ObjectIdOf(p.Ballista)));
    }

    // A target missing here keeps its place, as no target: the results name targets by index.
    private void Effect(EffectPacket p)
    {
        if (!Enum.IsDefined(p.ActionType) || !NetGuard.TryPosition(p.X, p.Y, p.Z, out var position)) return;
        if (!SimAssets.AllowAction(p.ActionId, "effect")) return;
        if (Character(p.Actor) is not { } caster) return;
        var targets = NetGuard.Cap(p.Targets, MaxEffectTargets)
            .Select(t => new ActionEffectTarget(ObjectIdOf(t.Target) ?? new GameObjectId { ObjectId = NoTarget, Type = 0 },
                t.Effects == null ? null : NetGuard.Cap(t.Effects, MaxEntriesPerTarget).ToList()))
            .ToList();
        ushort sourceSequence = 0;
        if (p.ShownBy == myRole)
        {
            if (!MatchesResponse(p) || !responses.Remove(p.OwnerInput)) return;
            sourceSequence = p.OwnerInput;
            if (targets.Count == 0 || targets.All(t => t.Effects is not { Count: > 0 }))
            {
                var marker = ActionEffectEntry.ActionMarker(p.ActionId, PlayerCombo.IsActiveContinuation(p.ActionId));
                targets = [new ActionEffectTarget(ObjectIdOf(p.AnimationTarget) ?? caster.GameObjectId, [marker])];
            }
        }
        var sequence = caster.ReceiveActionEffect(new ActionEffectData(p.ActionId, p.ActionType, NetGuard.Clamp(p.AnimationLock, 0f, 60f),
            p.SpellId, p.AnimationVariation, p.Flags, NetGuard.Rotation(p.Rotation), position, ObjectIdOf(p.AnimationTarget),
            p.Targets == null && sourceSequence == 0 ? null : targets, ObjectIdOf(p.Ballista), sourceSequence));
        if (effectSequences.TryAdd(p.Sequence, sequence)) effectOrder.Enqueue(p.Sequence);
        while (effectOrder.Count > RememberedEffects) effectSequences.Remove(effectOrder.Dequeue());
    }

    private void EffectResult(EffectResultPacket p)
    {
        if (!effectSequences.TryGetValue(p.Sequence, out var sequence) || Character(p.Actor) is not { } target) return;
        target.ReceiveEffectResult(sequence, p.TargetIndex, Scale(p.Health, p.MaxHealth, target.MaxHealth));
    }

    private void Control(ControlPacket p)
    {
        if (p.Args.Length != 8 || !NetGuard.IsReplayableActorControl(p.Category)) return;
        if (p.OwnerOnly && !IsOurSeat(p.Actor)) return;
        var args = p.Args.ToArray();
        if (p.ArgIndex is >= 0 and < 8) args[p.ArgIndex] = EntityOf(p.ArgActor);
        if (p.Category == SetTetherCategory && !SimAssets.Allow(SimAssetKind.Tether, args[1], "tether")) return;
        if (Character(p.Actor) is { } chara)
        {
            chara.ActorControl(p.Category, args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7]);
            if (p.Category == 0x36 && args[0] <= 1)
                spawned.GetValueOrDefault(p.Actor)?.Enemy?.ObserveTargetable(args[0] == 1);
            if (p.Category == ReviveCategory) MirrorRise(p.Actor);
        }
        else if (spawned.GetValueOrDefault(p.Actor)?.Object is { } obj)
            obj.ActorControl(p.Category, args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7]);
        MirrorTether(p);
    }

    // RoleKilled normally advances the simulated death revision. If only the native packets
    // arrived, require both the death mode and zero HP before mirroring that transition once.
    internal bool IsResurrectionTarget(SimPlayer player)
    {
        if (player.Role != myRole || !ReferenceEquals(player, world.Party.Player) || !player.IsActive) return false;
        var proxy = natives.LocalPlayer;
        if (!ReferenceEquals(player.Proxy, proxy)) return false;
        if (proxy.Inner is not ICombatLifeReadback reader || !reader.TryReadCombatLife(out var life))
            return player.Dead && proxy.Health == 0;
        if (life.Health != 0 || life.MaximumHealth == 0 || life.Mode != (byte)CharacterModes.Dead) return false;
        if (!player.Dead)
        {
            var seat = proxy.Seat;
            proxy.Seat = PeerSeat.Silent;
            try { player.OnKilled(byEnvironment: false); }
            finally { proxy.Seat = seat; }
        }
        return player.Dead;
    }

    private void MirrorRise(uint actor)
    {
        var member = IsOurSeat(actor) ? world.Party.Player :
            PacketActor.IsSeat(actor, out var role) ? world.Party.Get(role) : null;
        if (member is not { Dead: true, Proxy: PeerProxy }) return;
        member.MirrorNetworkResurrection();
        if (IsOurSeat(actor) && member is SimPlayer player)
            localRise = (player, player.LifeRevision, world.Events.Elapsed);
    }

    private void MirrorResurrectionProtection(StatusSlot[] slots, uint health)
    {
        if (localRise is not { } rise) return;
        var player = rise.Player;
        if (!ReferenceEquals(player, world.Party.Player) || player.Dead || player.LifeRevision != rise.Life || health == 0)
        {
            ClearResurrectionProtection();
            return;
        }
        // The first HP list can precede the immunity list. Later snapshots must never restart its timer.
        var rules = CombatResurrectionRules.Embedded.Data;
        var now = world.Events.Elapsed;
        var limit = rise.At + rules.TranscendentSeconds;
        var remaining = Array.Find(slots, s => s.StatusId == rules.TranscendentStatus).RemainingTime;
        if (now >= limit || remaining <= 0 && player.RemoteResurrectionProtectionUntil > 0)
            ClearResurrectionProtection();
        else if (remaining > 0)
        {
            var until = Math.Min(limit, now + remaining);
            player.RemoteResurrectionProtectionUntil = player.RemoteResurrectionProtectionUntil > 0
                ? Math.Min(player.RemoteResurrectionProtectionUntil, until) : until;
        }
    }

    // The tethers this client shows, as world objects the debug bot can grab.
    private void MirrorTether(ControlPacket p)
    {
        if (p.Category is not (SetTetherCategory or ClearTetherCategory)) return;
        if (tethers.Remove(p.Actor, out var shown)) shown.Despawn();
        if (p.Category == SetTetherCategory && MirrorOf(p.Actor) is { } from && MirrorOf(p.ArgActor) is { } to)
            tethers[p.Actor] = world.Tether(from, to, (ushort)p.Args[1]);
    }

    private void ControlTarget(ControlTargetPacket p)
    {
        if (p.Args.Length != 4 || !PacketRules.TargetControls.ContainsKey(p.Category)) return;
        if (p.Category == MarkingCategory && p.Args[0] >= SignCount) return;
        var args = p.Args.ToArray();
        if (p.ArgIndex is >= 0 and < 4) args[p.ArgIndex] = EntityOf(p.ArgActor);
        var target = ObjectIdOf(p.Target) ?? new GameObjectId { ObjectId = NoTarget, Type = 0 };
        Character(p.Actor)?.ActorControlTarget(p.Category, target, args[0], args[1], args[2], args[3]);
    }

    private uint StatusSource(uint actor, ushort statusId, uint source)
    {
        if (source == PacketActor.None) return 0;
        if (statusSources.TryGetValue((actor, statusId, source), out var shown)) return shown;
        var local = EntityOf(source) is var id and not NoTarget ? id : 0;
        if (local != 0) statusSources[(actor, statusId, source)] = local;
        return local;
    }

    // Those `actor` no longer holds; all of them for null.
    private void ForgetStatusSources(uint actor, HashSet<(uint, ushort, uint)>? listed)
    {
        foreach (var key in statusSources.Keys.Where(k => k.Actor == actor && listed?.Contains(k) != true).ToList())
            statusSources.Remove(key);
    }

    private void StatusList(StatusListPacket p)
    {
        if (Character(p.Actor) is not { } chara) return;
        var slots = new StatusSlot[StatusSlots];
        var listed = new HashSet<(uint, ushort, uint)>();
        foreach (var s in NetGuard.Cap(p.Slots, StatusSlots))
            if (s.Slot < StatusSlots)
            {
                listed.Add((p.Actor, s.StatusId, s.Source));
                slots[s.Slot] = new StatusSlot(s.StatusId, s.Param, NetGuard.Clamp(s.RemainingTime, 0f, 86_400f), StatusSource(p.Actor, s.StatusId, s.Source));
            }
        ForgetStatusSources(p.Actor, listed);
        var health = Scale(p.Health, p.MaxHealth, chara.MaxHealth);
        if (IsOurSeat(p.Actor))
        {
            natives.LocalPlayer.ApplyHostStatuses(slots, health, p.Mana, p.Shield);
            if (health == 0 && world.Party.Player is { Dead: false } player) IsResurrectionTarget(player);
            MirrorResurrectionProtection(slots, health);
        }
        else chara.ReceiveStatusList(slots, health, p.Mana, p.Shield);
    }

    // ── The arena ────────────────────────────────────────────────────────────

    private void QueueArena(GamePacket packet)
    {
        switch (packet)
        {
            case DirectorUpdatePacket d when !NetGuard.IsReplayableDirectorCategory(d.Category):
                DiagnosticLog.Warn($"[Multiplayer] Peer: dropped DirectorUpdate category 0x{d.Category:X8} -- no scenario sends it.");
                return;
            case MapEffectSnapshotPacket s when s.States.Length > NetGuard.MaxMapEffectSlots:
                return;
        }
        if (arena.Count >= NetGuard.MaxPendingMapCalls) return;
        arena.Enqueue(packet);
        DrainArena();
    }

    private void DrainArena()
    {
        while (arena.TryPeek(out var packet))
        {
            var taken = packet switch
            {
                MapEffectPacket m => natives.RealMap.Apply(m.PacketFlags, m.Index),
                MapEffectSnapshotPacket s => natives.RealMap.ApplySnapshot(s.States, s.ZoneIn),
                DirectorUpdatePacket { Category: 0x80000027, Arg4: not (0 or NoTarget) } d =>
                    EntityOf(d.Arg4) is not (0 or NoTarget) and var speaker &&
                    natives.RealDirector.ProcessDirectorUpdate(d.Category, d.Arg1, d.Arg2, d.Arg3, speaker, d.Arg5, d.Arg6),
                DirectorUpdatePacket d => natives.RealDirector.ProcessDirectorUpdate(d.Category, d.Arg1, d.Arg2, d.Arg3, d.Arg4, d.Arg5, d.Arg6),
                _ => true,
            };
            if (!taken && ++arenaFrames < MaxWaitFrames) return;
            if (!taken) DiagnosticLog.Warn($"[Multiplayer] Peer: gave up applying the host's {packet.GetType().Name} -- the zone never took it.");
            arena.Dequeue();
            arenaFrames = 0;
        }
    }

    private void Haters(HatersPacket p)
    {
        var haters = new List<Hater>();
        foreach (var hater in NetGuard.Cap(p.Haters, MaxHaters))
            if (EntityOf(hater.Actor) is var entityId and not NoTarget)
                haters.Add(new Hater(entityId, Math.Min(hater.Enmity, (byte)100)));
        natives.RealHaters.Receive(haters);
    }

    private void Weather(WeatherPacket p)
    {
        if (!Natives.Data.WeatherExists(p.WeatherId))
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: dropped weather {p.WeatherId} -- no such Weather row.");
            return;
        }
        if (p.AfterLoad) natives.RealZone.ApplyWeather(p.WeatherId);
        else natives.RealZone.SetWeather(p.WeatherId, NetGuard.Clamp(p.Transition, 0f, 60f, 0.5f));
    }
}
