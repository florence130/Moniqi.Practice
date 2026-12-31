using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // ---- Our own player, as the peer's SelfPose and the host's Roles give it -

    // Our player's velocity over the ground. The client walks them after the plugin's update, so a
    // tick sees the walk of the frame before, made in that frame's time.
    private Vector3 ownVelocity;
    private Vector3? ownLastPosition;
    private float ownLastDelta;

    private void TrackOwnVelocity(float deltaSeconds)
    {
        var position = Plugin.Game.World.Party.Player?.Position;
        ownVelocity = position is { } now && ownLastPosition is { } last && ownLastDelta > 0f
            ? new Vector3(now.X - last.X, 0f, now.Z - last.Z) / ownLastDelta
            : Vector3.Zero;
        ownLastPosition = position;
        ownLastDelta = deltaSeconds;
    }

    // A pose that hasn't changed goes out again this often, for whoever missed it.
    private const long PoseRefreshMs = 1000;

    // ---- Peer: reporting our own pose --------------------------------------

    // Backpressure-gated: one in flight at a time. Sent when it changes; a stop changes the
    // velocity, so the others' copies stop with it.
    private Task? pendingSelfPoseSend;
    private SelfPoseMessage? lastSelfPose;
    private long lastSelfPoseMs;
    private long sentPoseFrame;
    private long selfPoseGroup;
    private readonly Dictionary<Guid, long> receivedPoseFrames = [];

    private uint LocalSwingTarget(SimPlayer player)
    {
        if (replay == null || player.Dead || player.ActionsLocked || player.Proxy?.IsCasting == true ||
            !Natives.PlayerInput.IsAutoAttacking) return 0;
        var id = replay.HostActorOfObject(Natives.PlayerInput.AutoAttackTargetId);
        if (!PacketActor.IsSpawned(id)) return 0;
        if (replay.MirrorOfHost(id) is SimEnemy enemy &&
            Core.Combat.CombatAutoAttackProfiles.Find(player.Proxy?.ClassJob ?? 0) is { } weapon &&
            Vector3.Distance(player.Position, enemy.Position) > weapon.Range + player.HitboxRadius + enemy.HitboxRadius + .25f) return 0;
        return id;
    }

    // CatchFall recenters the client before the next pose. Report that event reliably, never infer it from a pose.
    private long sentPlatformFalls;
    private readonly Dictionary<PartyRole, (Guid Pull, Guid Peer, Guid Seat, long Fall)> receivedPlatformFalls = new();

    internal void ReportPlatformFall(SimPlayer player)
    {
        if (IsHost || !PeerInRun || !peerRunStarted || Session.PullId == Guid.Empty || !player.IsAlive() ||
            !ReferenceEquals(Plugin.Game.Player, player) || Session.RoleOf(MyPeerId) != player.Role) return;
        _ = Send(new PeerPlatformFallMessage(MyPeerId, Session.PullId, ownSeatRevision, player.LifeRevision, ++sentPlatformFalls));
    }

    private void ReceivePlatformFall(PeerPlatformFallMessage msg)
    {
        if (!IsHost || !running || !hostScenarioStarted || msg.Pull == Guid.Empty || msg.Pull != Session.PullId ||
            msg.Fall <= 0 || msg.SeatRevision != seatRevisions.GetValueOrDefault(msg.PeerId) ||
            Session.RoleOf(msg.PeerId) is not { } role || Plugin.Game.World.Party.Get(role) is not { } actor ||
            actor is not ISimPartyMember member || !actor.IsAlive() || msg.Life != actor.LifeRevision) return;
        var prior = receivedPlatformFalls.GetValueOrDefault(role);
        if (prior.Pull == msg.Pull && prior.Peer == msg.PeerId && prior.Seat == msg.SeatRevision && prior.Fall >= msg.Fall) return;
        receivedPlatformFalls[role] = (msg.Pull, msg.PeerId, msg.SeatRevision, msg.Fall);
        Plugin.Game.ResolvePlatformFall(member);
    }

    private void SendSelfPose()
    {
        var preparing = !peerRunStarted && Plugin.Game.Opening is { } opening && ReferenceEquals(opening.Parameters, peerRunParams);
        if (liveSeatAi && !OwnAiConfirmed || DelegatedSeat(MyPeerId) && !PeerOwnsLocalCombat && manualSteering <= 0 &&
            !(IsLan && preparing && !waitingForLanScene)) return;
        if (pendingSelfPoseSend is not (null or { IsCompleted: true })) return;
        var player = Plugin.Game.World.Party.Player;
        if (player == null) return;
        var combat = currentRoomRun is IRoomCombatScenario && peerRunStarted;
        var pose = new SelfPoseMessage(MyPeerId, player.Position.X, player.Position.Y, player.Position.Z, player.Rotation,
            ownVelocity.X, ownVelocity.Z, Natives.PlayerInput.IsJumping, IsLan || combat || liveSeatAi || preparing ? Session.PullId : default,
            combat ? (peerNatives?.LocalOwnsCombat == true ? 0u : LocalSwingTarget(player)) : 0)
        {
            Preparing = preparing,
            AppliedMove = moveRevisions.GetValueOrDefault(player.Role),
            SteeringManually = manualSteering > 0, SeatRevision = ownSeatRevision,
            Acting = combat && player.IsActing,
            Life = IsLan || localSeatReserved || preparing ? player.LifeRevision : 0,
        };
        var now = NowMs;
        if (pose == lastSelfPose && now - lastSelfPoseMs < PoseRefreshMs) return;
        if (IsLan)
        {
            if (lastSelfPose != null && now - lastSelfPoseMs < PoseRefreshMs && LanMotion.Continuous(lastSelfPose, pose))
            {
                if (now - lastSelfPoseMs < LanMotion.IntervalMs) return;
            }
            else selfPoseGroup = sentPoseFrame + 1;
        }
        lastSelfPose = pose;
        lastSelfPoseMs = now;
        pendingSelfPoseSend = Send(pose with { Frame = ++sentPoseFrame, SampleMs = lastSelfPoseMs,
            MotionGroup = IsLan ? selfPoseGroup : 0 });
    }

    public void ReportAppliedEnemyStatus(IReadOnlyList<SimEnemy> enemies, ushort statusId, float duration, ushort param)
    {
        if (IsHost || PeerOwnsLocalCombat || DelegatedSeat(MyPeerId) || relay is not { IsConnected: true } || replay is null || enemies.Count == 0) return;
        var hostIds = enemies.Select(replay.HostActorOf).Where(id => id != PacketActor.None).ToList();
        if (hostIds.Count == 0) return;
        DiagnosticLog.Info($"[Multiplayer] Peer: reporting applied status {statusId} on the host's enemies [{string.Join(",", hostIds.Select(id => $"0x{id:X}"))}].");
        _ = Send(new PeerAppliedEnemyStatusMessage(MyPeerId, hostIds, statusId, duration, param)
        {
            Pull = IsLan ? Session.PullId : default,
            Life = IsLan ? Plugin.Game.Player?.LifeRevision ?? 0 : 0,
            Spawns = IsLan ? hostIds.Select(replay.GenerationOf).ToArray() : null
        });
    }

    public void ReportAppliedRoleStatus(IReadOnlyList<PartyRole> roles, ushort statusId, float duration, ushort param)
    {
        if (IsHost || (PeerOwnsLocalCombat ? statusId != Core.UserActions.SprintHandler.SprintStatusId : DelegatedSeat(MyPeerId)) ||
            relay is not { IsConnected: true } || roles.Count == 0) return;
        DiagnosticLog.Info($"[Multiplayer] Peer: reporting applied status {statusId} on roles [{string.Join(",", roles)}] to host.");
        _ = Send(new PeerAppliedRoleStatusMessage(MyPeerId, roles.ToList(), statusId, duration, param)
        {
            Pull = Session.PullId,
            Life = Plugin.Game.Player?.LifeRevision ?? 0,
            TargetLives = IsLan ? roles.Select(role => Plugin.Game.World.Party.Get(role)?.LifeRevision ?? -1).ToArray() : null
        });
    }

    // ---- Host: applying a peer's reported pose to their puppet -------------

    private void OnSelfPoseReceived(SelfPoseMessage msg)
    {
        if (!IsHost) return;
        if (Session.RoleOf(msg.PeerId) is not { } role)
        {
            DiagnosticLog.Debug($"[Multiplayer] SelfPose from {msg.PeerId} but they hold no claimed role -- dropping.");
            return;
        }
        if (!NetGuard.TryPosition(msg.X, msg.Y, msg.Z, out var pose) ||
            IsLan && msg.AppliedMove != moveRevisions.GetValueOrDefault(role)) return;
        // LAN delegation assigns encounter navigation after Start. Until then
        // the real occupant can still walk, even with auto-play selected.
        if (msg.Preparing)
        {
            if (!running || hostScenarioStarted || msg.Pull == Guid.Empty || msg.Pull != Session.PullId ||
                Plugin.Game.Opening is not { } opening || !ReferenceEquals(opening.Parameters, hostRunParams) ||
                (IsLan ? pendingEntered?.Contains(msg.PeerId) == true : !opening.Ready || DelegatedSeat(msg.PeerId)) ||
                msg.SeatRevision != seatRevisions.GetValueOrDefault(msg.PeerId) ||
                msg.Frame <= receivedPoseFrames.GetValueOrDefault(msg.PeerId) ||
                Plugin.Game.World.Party.Get(role) is not { } member || !member.IsAlive() || member.LifeRevision != msg.Life ||
                member.IsForcedMoving || member.MovementLocked || member.ActorControl.Confused || Plugin.Game.Paused) return;
            receivedPoseFrames[msg.PeerId] = msg.Frame;
            if (member is SimNetworkPuppet remote)
                remote.ApplyNetworkPose(pose, NetGuard.Rotation(msg.Rotation), NetGuard.Velocity(msg.VX, msg.VZ), msg.Jumping, msg.SampleMs);
            else if (member is SimPartyNpc manual && (IsManualRoomSeat(manual) || IsLan && IsPlayerRoomSeat(manual)))
                manual.SimulatedWalk?.ApplyOwnerPose(new(pose, NetGuard.Rotation(msg.Rotation)),
                    NetGuard.Velocity(msg.VX, msg.VZ), msg.Jumping, msg.SampleMs, reconcile: IsLan);
            return;
        }
        if (IsLan || OwnerCombat(msg.PeerId) || msg.Frame > 0 && msg.Pull != Guid.Empty)
        {
            if (!running || !hostScenarioStarted || msg.Pull != Session.PullId ||
                msg.SeatRevision != seatRevisions.GetValueOrDefault(msg.PeerId) ||
                (IsLan || OwnerCombat(msg.PeerId) || msg.Life != 0) && Plugin.Game.World.Party.Get(role)?.LifeRevision != msg.Life ||
                msg.Frame <= receivedPoseFrames.GetValueOrDefault(msg.PeerId)) return;
            receivedPoseFrames[msg.PeerId] = msg.Frame;
        }
        if ((UsesLiveSeat(msg.PeerId) || OwnerCombat(msg.PeerId)) && Plugin.Game.World.Party.Get(role) is SimPartyNpc bot)
        {
            if (!running || !hostScenarioStarted || msg.Pull != Session.PullId || msg.Pull == Guid.Empty ||
                msg.SeatRevision != seatRevisions.GetValueOrDefault(msg.PeerId) || !bot.IsAlive()) return;
            if (DelegatedSeat(msg.PeerId) && !OwnerCombat(msg.PeerId))
            {
                if (!msg.SteeringManually) return;
            }
            else if (!OwnerCombat(msg.PeerId))
                manualTargets[role] = (!bot.ResurrectionActionLocked && PacketActor.IsSpawned(msg.AutoTarget) ? msg.AutoTarget : 0, NowMs);
            bot.OwnerActing = msg.Acting;
            if (!bot.IsForcedMoving && !ForcedSeatFollow(role) && !bot.MovementLocked && !bot.ActorControl.Confused && !Plugin.Game.Paused)
                bot.SimulatedWalk?.ApplyOwnerPose(new(pose, NetGuard.Rotation(msg.Rotation)),
                    NetGuard.Velocity(msg.VX, msg.VZ), msg.Jumping, msg.SampleMs, reconcile: IsLan);
            return;
        }
        if (Plugin.Game.World.Party.Get(role) is SimNetworkPuppet puppet)
        {
            if ((IsLan || OwnerCombat(msg.PeerId)) && (!running || !hostScenarioStarted || msg.Pull != Session.PullId ||
                msg.SeatRevision != seatRevisions.GetValueOrDefault(msg.PeerId) || !puppet.IsAlive())) return;
            puppet.OwnerActing = msg.Acting;
            puppet.ApplyNetworkPose(pose, NetGuard.Rotation(msg.Rotation), NetGuard.Velocity(msg.VX, msg.VZ), msg.Jumping, msg.SampleMs);
            if (hostScenarioStarted && msg.Pull == Session.PullId && msg.Pull != Guid.Empty && !OwnerCombat(msg.PeerId))
            {
                var autoTarget = puppet.ResurrectionActionLocked ? 0u : msg.AutoTarget;
                if (Plugin.Game.ActiveScenario is RoomDragonsongCombatRun && (roomCombat != null || PacketActor.IsSpawned(autoTarget)))
                    (roomCombat ??= new(Plugin.Game)).SetAutoTarget(puppet, autoTarget);
                else Plugin.Game.PartyCombat?.SetPeerAutoTarget(puppet, autoTarget);
            }
        }
        else
            DiagnosticLog.Debug($"[Multiplayer] SelfPose from {Session.NameOf(msg.PeerId)} ({role}) but that slot isn't a SimNetworkPuppet -- dropping.");
    }

    // ---- Peer: entering the host's run --------------------------------------

    // The other players' seats; the rest are the host's bots.
    private HashSet<PartyRole> RemoteSeats() => Session.ClaimedBy.Where(kv => kv.Value != MyPeerId).Select(kv => kv.Key).ToHashSet();

    private long meterStamp;
    private readonly Queue<RoomPracticeBatch> earlyPractice = [];
    private Moniqi.Control.Protocol.DamageMeterSnapshot? remoteMeter;
    private readonly Dictionary<SimEnemy, byte[]> remoteEnmity = new();
    internal byte[] PeerEnmity(SimEnemy enemy) => peerRunStarted && !IsHost &&
        Plugin.Game.ActiveScenario is IRoomCombatScenario && remoteEnmity.TryGetValue(enemy, out var seats) ? seats : [];

    private void ApplyEnmity(RoomMeter meter)
    {
        remoteEnmity.Clear();
        if (meter.Finished || meter.Enmity is not { Count: <= 8 } entries || replay == null) return;
        foreach (var entry in entries)
            if (entry is { Seats.Length: > 0 and <= 8 } && entry.Seats.All(seat => seat < 8) &&
                entry.Seats.Distinct().Count() == entry.Seats.Length && replay.MirrorOfHost(entry.Enemy) is SimEnemy enemy)
                remoteEnmity[enemy] = entry.Seats;
    }

    internal Moniqi.Control.Protocol.DamageMeterSnapshot? PeerMeter => !IsHost && Plugin.Game.ActiveScenario is IRoomCombatScenario ? remoteMeter : null;

    // Zone in and set the run's stage alongside the host, then answer with EnteredMessage.
    private void OnEnterReceived(EnterMessage msg)
    {
        if (IsHost) return;
        if (IsLan && running && msg.Pull == Session.PullId && (peerEntryQueued || peerEnteredInstance)) return;
        if (MyClaimedRole is not { } myRole)
        {
            DiagnosticLog.Warn("[Multiplayer] Host is entering the run, but I never claimed a role -- ignoring.");
            return;
        }
        if (TryResolveScenario(entering: true) is not { } scenario)
        {
            AbortStart("the host chose a scenario this build doesn't have");
            return;
        }
        if (SupportsSeatAi(scenario) && !OwnAiConfirmed)
        {
            AbortStart("个人 AI 托管设置尚未同步，请重新开始");
            return;
        }
        var zone = scenario.Phase.Zone;
        var inZone = Plugin.Game.Zone == zone && Plugin.Game.Mode == SessionMode.Peer;
        // The start check is advisory (state changes in between), so refuse here and say why.
        if (!inZone && CheckOwnStartReadiness() is { } notReady)
        {
            AbortStart(notReady);
            return;
        }

        remoteMeter = null;
        earlyPractice.Clear();
        remoteEnmity.Clear();
        RunEndReason = null;
        DiagnosticLog.Info($"[Multiplayer] Peer entering '{scenario.Name}' as {myRole}.");
        // Our own seed, as each client rolls: a peer's bot replays the host's rolls from its
        // replay state, never from a stream it shares with the host.
        peerRunParams = new RunScenarioParams(scenario, new LobbyPartyProvider(this, isPeer: true), null, Session.SelectedWaymark, NextSeed());
        peerNatives ??= PeerNatives.Install();
        // The native hooks span the stay, but the local seat can change between pulls.
        replay?.Clear();
        peerNatives.StatusClock = Plugin.Game.World.Events;
        peerNatives.LocalPlayer.ResetPullStatuses();
        replay = new PacketReplay(peerNatives, Plugin.Game.World, myRole);
        replay.Copied += (local, host) => ActorReplayed?.Invoke(local, host);
        earlyPackets.Clear();
        waitingForLanScene = false;
        peerEnteredInstance = false;
        peerRunStarted = false;
        peerEntryQueued = true;
        endAfterPeerEntry = null;
        StopDebugBotReplay();
        running = true;
        if (inZone)
        {
            PrepareRoomRun(peerRunParams, OnPeerStageSet);
            return;
        }
        Plugin.Game.ZoneIn(zone, SessionMode.Peer, refusal =>
        {
            if (refusal != null) OnPeerStageSet(refusal);
            else if (peerRunParams is { } p) PrepareRoomRun(p, OnPeerStageSet);
        });
    }

    private void OnPeerStageSet(string? refusal)
    {
        peerEntryQueued = false;
        var end = endAfterPeerEntry;
        endAfterPeerEntry = null;
        if (!running)
        {
            // Ended while the entry was queued: what the end would have done had it come after.
            if (refusal != null) return;
            if (end == false) Plugin.Game.Reset();
            else if (Plugin.Game.World.Map.IsInInstance) LeavePeerStay();
            return;
        }
        if (refusal != null)
        {
            running = false;
            AbortStart(refusal);
            return;
        }
        peerNatives?.TagSeats(Plugin.Game.World.Party, RemoteSeats());
        TagBotSeats();
        peerEnteredInstance = true;
        lastSelfPose = null;
        foreach (var packet in earlyPackets) replay?.Apply(packet);
        earlyPackets.Clear();
        if (IsLan)
        {
            waitingForLanScene = true;
            ConfirmLanEntry();
            return;
        }
        _ = Send(new EnteredMessage(MyPeerId, Session.PullId));
    }

    private bool waitingForLanScene;

    private void ConfirmLanEntry()
    {
        if (!waitingForLanScene || !IsLan || !peerEnteredInstance || peerRunStarted ||
            replay?.OpeningArrived != true || !Plugin.Game.World.Party.RoomSeatsPresent) return;
        waitingForLanScene = false;
        _ = Send(new EnteredMessage(MyPeerId, Session.PullId));
    }

    // Idempotent: a fresh start delivers both LobbyState(Started) and StartMessage. A peer that
    // wasn't there for the Enter waits for the next run: the run so far reached it as packets
    // it never got. A lobby broadcast from before the host's run is up carries no clock.
    private void OnStartReceived(RunClockState? clock)
    {
        if (IsHost || peerRunStarted || clock is null) return;
        if (!running || !peerEnteredInstance || peerRunParams is not { } p) return;
        peerBriefings.Begin(clock.RunId, MyClaimedRole);
        localSeatReserved = PeerCombatRuntime != null && currentRoomRun is IRoomCombatScenario;
        if (peerNatives != null) peerNatives.LocalCombatReserved = IsLan && localSeatReserved;
        peerRunStarted = true;
        peerRunStartPending = true;
        var receivedAt = Time.GetTimestamp();
        if (peerNatives != null) peerNatives.HostOwnsArena = true;
        var pull = Session.PullId;
        Plugin.Game.StartRoomScenario(p, () => running && peerRunStarted && Session.PullId == pull && ReferenceEquals(peerRunParams, p),
            refusal => OnPeerStartResolved(refusal, clock, receivedAt));
    }

    // The clock syncs to the host's once the run is up: starting it sets it to zero.
    private void OnPeerStartResolved(string? refusal, RunClockState clock, long receivedAt)
    {
        peerRunStartPending = false;
        if (!running) return;
        if (refusal != null)
        {
            running = false;
            AbortStart(refusal);
            return;
        }
        FollowEncounterContext(Session.PullId, clock.EncounterGeneration, clock.EncounterPhase);
        hostClockAtStart = clock;
        hostClockReceivedAt = receivedAt;
        eventClockSynced = false;
        pingClock = null;
        DiagnosticLog.Info("[Multiplayer] Peer's run is up -- applying the host's packets and sending SelfPose.");
        lastSelfPose = null;
        peerNatives?.TagSeats(Plugin.Game.World.Party, RemoteSeats());
        TagBotSeats();
        if (Plugin.Game.ActiveScenario is IRoomCombatScenario)
            while (earlyPractice.TryDequeue(out var batch)) Plugin.Game.World.SimEvents.Meter.Act.ImportRoom(batch);
        FollowRoomPhase();
        TryStartDebugBotReplay();
    }

    private string? lastFollowedEdenPhase;

    // Peers never run the Eden scenario. RoomPhase can also contain a music cue.
    internal Scenarios.Fru.Encounter.EdenPhase DisplayedEdenPhase(Scenarios.Fru.Encounter.FruEncounterScenario scenario) =>
        !IsHost && peerRunStarted && ReferenceEquals(scenario, currentRoomRun) && EdenPlan is { } plan
            ? plan.Phase : scenario.CombatPhase;

    private void FollowRoomPhase()
    {
        if (!Session.Started || Session.RoomPhase is not { } phase || Plugin.Game.Mode != SessionMode.Peer ||
            Plugin.Game.World.Victory != null) return;
        if (Plugin.Game.ActiveScenario is Scenarios.Top.TopRun top)
        {
            top.FollowRoomPhase(phase);
            return;
        }
        if (Plugin.Game.ActiveScenario is RoomDragonsongRun dragonsong)
        {
            if (dragonsong.FollowPhase(phase, Plugin.Game.World) && !Plugin.Config.SuppressBgm)
                Plugin.Game.World.PlayBgm(dragonsong.Phase.Bgm, dragonsong.Current.BgmSecondsAtStart);
            return;
        }
        if (Plugin.Game.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario && lastFollowedEdenPhase != phase)
        {
            var prev = lastFollowedEdenPhase;
            lastFollowedEdenPhase = phase;
            if (Plugin.Config.SuppressBgm) return;
            var world = Plugin.Game.World;
            switch (phase)
            {
                case "Fatebreaker": Scenarios.Fru.FruZone.PlayMusic(world, Scenarios.Fru.FruConstants.BgmId.Fatebreaker); break;
                case "Usurper": Scenarios.Fru.FruZone.PlayMusic(world, Scenarios.Fru.FruConstants.BgmId.Usurper); break;
                case "IceBgm": Scenarios.Fru.FruZone.PlayMusic(world, Scenarios.Fru.FruConstants.BgmId.Ice); break;
                case "IceJunction": world.FadeOutBgm(2f); break;
                case "Oracle": Scenarios.Fru.FruZone.PlayMusic(world, Scenarios.Fru.FruConstants.BgmId.Oracle); break;
                case "Both": Scenarios.Fru.FruZone.PlayMusic(world, Scenarios.Fru.FruConstants.BgmId.OracleAndUsurper); break;
                case "BothFusion": world.FadeOutBgm(2.5f); break;
                case "PandoraBgm": Scenarios.Fru.FruZone.PlayMusic(world, Scenarios.Fru.FruConstants.BgmId.Pandora); break;
                case "Pandora" when prev != "PandoraBgm": world.PlayPhaseBgm(Scenarios.Fru.FruConstants.BgmId.Pandora, Scenarios.Fru.Encounter.FruJointSequence.PandoraBgmOffset); break;
                case "Clear": world.FadeOutBgm(2f); break;
            }
        }
    }

    private void OnGamePacketsReceived(GamePacketsMessage msg)
    {
        if (IsHost || !running || replay is null || !MatchesPull(msg.Pull)) return;
        if (msg.Packets is { Count: > NetGuard.MaxPacketsPerMessage } ||
            !peerEnteredInstance && earlyPackets.Count + (msg.Packets?.Count ?? 0) > NetGuard.MaxQueuedMessages)
        {
            const string reason = "入场或技能数据超出同步上限，请房主重新带队入场。";
            AbortStart(reason);
            OnEndReceived(new EndMessage(ReturnedToInn: true, reason, Session.PullId));
            return;
        }
        var game = Plugin.Game;
        float? presentationTime = null;
        if (IsLan && peerRunStarted && !peerRunStartPending && msg.Pull != Guid.Empty && game.Mode == SessionMode.Peer)
        {
            SyncClockToHost();
            if (msg.ClockHeld is { } held && game.RoomClockHeld != held)
            {
                game.RoomClockHeld = held;
                game.PeerClockDelay = 0;
                pingClock = null;
                roomPingFilter.Reset();
                if (!held) StampEventClock();
            }
            presentationTime = PeerEncounterTime;
        }
        var batchAge = replay.ObserveHostTime(msg.HostTime, presentationTime);
        var packets = NetGuard.Cap(msg.Packets, NetGuard.MaxPacketsPerMessage);
        if (!peerEnteredInstance)
        {
            earlyPackets.AddRange(packets);
            return;
        }
        if (!Plugin.Game.World.Map.IsInInstance) return;
        foreach (var packet in packets) replay.Apply(packet, batchAge);
        if (peerRunStarted && msg.Pull != Guid.Empty && msg.Pull == Session.PullId &&
            msg.Practice is { Hits.Length: > 0 and <= Moniqi.Control.Protocol.PracticeActPage.PageSize } practice)
        {
            if (!peerRunStartPending && Plugin.Game.ActiveScenario is IRoomCombatScenario)
                Plugin.Game.World.SimEvents.Meter.Act.ImportRoom(practice);
            else if (peerRunStartPending && earlyPractice.Count < 16) earlyPractice.Enqueue(practice);
        }
        if (peerRunStarted && !peerRunStartPending && msg.Events is { } events && Plugin.Game.ActiveScenario is IRoomCombatScenario)
            Plugin.Game.World.Raidboss.ImportRoom(events, Session.PullId, replay.EntityOf);
    }

    // Everything the stay put on this client goes before the zone does: the natives the teardown
    // writes through are the real ones again, so the party's despawn and our own player's
    // restore (life, statuses, afflictions) reach the client.
    private void LeavePeerStay()
    {
        ClearSeatWalk();
        lastFollowedEdenPhase = null;
        RestorePeerEdenHealth();
        replay?.Clear();
        replay = null;
        peerNatives?.Uninstall();
        peerNatives = null;
        peerEnteredInstance = false;
        peerRunStarted = false;
        if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
    }

    private sealed record SeatWalk(Guid Pull, SimPlayer Owner, Vector3 Position, Vector3 Velocity, SeatNavigation? Assignment);
    private SeatWalk? seatWalk;
    private SeatNavigation? activeAssignment;
    private long receivedRolesFrame;
    private float seatWalkAge;
    private bool steeringSeat;
    private float? acceptedSprintRequest;
    private float nextSprintAttempt;

    private void StopSeatInput()
    {
        if (activeAssignment != null && seatWalk?.Owner is { } owner)
        {
            owner.PlannedDepartureAt = null;
            owner.StopMoving();
            owner.ClearAiFacing();
        }
        activeAssignment = null;
        if (steeringSeat) Natives.PlayerInput.Steer(null, 0f);
        steeringSeat = false;
    }

    private void ClearSeatWalk()
    {
        StopSeatInput();
        seatWalk = null;
    }

    private void TickSeatWalk(float deltaSeconds)
    {
        if (seatWalk is not { } order) return;
        var game = Plugin.Game;
        var player = order.Owner;
        if (!PeerInRun || !peerRunStarted || !debugBotControlled || !DelegatedSeat(MyPeerId) || order.Pull != Session.PullId ||
            !ReferenceEquals(game.ActiveScenario, currentRoomRun) || game.Player != player || !player.IsAlive() ||
            relay is not { IsConnected: true } || (seatWalkAge += deltaSeconds) > 1.5f)
        {
            ClearSeatWalk();
            return;
        }
        if (manualSteering > 0 || !OwnAiConfirmed || game.Paused || player.MovementLocked || player.IsForcedMoving || player.ActorControl.Confused)
        {
            StopSeatInput();
            return;
        }
        if (localSeatReserved)
        {
            if (!PeerOwnsLocalCombat || !DebugBotControl.Enabled || order.Assignment is not { } goal || goal.Life != player.LifeRevision)
            {
                StopSeatInput();
                return;
            }
            var now = game.World.Events.Elapsed;
            if (goal.SprintAt is { } sprint && now - sprint is >= -.25f and <= 1f &&
                acceptedSprintRequest != sprint && now >= nextSprintAttempt)
            {
                nextSprintAttempt = now + .1f;
                if (player.HasStatus(50) || PeerCombatRuntime?.TryPeerNavigationSprint() == true)
                    acceptedSprintRequest = sprint;
            }
            if (activeAssignment == goal) return;
            if (activeAssignment?.FacingWindow != null && goal.FacingWindow == null) player.ClearAiFacing();
            activeAssignment = goal;
            player.LimitSprintSpeed = true;
            player.PlannedDepartureAt = goal.Departure is { } at && float.IsFinite(at) ? at : null;
            if (goal.FacingWindow is { } hold && float.IsFinite(hold.At) && float.IsFinite(hold.Until) &&
                hold.Until > now && hold.Until > hold.At && hold.Until - now <= 60f)
                player.PrepareAiFacing(NetGuard.Rotation(hold.Rotation), Math.Max(0, hold.At - now),
                    hold.Until - Math.Max(now, hold.At));
            var facing = goal.Facing is { } angle && float.IsFinite(angle) ? NetGuard.Rotation(angle) : (float?)null;
            if (NetGuard.TryPosition(goal.X, goal.Y, goal.Z) is { } point && goal.Speed is > 0 and <= 15)
            {
                var speed = Math.Min(goal.Speed, AiManager.SprintSpeed);
                if (facing != null) player.MoveTo(point, speed, facing);
                else player.MovePreciselyTo(point, speed, NetGuard.Clamp(goal.Tolerance, .01f, .4f));
                if (goal.CastDeadline is { } deadline && float.IsFinite(deadline) && deadline > now)
                {
                    player.CastMoveDeadline = deadline;
                    player.CastMoveSpeed = player.FindStatus(50)?.RemainingTime >= deadline - now
                        ? speed : Math.Min(speed, AiManager.RunSpeed);
                    var remaining = game.World.Party.CastRemainingForNavigation(player);
                    if (remaining > 0) player.TryPauseNavigationForCast(now, remaining);
                }
            }
            else
            {
                player.StopMoving();
                if (facing.HasValue) player.TurnTo(facing.Value);
            }
            return;
        }
        // Run locally, looking at most one short network interval ahead. A stop packet
        // immediately removes that lead. Never pull back to an extrapolated stale point.
        var projectedPosition = order.Position + order.Velocity * Math.Min(.18f, seatWalkAge + .06f);
        var delta = projectedPosition - player.Position;
        if (delta.X * delta.X + delta.Z * delta.Z <= .0064f)
        {
            StopSeatInput();
            return;
        }
        Natives.PlayerInput.SteerTo(game.World.Coordinates.ToGlobal(projectedPosition), 6f, .05f);
        steeringSeat = true;
    }

    // Claimed seats follow the host. Only an opted-in owner follows their own current pull.
    private (Guid Pull, long Generation, string Phase)? roomEncounter;
    private void FollowEncounterContext(Guid pull, long? generation, string? phase)
    {
        if (!peerRunStarted || pull == Guid.Empty || pull != Session.PullId ||
            currentRoomRun is not (IRoomScaledEncounter or RoomTrainingScenario or Scenarios.Umad.UmadRun) ||
            generation is not (>= 0 and var next) || phase is not { Length: <= 128 }) return;
        if (roomEncounter is { } prior && prior.Pull == pull && prior.Generation >= next)
        {
            next = prior.Generation;
            phase = prior.Phase;
        }
        roomEncounter = (pull, next, phase);
        var world = Plugin.Game.World;
        if (peerRunStartPending || world.DamageContext.Phase == phase && world.DamageContext.Generation == next) return;
        world.Teaching.Clear();
        world.SimEvents.SetDamageContext(next, phase);
    }

    private void OnRolesSnapshotReceived(RolesSnapshotMessage snap)
    {
        if (!PeerInRun || IsLan && (snap.Pull == Guid.Empty || snap.Frame <= 0) || snap.Pull != Guid.Empty && snap.Pull != Session.PullId ||
            snap.Frame > 0 && snap.Frame <= receivedRolesFrame) return;
        if (snap.Frame > 0) receivedRolesFrame = snap.Frame;
        roomRaise = snap.Raise;
        roomRaisePull = snap.Pull;
        roomRaiseAt = NowMs;
        var world = Plugin.Game.World;
        if (snap.Pull != Guid.Empty && snap.Pull == Session.PullId && snap.LimitBreak is { } lb)
            world.Party.LimitBreak.FollowHost(lb.Bars, lb.Units, lb.Locked, lb.Reserve);
        FollowEncounterContext(snap.Pull, snap.EncounterGeneration, snap.EncounterPhase);
        if (snap.Live is { } window && currentRoomRun is Scenarios.Umad.UmadRun umad &&
            peerRunStarted && !peerRunStartPending && snap.Pull != Guid.Empty && snap.Pull == Session.PullId &&
            snap.EncounterGeneration == world.DamageContext.Generation && snap.EncounterPhase == world.DamageContext.Phase)
            umad.FollowWindow(world, snap.Pull, window);
        if (snap.VictoryZone != 0 && snap.Pull != Guid.Empty && snap.Pull == Session.PullId &&
            snap.Frame > 0 && peerRunStarted && !peerRunStartPending && currentRoomRun is IRoomCombatScenario &&
            currentRoomRun.Phase.Zone.TerritoryId == snap.VictoryZone && Plugin.Game.Zone?.TerritoryId == snap.VictoryZone)
        {
            DutyVictory.Present(world, snap.VictoryZone, snap.StagePreview, announce: false);
            if (world.Victory is { Preview: false } ending && ending.Territory == snap.VictoryZone && snap.VictoryConfirmed)
                ending.HostConfirmedClear = true;
        }
        world.Party.AutoStop.Follow(world, peerRunStarted && snap.Pull == Session.PullId && PacketActor.IsSpawned(snap.HeldBoss) &&
            (!IsLan || snap.HeldGeneration > 0 && replay?.GenerationOf(snap.HeldBoss) == snap.HeldGeneration)
            ? replay?.MirrorOfHost(snap.HeldBoss) as SimEnemy : null);
        if (snap.Dragonsong is { } plan && currentRoomRun is RoomDragonsongCombatRun && PeerCombatRuntime != null &&
            peerRunStarted && snap.Pull != Guid.Empty && snap.Pull == Session.PullId && replay is { } actors)
        {
            Scenarios.Dragonsong.DragonsongFight.FollowRoomPlan(Plugin.Game.World, plan, hostId =>
                actors.MirrorOfHost(hostId) is SimEnemy { IsActive: true } enemy ? enemy : null);
        }
        foreach (var r in NetGuard.Cap(snap.Roles, Enum.GetValues<PartyRole>().Length))
        {
            if (!Enum.IsDefined(r.Role) || !NetGuard.TryPosition(r.X, r.Y, r.Z, out var position) ||
                (IsLan || r.Life != 0) && Plugin.Game.World.Party.Get(r.Role)?.LifeRevision != r.Life) continue;
            if (r.Role == MyClaimedRole)
            {
                if (peerRunStarted && debugBotControlled && OwnAiConfirmed && r.SeatRevision == ownSeatRevision &&
                    DelegatedSeat(MyPeerId) && ReferenceEquals(Plugin.Game.ActiveScenario, currentRoomRun) &&
                    snap.Pull != Guid.Empty && snap.Pull == Session.PullId && OwnMember(r.Role, "AI") is SimPlayer player)
                {
                    var velocity = NetGuard.Velocity(r.VX, r.VZ);
                    seatWalk = new(snap.Pull, player, position, velocity.LengthSquared() <= 100 ? velocity : default, r.Navigation);
                    seatWalkAge = 0;
                }
            }
            else if (Plugin.Game.World.Party.Get(r.Role) is SimNetworkPuppet { Dead: false } puppet)
            {
                if (r.Teleport > teleports.GetValueOrDefault(r.Role))
                {
                    teleports[r.Role] = r.Teleport;
                    puppet.SetPosition(new Placement(position, NetGuard.Rotation(r.Rotation)));
                }
                puppet.ApplyNetworkPose(position, NetGuard.Rotation(r.Rotation), NetGuard.Velocity(r.VX, r.VZ), r.Jumping, snap.SampleMs);
            }
        }
    }

    internal SimEnemy? LiveBoss(RoomBossRef reference) =>
        PacketActor.IsSpawned(reference.Actor) && (!IsLan || reference.Spawn > 0 &&
            replay?.GenerationOf(reference.Actor) == reference.Spawn)
            ? RoomEnemy(reference.Actor) : null;

    private readonly Queue<RoomMoveMessage> pendingRoomMoves = new();

    private void ReceiveRoomMove(RoomMoveMessage move)
    {
        if (!PeerInRun || !Enum.IsDefined(move.Role) || move.Role != MyClaimedRole) return;
        if (move.MovePull == Guid.Empty)
        {
            if (move.MoveRevision == 0 && (!IsLan || !peerRunStarted)) ApplyRoomMove(move);
            return;
        }
        if (move.MovePull != Session.PullId || move.MoveLife < 0 ||
            move.MoveRevision <= (pendingRoomMoves.Count == 0 ? moveRevisions.GetValueOrDefault(move.Role) : pendingRoomMoves.Last().MoveRevision))
            return;
        if (pendingRoomMoves.Count >= 64)
        {
            AbortStart("位移与角色状态未能同步，请房主重新准备。");
            return;
        }
        pendingRoomMoves.Enqueue(move);
        DrainRoomMoves();
    }

    // A revive animation and HP can wait for the native actor even after its
    // teleport reached the ordered stream. Echo only moves this life consumed.
    private void DrainRoomMoves()
    {
        while (pendingRoomMoves.TryPeek(out var move))
        {
            if (!PeerInRun || move.MovePull != Session.PullId || move.Role != MyClaimedRole)
            {
                pendingRoomMoves.Dequeue();
                continue;
            }
            var member = Plugin.Game.World.Party.Get(move.Role);
            if (member == null || member.LifeRevision < move.MoveLife ||
                member.LifeRevision == move.MoveLife && !member.Dead && member.Proxy is not { Exists: true }) return;
            pendingRoomMoves.Dequeue();
            if (!member.Dead && member.LifeRevision == move.MoveLife) ApplyRoomMove(move);
            moveRevisions[move.Role] = move.MoveRevision;
        }
    }

    // Forced moves land on our own character only: every other slot is a puppet the host's
    // poses already place.
    private SimCharacter? OwnMember(PartyRole role, string what)
    {
        if (role != MyClaimedRole) return null;
        if (Plugin.Game.World.Party.Get(role) is { } member) return member;
        DiagnosticLog.Debug($"[Multiplayer] {what} for {role} but that slot is empty locally -- dropping.");
        return null;
    }

    private void OnSkillMoveReceived(SkillMoveMessage msg)
    {
        if (!PeerInRun || !NetGuard.TryPosition(msg.X, msg.Y, msg.Z, out var position)) return;
        OwnMember(msg.Role, "Skill move")?.MoveBySkill(new Placement(position, NetGuard.Rotation(msg.Rotation)), msg.Action);
    }

    private void OnTeleportReceived(TeleportMessage msg)
    {
        if (!PeerInRun) return;
        if (!NetGuard.TryPosition(msg.X, msg.Y, msg.Z, out var position)) return;
        OwnMember(msg.Role, "Teleport")?.TeleportTo(new Placement(position, NetGuard.Rotation(msg.Rotation)));
    }

    private void OnCarryReceived(CarryMessage msg)
    {
        if (!PeerInRun) return;
        if (!NetGuard.TryPosition(msg.X, msg.Y, msg.Z, out var destination)) return;
        if (OwnMember(msg.Role, "Carry") is not { } member) return;
        if (msg.EdenRewindPull == Guid.Empty)
            member.CarryTo(destination);
        else if (peerRunStarted && msg.EdenRewindPull == Session.PullId && Plugin.Game.ActiveScenario?.Phase.Zone == Scenarios.Fru.FruZone.Instance)
            member.RewindTo(destination, Scenarios.Fru.FruConstants.TimelineId.Rewind);
    }

    private bool AcceptPracticeMove(Guid pull) => PeerInRun &&
        peerRunStarted && pull != Guid.Empty && pull == Session.PullId;

    private void OnPushReceived(PushMessage msg)
    {
        if (!AcceptPracticeMove(msg.PracticePull)) return;
        if (OwnMember(msg.Role, "Push") is not { } member) return;
        var heading = NetGuard.Rotation(msg.Heading);
        var distance = NetGuard.Clamp(msg.Distance, 0f, 200f);
        if (msg.March)
        {
            if (msg.DurationSeconds > 0f)
                member.ForceMarchTo(member.Position + new Vector3(MathF.Sin(heading), 0, MathF.Cos(heading)) * distance,
                    NetGuard.Clamp(msg.DurationSeconds, .01f, 60f));
            return;
        }
        if (msg.DurationSeconds > 0f)
            member.Push(heading, distance, NetGuard.Clamp(msg.DurationSeconds, 0.01f, 60f), msg.PracticePull != Guid.Empty);
        else if (msg.Speed > 0f)
            member.Push(heading, distance, distance / NetGuard.Clamp(msg.Speed, 0.01f, 500f), msg.PracticePull != Guid.Empty);
    }

    private void OnFollowReceived(FollowMessage msg)
    {
        if (!PeerInRun) return;
        if (OwnMember(msg.Role, "Follow") is not { } me) return;
        var target = msg.TargetRole is { } role ? Plugin.Game.World.Party.Get(role) : replay?.MirrorOfHost(msg.TargetEnemy);
        DiagnosticLog.Info($"[Multiplayer] Peer: {msg.Role} {(target == null ? "released from follow" : $"following {msg.TargetRole?.ToString() ?? $"enemy 0x{msg.TargetEnemy:X}"} at {msg.Speed:F1}y/s")}.");
        // Only forced follows are ever sent (see RemoteMotion.ForceFollow).
        me.ForceFollow(target, NetGuard.Clamp(msg.Speed, 0f, 20f));
    }

    private void OnRoleKilledReceived(RoleKilledMessage msg)
    {
        if (!PeerInRun || !Enum.IsDefined(msg.Role) || msg.Pull != Guid.Empty && msg.Pull != Session.PullId) return;
        var cause = NetGuard.Clean(msg.Cause);
        DiagnosticLog.Info($"[Multiplayer] {msg.Role} killed: {cause}");
        if (Plugin.Game.World.Party.Get(msg.Role) is { } actor && actor is ISimPartyMember member)
        {
            if (msg.Death != 0 && msg.Death != actor.LifeRevision + 1) return;
            Plugin.Game.ApplyRoomDeath(member, cause);
        }
        else
            DiagnosticLog.Debug($"[Multiplayer] RoleKilled for {msg.Role} but that slot isn't an ISimPartyMember locally -- dropping.");
    }

    // The hit's ActionEffect already carried the knockback entry, which this client's own player
    // acts on; the forced move holds a debug bot's walk for it, or pushes for a row the client
    // leaves to the server.
    private void OnKnockbackReceived(KnockbackMessage msg)
    {
        if (!AcceptPracticeMove(msg.PracticePull)) return;
        if (!NetGuard.TryPosition(msg.SourceX, msg.SourceY, msg.SourceZ, out var source)) return;
        OwnMember(msg.Role, "Knockback")?.Knockback(source, msg.Row, msg.PracticePull != Guid.Empty);
    }

    private void OnEndReceived(EndMessage msg)
    {
        if (IsHost) return;
        DiagnosticLog.Info($"[Multiplayer] Peer received EndMessage (ReturnedToInn={msg.ReturnedToInn}, Reason={msg.Reason ?? "none"}).");
        if (NetGuard.Clean(msg.Reason) is { Length: > 0 } reason) AnnounceRunEnded(reason);
        running = false;
        peerRunStarted = false;
        StopDebugBotReplay();
        replay?.Clear();
        // Leave() assumes a zone was entered: an end that beats our queued entry is acted on by
        // OnPeerStageSet once the entry completes.
        if (peerEntryQueued && (!Plugin.Game.ManualPulls || !Plugin.Game.ZoneReady))
        {
            endAfterPeerEntry = msg.ReturnedToInn;
            DiagnosticLog.Info("[Multiplayer] EndMessage received while our zone entry is queued -- acting on it once it completes.");
            return;
        }
        peerEntryQueued = false;
        if (!Plugin.Game.World.Map.IsInInstance) return;
        if (msg.ReturnedToInn) LeavePeerStay();
        else if (Plugin.Game.ManualPulls)
        {
            // End and the new Enter can share a single drain. Retire the old party
            // before checking job readiness or accepting packets for its replacement.
            if (peerNatives != null) peerNatives.HostOwnsArena = false;
            peerRunStartPending = eventClockSynced = peerEnteredInstance = false;
            hostClockAtStart = null;
            pingClock = null;
            lastFollowedEdenPhase = null;
            Plugin.Game.ResetForPreparation();
        }
        else Plugin.Game.Reset();
    }
}
