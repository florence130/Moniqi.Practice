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
    private double lastPetSample;
    private bool publishedOpeningPet;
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

    // Send changes and real helper releases. The LAN heartbeat below only
    // repeats an idle pet's pose, never an action or ground effect.
    internal void ReportPeerViews(Guid emitter = default, uint action = 0, uint target = 0, RoomShadowTarget[]? shadows = null)
    {
        var opening = !peerRunStarted;
        if (opening && (!CanReportPreparation || shadows != null)) return;
        if (!PeerOwnsLocalCombat || Session.PullId == Guid.Empty ||
            peerNatives?.Combat is not { Ready: true } transport || Plugin.Game.Player is not { } player ||
            player.Role != MyClaimedRole) return;
        var model = Plugin.Game.PartyCombat?.ExistingPlayerModel(player) ?? PeerCombatRuntime?.RoomPlayerModel;
        if (model == null || model.SourceActor.EntityId != player.EntityId) return;
        localFields.Clear();
        model.CollectRoomFields(localFields);
        if (opening && localFields.Count != 0 && player.Proxy is { } proxy && CombatJobCatalog.Find(proxy.ClassJob) is { } job)
            localFields.RemoveAll(field => !OpeningField(job.Key, proxy.Level, field));
        var pet = transport.RoomSummon(model.SourceActor);
        if (pet is { PetRow: 6 } fairy && model.FeyUnionRecipient is { } receiver && replay != null &&
            replay.HostActorOfObject(receiver.Token.GameObjectId) is var seat && PacketActor.IsSeat(seat, out _))
            pet = fairy with { UnionTarget = seat, UnionLife = receiver.LifeRevision };
        if (action != 0 && shadows == null && (pet == null || pet.Value.Instance != emitter)) return;
        if (opening && (player.Proxy is not { Exists: true } caster ||
            !OpeningCompanion(caster.ClassJob, caster.Level, pet, action, target))) return;
        // The encounter clock stands still during preparation. Refresh a stable
        // pet at checkpoint cadence so a late native owner can still acquire it.
        var now = opening ? NowMs / 1000d : Plugin.Game.World.Events.Elapsed;
        var last = publishedViews;
        if (last == null && pet == null && localFields.Count == 0 && shadows == null) return;
        var refreshPet = IsLan && pet != null && localFields.Count == 0 && now - lastPetSample >= 2;
        if (action == 0 && last != null && publishedOpeningPet == opening && last.Life == player.LifeRevision &&
            last.Fields.SequenceEqual(localFields) && last.Summon?.Instance == pet?.Instance &&
            (now - lastPetSample < .1 || last.Summon == pet && !refreshPet)) return;
        lastPetSample = now;
        publishedOpeningPet = opening;
        publishedViews = new((last?.Revision ?? 0) + 1, player.LifeRevision, [.. localFields], pet, action, target)
            { ShadowTargets = shadows };
        _ = Send(new PeerStatusResultMessage(MyPeerId, Session.PullId, [])
            { Views = publishedViews, PreparationRevision = opening ? ++preparationRevision : 0 });
    }

    private static bool OpeningField(string job, byte level, RoomGroundView field)
        => CombatJobModelBridge.RoomGroundRule(job, field.Action, level) is
            { Kind: "collective" or "bell" or "star" or "periodic" or "ley" or "landscape" or "return" };

    private static bool OpeningCompanion(uint job, byte level, RoomSummonView? summon, uint action, uint target)
    {
        if (summon is not { } pet) return action == 0 && target == 0;
        if (!(job == 28 && level >= 80 && pet.PetRow == 15) &&
            !CombatPersistentPetRules.Embedded.Rules.Any(rule =>
                rule.JobId == job && rule.PetRow == pet.PetRow && level >= rule.MinimumLevel)) return false;
        if (action == 0) return target == 0;
        if (job != 28 || pet.PetRow is not (6 or 15)) return false;
        // Self-centred area helpers target the fairy itself, which has no host seat.
        if (target == PacketActor.None)
            return action is not (OwnedWorldCombatTransport.EmbraceActionId or OwnedWorldCombatTransport.SeraphicVeilActionId)
                && Natives.Data.Action(action) is { CastType: CastType.Circle };
        return PacketActor.IsSeat(target, out var role) && Plugin.Game.World.Party.Get(role)?.IsAlive() == true;
    }

    // ApplyPeerViews checks the helper against this exact pet. This envelope
    // is presentation only. Healing and barriers have separate receipts.
    private void ReceiveOpeningViews(PeerStatusResultMessage message)
    {
        if (Session.RoleOf(message.PeerId) is not { } role || !CurrentOpeningOwner(message.PeerId, role) ||
            message is not { Changes.Count: 0, ShieldRevision: 0, ShieldChanges: null,
                Views: { Fields.Length: <= 8, ShadowTargets: null } view } ||
            Plugin.Game.World.Party.Get(role)?.Proxy is not { Exists: true } source ||
            CombatJobCatalog.Find(source.ClassJob) is not { } job ||
            !CurrentLanReporter(role, message.Pull, view.Life) ||
            view.Fields.Any(field => !OpeningField(job.Key, source.Level, field)) ||
            !OpeningCompanion(source.ClassJob, source.Level, view.Summon, view.PetAction, view.Target)) return;
        // Older clients publish the companion alone with its own view revision.
        if (message.PreparationRevision != 0 && !AdmitPreparation(message.PeerId, message.PreparationRevision)) return;
        ApplyPeerViews(role, view);
    }

    private void ApplyPeerViews(PartyRole role, RoomSeatViews packet)
    {
        if (recorder == null || packet.Revision <= 0 || packet.Fields is not { Length: <= 8 } ||
            Plugin.Game.World.Party.Get(role) is not { Proxy: { Exists: true, Level: 80 or 90 or 100 } proxy } source ||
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
        lastPetSample = 0;
        publishedOpeningPet = false;
    }

    // These actors are presentation only. The owning client already has its
    // native view, so every packet recorded on its behalf excludes that seat.
    private sealed class SeatPresentation(PacketRecorder recording, PartyRole role, SimCharacter owner, byte level) : IDisposable
    {
        private readonly long life = owner.LifeRevision;
        private readonly Dictionary<Guid, GroundPresentation> fields = [];
        private readonly Queue<(uint Action, SimCharacter? Target, long Life)> pending = [];
        private long revision;
        private long pawnGeneration;
        private RoomSummonView? lastPet;
        private SimEnemy? pawn;
        private readonly FeyUnionPresentation union = new();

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
                if (lastPet?.Instance != packet.Summon?.Instance || LostPet()) RetirePet();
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
                if (lastPet == null || pawn is not { IsActive: true, PacketSpawnFailed: false })
                {
                    pawn = world.SpawnEnemy(new(summon.BNpcBaseId, NameId: summon.NameId, Level: level, Targetable: false,
                        EnemyList: EnemyListMode.Never, Placement: placement, ModelCharaId: summon.ModelCharaId, IsHostile: false,
                        MaxHealth: owner.MaxHealth, InitialHealth: owner.MaxHealth, PetOwnership: new(owner.EntityId, summon.PetRow)));
                    pawn?.AllowReplaySpawnFrames(300);
                    if (pawn == null) return;
                    pawnGeneration = recording.EnemyGeneration(pawn.ExpectedPacketEntityId);
                }
                else if (lastPet.Value.PetRow != pet.PetRow) return;
                else if (lastPet != pet && pawn is { IsActive: true }) pawn.SetPosition(placement);
                lastPet = pet;
                UpdateUnion();
                if (packet.PetAction == 0 || pending.Count >= 32) return;
                var target = HostActor(packet.Target);
                if (target == null && packet.Target != PacketActor.None) return;
                pending.Enqueue((packet.PetAction, target, target?.LifeRevision ?? 0));
            });
        }

        private void UpdateUnion()
        {
            if (pawn == null || lastPet is not { PetRow: 6 } fairy || !PacketActor.IsSeat(fairy.UnionTarget, out var seat))
            {
                union.Clear();
                return;
            }
            var world = Plugin.Game.World;
            var recipient = world.Party.Get(seat);
            union.Update(world, pawn, recipient?.LifeRevision == fairy.UnionLife ? recipient : null);
        }

        internal void Tick()
        {
            if (LostPet()) recording.ShownBy(role, RetirePet);
            else if (lastPet is { UnionTarget: not 0 }) recording.ShownBy(role, UpdateUnion);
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

        private bool LostPet() => pawn is { PacketSpawnPending: false } actor &&
            (!actor.IsActive || actor.PacketSpawnFailed || actor.EntityId != actor.ExpectedPacketEntityId ||
                actor.SpawnConfig.PetOwnership?.OwnerEntityId != owner.EntityId ||
                actor.Proxy is { IsModelReady: true } && !PacketActor.OwnsPet(actor));

        private void RetirePet()
        {
            union.Clear();
            pending.Clear();
            lastPet = null;
            if (pawn is not { } actor) return;
            pawn = null;
            if (actor.PacketSpawnPending || PacketActor.OwnsPet(actor)) actor.RetirePacketSafely();
            else
            {
                recording.ForgetMissingPet(role, actor.ExpectedPacketEntityId, pawnGeneration);
                actor.AbandonNativeOwnership(false);
            }
            pawnGeneration = 0;
        }

        public void Dispose() => recording.ShownBy(role, () =>
        {
            RetirePet();
            foreach (var view in fields.Values) view.Dispose();
            fields.Clear();
        });
    }
}
