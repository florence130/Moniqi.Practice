using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // ---- Host: what the run sends besides its packets -----------------------

    private readonly Dictionary<PartyRole, long> moveRevisions = [];
    private readonly Dictionary<PartyRole, long> teleports = [];

    private RoomMoveMessage ForcedMoveMessage(SimWorld world, PartyRole role, ForcedMove move)
    {
        var command = BuildForcedMove(world, role, move);
        if (!IsLan || !hostScenarioStarted || Session.PullId == Guid.Empty || world.Party.Get(role) is not { } member) return command;
        var revision = moveRevisions[role] = moveRevisions.GetValueOrDefault(role) + 1;
        if (move is ForcedMove.Teleport) teleports[role] = revision;
        return command with { MovePull = Session.PullId, MoveLife = member.LifeRevision, MoveRevision = revision };
    }

    private RoomMoveMessage BuildForcedMove(SimWorld world, PartyRole role, ForcedMove move)
    {
        switch (move)
        {
            case ForcedMove.Attract attract:
                return new AttractMessage(role, attract.To.X, attract.To.Y, attract.To.Z, attract.Speed);
            case ForcedMove.Knockback kb:
                return new KnockbackMessage(role, kb.From.X, kb.From.Y, kb.From.Z, kb.Row.Id)
                    { PracticePull = Session.PullId };
            case ForcedMove.IceSlide slide:
                return new IceSlideMessage(role, slide.To.X, slide.To.Y, slide.To.Z, slide.DurationSeconds);
            case ForcedMove.March walk:
            {
                var offset = walk.To - (world.Party.Get(role)?.Position ?? walk.To);
                return new PushMessage(role, MathF.Atan2(offset.X, offset.Z), offset.Length(), 0f, walk.DurationSeconds)
                    { PracticePull = Session.PullId, March = true };
            }
            case ForcedMove.Push push:
                return new PushMessage(role, push.Heading, push.Distance, 0f, push.DurationSeconds)
                    { PracticePull = Session.PullId };
            case ForcedMove.Carry carry:
                return new CarryMessage(role, carry.To.X, carry.To.Y, carry.To.Z)
                {
                    EdenRewindPull = carry.Timeline == Scenarios.Fru.FruConstants.TimelineId.Rewind ? Session.PullId : Guid.Empty
                };
            case ForcedMove.Skill skill:
                return new SkillMoveMessage(role, skill.To.Position.X, skill.To.Position.Y, skill.To.Position.Z, skill.To.Rotation, skill.Action);
            case ForcedMove.Teleport teleport:
                return new TeleportMessage(role, teleport.To.Position.X, teleport.To.Position.Y, teleport.To.Position.Z, teleport.To.Rotation);
            case ForcedMove.Follow follow:
                var (targetEnemy, targetRole) = ResolveEnd(world, follow.Target);
                return new FollowMessage(role, targetRole, targetEnemy, follow.Speed);
            default:
                throw new ArgumentOutOfRangeException(nameof(move), move, null);
        }
    }

    // In the order the mechanic made them: Umad P1's arrow releases the chase, then carries.
    private void SendForcedMoves()
    {
        var world = Plugin.Game.World;
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not SimNetworkPuppet puppet) continue;
            foreach (var move in puppet.DrainForcedMoves())
            {
                FlushPackets(force: true);
                _ = Send(ForcedMoveMessage(world, role, move));
            }
        }
    }

    // A claimed bot is simulated for encounter decisions, but its owner also needs the
    // original forced move. Ordinary steps travel only in the unsequenced pose stream.
    private void RelaySeatForce(SimPartyNpc bot, ForcedMove move)
    {
        var world = Plugin.Game.World;
        if (!running || !IsHost || !Session.ClaimedBy.TryGetValue(bot.Role, out var owner) || !(UsesLiveSeat(owner) || DelegatedSeat(owner)) ||
            world.Party.Get(bot.Role) != bot) return;
        if (move is ForcedMove.Follow follow)
        {
            if (follow.Target is { } target) forcedSeatFollows[bot.Role] = target;
            else forcedSeatFollows.Remove(bot.Role);
        }
        else if (move is ForcedMove.Attract or ForcedMove.Carry or ForcedMove.IceSlide or ForcedMove.March)
            forcedSeatFollows.Remove(bot.Role);
        if (move is ForcedMove.PushAway away)
            move = away.Along(MathF.Atan2(bot.Position.X - away.From.X, bot.Position.Z - away.From.Z));
        if (IsLan || roomBatchMs > 0 || move is ForcedMove.Teleport && OwnerCombat(owner)) FlushPackets(force: true);
        _ = Send(ForcedMoveMessage(world, bot.Role, move));
    }

    private void SendMidRunUpdate()
    {
        if (TryResolveScenario() is IMultiplayerReplayable replayable && replayable.BuildMidRunUpdateMessage() is { } update)
            _ = Send(update);
    }

    // Backpressure-gated like SelfPose, and sent when any seat in it changes.
    private Task? pendingRolesSend;
    private List<RoleState>? lastRoles;
    private RoomLimitBreakState lastLimitBreak;
    private long lastRolesMs;
    private long rolesFrame;
    private long rolesGroup;
    private uint lastHeldBoss;
    private long lastHeldGeneration;
    private long? lastEncounterGeneration;
    private RoomLiveWindow? lastLiveWindow;
    private uint lastVictoryZone;
    private bool lastVictoryConfirmed;
    private DragonsongRoomPlan? lastDragonsongPlan;

    private static SeatNavigation? NavigationFor(SimCharacter member, float now)
    {
        if (member.SimulatedWalk is not { AssignToOwner: true } walk) return null;
        var to = member.IsForcedMoving ? null : member.MoveDestination;
        return new(to?.X, to?.Y, to?.Z, walk.AssignedSpeed, walk.AssignedTolerance,
            to == null ? walk.OwnerFacing : walk.AssignedFinalRotation, member.PlannedDepartureAt)
        {
            Life = member.LifeRevision,
            CastDeadline = to == null ? null : member.CastMoveDeadline,
            SprintAt = walk.SprintRequestedAt is { } at && now - at <= 1f ? at : null,
            FacingWindow = walk.FacingWindow is { } hold && hold.Until > now
                ? new(hold.Rotation, hold.At, hold.Until) : null,
        };
    }

    // All claimed seats use role snapshots. Only unclaimed bots send separate movement packets.
    private void BroadcastRoles()
    {
        if (pendingRolesSend is not (null or { IsCompleted: true })) return;
        var party = Plugin.Game.World.Party;
        var roles = new List<RoleState>(8);
        foreach (var role in Enum.GetValues<PartyRole>())
            if (party.Get(role) is { } member && (member is SimPlayer or SimNetworkPuppet ||
                member is SimPartyNpc && Session.ClaimedBy.TryGetValue(role, out var owner) && (UsesLiveSeat(owner) || DelegatedSeat(owner))))
            {
                var (velocity, jumping) = member switch
                {
                    SimNetworkPuppet puppet => (puppet.PoseVelocity, puppet.PoseJumping),
                    SimPlayer => (ownVelocity, Natives.PlayerInput.IsJumping),
                    SimPartyNpc bot => (bot.SimulatedWalk?.ReportedVelocity ?? default, bot.SimulatedWalk?.ReportedJump == true),
                    _ => (default, false),
                };
                roles.Add(new RoleState(role, member.Position.X, member.Position.Y, member.Position.Z, member.Rotation, velocity.X, velocity.Z, jumping)
                {
                    Life = member.LifeRevision,
                    Teleport = teleports.GetValueOrDefault(role),
                    SeatRevision = seatRevisions.GetValueOrDefault(Session.ClaimedBy.GetValueOrDefault(role)),
                    Navigation = NavigationFor(member, Plugin.Game.World.Events.Elapsed),
                });
            }
        var world = Plugin.Game.World;
        long? generation = currentRoomRun is IRoomScaledEncounter or RoomTrainingScenario or Scenarios.Umad.UmadRun ? world.DamageContext.Generation : null;
        var roomPhase = currentRoomRun is Scenarios.Umad.UmadRun umad ? umad.CurrentPhaseName : currentRoomRun?.Phase.Name;
        if (generation != null && roomPhase != null && roomPhase != Session.RoomPhase)
        {
            Session.RoomPhase = roomPhase;
            BroadcastLobbyState();
        }
        var victoryZone = world.Victory?.Territory ?? 0;
        var confirmed = world.Victory is { Preview: false } && Plugin.Game.LastRun?.Status == SessionStatus.Succeeded;
        RoomLiveWindow? live = currentRoomRun is Scenarios.Umad.UmadRun run
            ? run.RoomWindow(id => recorder?.EnemyGeneration(id) ?? 0) : null;
        var plan = currentRoomRun is RoomDragonsongCombatRun && ownerCombatPeers.Count != 0
            ? DragonsongFight.Of(world)?.RoomPlan(world) : null;
        var raise = SelectDelegatedRaise(world);
        var heldBoss = party.AutoStop.HeldBoss(world)?.EntityId ?? 0;
        var heldGeneration = heldBoss == 0 ? 0 : recorder?.EnemyGeneration(heldBoss) ?? 0;
        var now = NowMs;
        bool continuous = false;
        var gauge = party.LimitBreak;
        var limitBreak = new RoomLimitBreakState(gauge.AvailableBars, gauge.CurrentUnits, gauge.Locked, gauge.BotUsageDisabled);
        if (lastRoles != null && lastLimitBreak == limitBreak && now - lastRolesMs < PoseRefreshMs && roomRaise == raise && heldBoss == lastHeldBoss &&
            heldGeneration == lastHeldGeneration && generation == lastEncounterGeneration && live == lastLiveWindow && victoryZone == lastVictoryZone && confirmed == lastVictoryConfirmed &&
            (plan == null ? lastDragonsongPlan == null : plan.SameAs(lastDragonsongPlan)))
        {
            if (roles.SequenceEqual(lastRoles)) return;
            // Only replace continuous poses. Stops, jumps and AI assignments
            // must reach the seat without waiting for the next sample.
            if (IsLan)
            {
                continuous = LanMotion.Continuous(lastRoles, roles);
                if (continuous && now - lastRolesMs < LanMotion.IntervalMs) return;
            }
            else if (roomBatchMs > 0 && now - lastRolesMs < roomBatchMs && ContinuousPoses(lastRoles, roles)) return;
        }
        lastDragonsongPlan = plan;
        roomRaise = raise;
        lastHeldBoss = heldBoss;
        lastHeldGeneration = heldGeneration;
        lastEncounterGeneration = generation;
        lastLiveWindow = live;
        lastVictoryZone = victoryZone;
        lastVictoryConfirmed = confirmed;
        lastRoles = roles;
        lastLimitBreak = limitBreak;
        lastRolesMs = now;
        if (IsLan && !continuous) rolesGroup = rolesFrame + 1;
        pendingRolesSend = Send(new RolesSnapshotMessage(roles, Session.PullId)
            { Frame = ++rolesFrame, SampleMs = lastRolesMs, Dragonsong = plan, Raise = raise, LimitBreak = limitBreak,
                EncounterGeneration = generation, EncounterPhase = generation.HasValue ? world.DamageContext.Phase : null, Live = live,
                VictoryZone = victoryZone, StagePreview = world.Victory?.Preview == true, VictoryConfirmed = confirmed,
                HeldBoss = heldBoss, HeldGeneration = heldGeneration, MotionGroup = IsLan ? rolesGroup : 0 });
    }

    private static bool ContinuousPoses(List<RoleState> previous, List<RoleState> current)
    {
        if (previous.Count != current.Count) return false;
        for (var i = 0; i < current.Count; ++i)
        {
            var a = previous[i];
            var b = current[i];
            if (a.Role != b.Role || a.Life != b.Life || a.Teleport != b.Teleport || a.Jumping != b.Jumping || a.SeatRevision != b.SeatRevision || a.Navigation != b.Navigation ||
                (a.VX == 0 && a.VZ == 0) != (b.VX == 0 && b.VZ == 0)) return false;
        }
        return true;
    }

    // An enemy goes by its entity id on the host, as its packets name it.
    private static (uint Enemy, PartyRole? Role) ResolveEnd(SimWorld world, SimCharacter? c)
    {
        if (c is null) return (PacketActor.None, null);
        if (c is SimEnemy e) return (e.EntityId, null);
        foreach (var role in Enum.GetValues<PartyRole>())
            if (ReferenceEquals(world.Party.Get(role), c)) return (PacketActor.None, role);
        return (PacketActor.None, null);
    }

    private void OnPartyMemberKilledHost(PartyRole role, string cause, uint? actionId, ushort? statusId)
        => _ = Send(new RoleKilledMessage(role, cause)
        {
            Pull = Session.PullId, Death = Plugin.Game.World.Party.Get(role)?.LifeRevision ?? 0
        });

    // The host reads its own bookkeeping; a peer reads what the host relayed (PeerStatusMessage).
    public bool IsPeerStale(Guid peerId) => IsHost
        ? peerLastSeenMs.TryGetValue(peerId, out var lastSeen) && NowMs - lastSeen > PeerStaleTimeoutMs
        : peerStatuses.TryGetValue(peerId, out var entry) && entry.SecondsSinceLastSeen * 1000f > PeerStaleTimeoutMs;

    // TickCount64 only moves every ~15.6 ms, too coarse for the clock lead built on this ping.
    private long PingClockMs() => Time.GetElapsedTime(0).Ticks / TimeSpan.TicksPerMillisecond;

    // Comfortably more than MaxBehindMs of them.
    private const int KeptPings = 32;

    private void SendPingAndRefreshStatuses()
    {
        var nowMs = NowMs;
        var (streamSent, streamReceived) = stream?.PingFields() ?? (0, null!);
        var sentAt = PingClockMs();
        pingsSentMs.Enqueue(sentAt);
        while (pingsSentMs.Count > KeptPings) pingsSentMs.Dequeue();
        RoomMeter? meter = null;
        if (Session.Started && Plugin.Game.ActiveScenario is IRoomCombatScenario)
        {
            var world = Plugin.Game.World;
            var sample = world.SimEvents.Meter.Capture(Plugin.Game.Events.Elapsed);
            var enmity = new List<RoomEnmity>();
            foreach (var actor in world.Children)
                if (actor is SimEnemy enemy && PartyEnmity.Seats(world, enemy) is { Length: > 0 } order)
                {
                    enmity.Add(new(enemy.EntityId, order));
                    if (enmity.Count == 8) break;
                }
            meter = new(Session.PullId, sample.phase, sample.seconds, sample.finished,
                sample.rows.Select(row => new RoomMeterRow(row.role, row.job, row.damage)).ToList(), enmity);
        }
        _ = Send(new PingMessage(sentAt, streamSent, streamReceived, HostRunClock(), meter));

        peerStatuses.Clear();
        foreach (var peerId in Session.ClaimedBy.Values.Distinct())
        {
            if (peerId == MyPeerId || !peerLastSeenMs.TryGetValue(peerId, out var lastSeen)) continue;
            var latency = peerLatencyMs.TryGetValue(peerId, out var ms) ? ms : (float?)null;
            peerStatuses[peerId] = new PeerStatusEntry(latency, (nowMs - lastSeen) / 1000f);
        }
        _ = Send(new PeerStatusMessage(new Dictionary<Guid, PeerStatusEntry>(peerStatuses)));

        CheckPeerLiveness();
    }

    private void CheckPeerLiveness()
    {
        // A crashed client cannot announce a leave. Keep its place for automatic
        // recovery, then release the stale lobby seat once the socket is gone.
        if (!running && relay is LanRoomConnection lan)
            foreach (var id in Session.Names.Keys.ToArray())
                if (id != MyPeerId && IsPeerStale(id) && !lan.HasLink(id)) RemovePeer(id);
        foreach (var (role, peerId) in Session.ClaimedBy)
        {
            if (peerId == MyPeerId) continue;
            var stale = IsPeerStale(peerId);
            if (stale && warnedStalePeers.Add(peerId))
            {
                DiagnosticLog.Warn($"[Multiplayer] {Session.NameOf(peerId)} ({role}) hasn't reported in over {PeerStaleTimeoutMs / 1000}s -- likely disconnected.");
                // Ends the run but keeps the role claim: staleness may be a blip, and their
                // client is already reconnecting.
                if (running && Plugin.Game.World.Map.IsInInstance)
                {
                    DiagnosticLog.Info($"[Multiplayer] Ending the run because {Session.NameOf(peerId)} went stale mid-fight.");
                    Plugin.Game.Leave();
                }
            }
            else if (!stale && warnedStalePeers.Remove(peerId))
                DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(peerId)} ({role}) is reporting in again.");
        }
    }

    // A peer whose download can't keep up still hears from the host, only ever later, so it never
    // goes stale; this far behind it plays a fight the others left seconds ago.
    private const long MaxBehindMs = 10_000;

    // How long ago the oldest ping the peer hasn't answered went out. Pings go in order with
    // everything else, so it hasn't taken anything the host sent since.
    private long PingsBehindMs(Guid peerId)
    {
        if (!answeredPingMs.TryGetValue(peerId, out var answered)) return 0;
        foreach (var sentAt in pingsSentMs)
            if (sentAt > answered) return PingClockMs() - sentAt;
        return 0;
    }

    private void EndRunIfBehind()
    {
        foreach (var peerId in Session.ClaimedBy.Values)
        {
            if (peerId == MyPeerId || IsPeerStale(peerId) || PingsBehindMs(peerId) <= MaxBehindMs) continue;
            var reason = $"{Session.NameOf(peerId)} fell more than {MaxBehindMs / 1000} seconds behind";
            DiagnosticLog.Warn($"[Multiplayer] {reason} -- ending the run for everyone.");
            Plugin.Game.Leave();
            BroadcastRunEnded(returnedToInn: true, reason);
            return;
        }
    }
}
