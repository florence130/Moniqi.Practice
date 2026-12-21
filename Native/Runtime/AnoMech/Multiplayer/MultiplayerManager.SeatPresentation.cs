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
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private readonly List<RoomGroundView> localFields = [];
    private RoomSeatViews? publishedViews;
    private double nextPetPose;
    private readonly Dictionary<PartyRole, SeatPresentation> seatViews = [];

    private void ReportPeerPetAction(CombatActorToken owner, Guid summon, ActionEffectData effect)
    {
        if (replay == null || Plugin.Game.Player is not { } player || player.GameObjectId.Id != owner.GameObjectId ||
            player.EntityId != owner.EntityId || effect.ActionType != ActionType.Action) return;
        var target = effect.AnimationTarget ?? effect.Targets?.FirstOrDefault().Id;
        RoomShadowTarget[]? shadows = null;
        if (summon == Guid.Empty)
        {
            if (player.Proxy?.ClassJob != 30 || !CombatBunshinSettlement.Shadows.ContainsKey(effect.ActionId) ||
                effect.Targets is not { Count: > 0 and <= 16 } hits) return;
            shadows = new RoomShadowTarget[hits.Count];
            for (var i = 0; i < hits.Count; i++)
            {
                var actor = replay.HostActorOfObject(hits[i].Id.Id);
                if (!PacketActor.IsSpawned(actor) || replay.MirrorOfHost(actor) is not SimEnemy enemy) return;
                shadows[i] = new(actor, enemy.LifeRevision);
            }
        }
        ReportPeerViews(summon, effect.ActionId, replay.HostActorOfObject(target?.Id ?? 0), shadows);
    }

    // Send a new view only on a lifetime change, a real helper release or
    // visible pet movement. Nothing here can spend a resource or apply HP.
    internal void ReportPeerViews(Guid emitter = default, uint action = 0, uint target = 0, RoomShadowTarget[]? shadows = null)
    {
        if (!PeerOwnsLocalCombat || !peerRunStarted || Session.PullId == Guid.Empty ||
            peerNatives?.Combat is not { Ready: true } transport || Plugin.Game.Player is not { } player ||
            player.Role != MyClaimedRole) return;
        var model = Plugin.Game.PartyCombat?.ExistingPlayerModel(player) ?? PeerCombatRuntime?.RoomPlayerModel;
        if (model == null || model.SourceActor.EntityId != player.EntityId) return;
        localFields.Clear();
        model.CollectRoomFields(localFields);
        var pet = transport.RoomSummon(model.SourceActor);
        if (action != 0 && shadows == null && (pet == null || pet.Value.Instance != emitter)) return;
        var now = Plugin.Game.World.Events.Elapsed;
        var last = publishedViews;
        if (last == null && pet == null && localFields.Count == 0 && shadows == null) return;
        if (action == 0 && last != null && last.Life == player.LifeRevision && last.Fields.SequenceEqual(localFields) &&
            (last.Summon == pet || last.Summon?.Instance == pet?.Instance && now < nextPetPose)) return;
        nextPetPose = now + .1;
        publishedViews = new((last?.Revision ?? 0) + 1, player.LifeRevision, [.. localFields], pet, action, target)
            { ShadowTargets = shadows };
        _ = Send(new PeerStatusResultMessage(MyPeerId, Session.PullId, []) { Views = publishedViews });
    }

    private void ApplyPeerViews(PartyRole role, RoomSeatViews packet)
    {
        if (recorder == null || packet.Revision <= 0 || packet.Fields is not { Length: <= 8 } ||
            Plugin.Game.World.Party.Get(role) is not { Proxy: { Exists: true, Level: 90 or 100 } proxy } source ||
            !source.IsAlive() || !RemoteCombatSeat(source) || source.LifeRevision != packet.Life ||
            CombatJobCatalog.Find(proxy.ClassJob) is not { } job) return;
        var fields = new Dictionary<Guid, (CombatGroundEffectRule Rule, Vector3 Point, ushort Detonation)>();
        foreach (var field in packet.Fields)
        {
            // Retire the legacy shadow overlay without dropping other fields in the same snapshot.
            if (job.Key == "NIN" && field.Action == 16493) continue;
            if (field.Instance == Guid.Empty || !NetGuard.TryPosition(field.X, field.Y, field.Z, out var point) ||
                CombatJobModelBridge.RoomGroundRule(job.Key, field.Action, proxy.Level) is not { } rule ||
                field.Charges != 0 ||
                field.Detonation != 0 && (rule.Kind != "star" || field.Detonation is not
                    (GroundPresentation.StellarBurstActionId or GroundPresentation.StellarExplosionActionId)) ||
                fields.Values.Any(v => v.Rule.Resource == rule.Resource) ||
                !fields.TryAdd(field.Instance, (rule, point, field.Detonation))) return;
        }
        CombatTimedSummonRule? summon = null;
        List<ActionEffectTarget>? shadowHits = null;
        if (packet.ShadowTargets is { } targets)
        {
            if (job.Key != "NIN" || packet.Summon != null || targets.Length is < 1 or > 16 ||
                !CombatBunshinSettlement.Shadows.TryGetValue(packet.PetAction, out var rule) ||
                !rule.Area && targets.Length != 1 ||
                packet.Target != (rule.Area ? PacketActor.Seat(role) : targets[0].Actor)) return;
            shadowHits = [];
            foreach (var hit in targets)
            {
                if (!PacketActor.IsSpawned(hit.Actor) ||
                    HostActor(hit.Actor) is not SimEnemy { IsActive: true, SpawnConfig.IsHostile: true } enemy ||
                    enemy.LifeRevision != hit.Life || shadowHits.Any(t => t.Id.Id == enemy.GameObjectId.Id)) return;
                shadowHits.Add(new(enemy.GameObjectId));
            }
        }
        else if (packet.Summon is { } pet)
        {
            if (pet.Instance == Guid.Empty || !float.IsFinite(pet.Rotation) || pet.PetRow == 46 && proxy.Level < 100 ||
                !NetGuard.TryPosition(pet.X, pet.Y, pet.Z, out _)) return;
            summon = CombatJobModelBridge.SummonIdentities.FirstOrDefault(r => r.JobId == job.JobId && r.PetRow == pet.PetRow);
            if (summon == null || packet.PetAction != 0 && !OwnedWorldCombatTransport.RoomPetHelper(summon, packet.PetAction)) return;
        }
        else if (packet.PetAction != 0) return;
        if (seatViews.TryGetValue(role, out var previous) && !previous.Current(source))
        {
            previous.Dispose();
            seatViews.Remove(role);
        }
        if (!seatViews.TryGetValue(role, out var view))
            seatViews.Add(role, view = new(recorder, role, source, proxy.Level));
        view.Apply(packet, fields, summon, shadowHits);
    }

    private void TickSeatViews()
    {
        if (seatViews.Count == 0) return;
        foreach (var (role, view) in seatViews)
        {
            if (Plugin.Game.World.Party.Get(role) is { } actor && RemoteCombatSeat(actor) && view.Current(actor))
                view.Tick();
            else
            {
                view.Dispose();
                seatViews.Remove(role);
            }
        }
    }

    private void ResetSeatViews()
    {
        foreach (var view in seatViews.Values) view.Dispose();
        seatViews.Clear();
        publishedViews = null;
        localFields.Clear();
        nextPetPose = 0;
    }

    // These actors are presentation only. The owning client already has its
    // native view, so every packet recorded on its behalf excludes that seat.
    private sealed class SeatPresentation(PacketRecorder recording, PartyRole role, SimCharacter owner, byte level) : IDisposable
    {
        private readonly long life = owner.LifeRevision;
        private readonly Dictionary<Guid, GroundPresentation> fields = [];
        private readonly Queue<(uint Action, SimCharacter? Target, long Life)> pending = [];
        private long revision;
        private RoomSummonView? lastPet;
        private SimEnemy? pawn;

        internal bool Current(SimCharacter actor) => ReferenceEquals(owner, actor) && owner.IsAlive() && owner.LifeRevision == life;

        internal void Apply(RoomSeatViews packet,
            Dictionary<Guid, (CombatGroundEffectRule Rule, Vector3 Point, ushort Detonation)> desired, CombatTimedSummonRule? summon,
            List<ActionEffectTarget>? shadowHits)
        {
            if (packet.Revision <= revision) return;
            revision = packet.Revision;
            recording.ShownBy(role, () =>
            {
                var world = Plugin.Game.World;
                foreach (var (id, view) in fields)
                    if (!desired.ContainsKey(id)) { view.Dispose(); fields.Remove(id); }
                foreach (var (id, entry) in desired)
                {
                    if (!fields.TryGetValue(id, out var view))
                    {
                        view = new(world, owner, entry.Rule, entry.Point, reason => DiagnosticLog.Warn($"[RoomView] {reason}"));
                        fields.Add(id, view);
                        view.Start(level);
                    }
                    if (entry.Detonation != 0)
                        view.Detonate(entry.Detonation == GroundPresentation.StellarExplosionActionId);
                }
                if (lastPet?.Instance != packet.Summon?.Instance) RetirePet();
                if (shadowHits != null)
                {
                    // One native cue per owner emission. Damage arrives in the existing result receipts.
                    owner.Casting.NativeActionEffect(packet.PetAction, 0, (ushort)packet.PetAction, 0, ActionType.Action, 0,
                        position: owner.Position, animationTargetId: packet.Target == PacketActor.Seat(role)
                            ? owner.GameObjectId : shadowHits[0].Id, targets: shadowHits);
                    return;
                }
                if (packet.Summon is not { } pet || summon == null) return;
                var placement = world.Coordinates.ToLocal(new Placement(new(pet.X, pet.Y, pet.Z), pet.Rotation));
                if (lastPet == null)
                {
                    pawn = world.SpawnEnemy(new(summon.BNpcBaseId, NameId: summon.NameId, Level: level, Targetable: false,
                        EnemyList: EnemyListMode.Never, Placement: placement, ModelCharaId: summon.ModelCharaId, IsHostile: false,
                        MaxHealth: owner.MaxHealth, InitialHealth: owner.MaxHealth, PetOwnership: new(owner.EntityId, summon.PetRow)));
                    pawn?.AllowReplaySpawnFrames(300);
                }
                else if (lastPet.Value.PetRow != pet.PetRow) return;
                else if (lastPet != pet && pawn is { IsActive: true }) pawn.SetPosition(placement);
                lastPet = pet;
                if (packet.PetAction == 0 || pending.Count >= 32) return;
                var target = HostActor(packet.Target);
                if (target == null && packet.Target != PacketActor.None) return;
                pending.Enqueue((packet.PetAction, target, target?.LifeRevision ?? 0));
            });
        }

        internal void Tick()
        {
            if (fields.Count != 0)
                recording.ShownBy(role, () =>
                {
                    foreach (var view in fields.Values) view.CheckModel();
                });
            if (pending.Count == 0 || pawn is not { IsActive: true, PacketSpawnPending: false,
                    Proxy: { Exists: true, IsModelReady: true } proxy } || proxy.EntityId != pawn.ExpectedPacketEntityId) return;
            recording.ShownBy(role, () =>
            {
                while (pending.TryDequeue(out var cue))
                {
                    if (cue.Target != null && (!cue.Target.IsActive || cue.Target.LifeRevision != cue.Life)) continue;
                    var target = cue.Target?.GameObjectId ?? pawn.GameObjectId;
                    pawn.Casting.NativeActionEffect(cue.Action, 0, (ushort)cue.Action, 0, ActionType.Action, 0,
                        position: pawn.Position, animationTargetId: target, targets: [new(target)]);
                }
            });
        }

        private void RetirePet()
        {
            pending.Clear();
            lastPet = null;
            if (pawn is not { IsActive: true } actor) return;
            pawn = null;
            if (actor.PacketSpawnPending || actor.Proxy is ICombatPetReadback read &&
                read.ReadPetIdentity() is { SubKind: 2 } identity && identity.OwnerEntityId == owner.EntityId &&
                identity.EntityId == actor.ExpectedPacketEntityId && identity.ModelCharaId == actor.SpawnConfig.ModelCharaId)
                actor.RetirePacketSafely();
            else actor.AbandonNativeOwnership(false);
        }

        public void Dispose() => recording.ShownBy(role, () =>
        {
            RetirePet();
            foreach (var view in fields.Values) view.Dispose();
            fields.Clear();
        });
    }
}
