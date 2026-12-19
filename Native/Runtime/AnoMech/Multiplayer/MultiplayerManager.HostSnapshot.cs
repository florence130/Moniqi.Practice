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

    private MpMessage ForcedMoveMessage(SimWorld world, PartyRole role, ForcedMove move)
    {
        switch (move)
        {
            case ForcedMove.Attract attract:
                return new AttractMessage(role, attract.To.X, attract.To.Y, attract.To.Z, attract.Speed);
            case ForcedMove.Knockback kb:
                return new KnockbackMessage(role, kb.From.X, kb.From.Y, kb.From.Z, kb.Row.Id);
            case ForcedMove.IceSlide slide:
                return new IceSlideMessage(role, slide.To.X, slide.To.Y, slide.To.Z, slide.DurationSeconds);
            case ForcedMove.Push push:
                return new PushMessage(role, push.Heading, push.Distance, 0f, push.DurationSeconds);
            case ForcedMove.Carry carry:
                return new CarryMessage(role, carry.To.X, carry.To.Y, carry.To.Z);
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
                _ = Send(ForcedMoveMessage(world, role, move));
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
        else if (move is ForcedMove.Attract or ForcedMove.Carry or ForcedMove.IceSlide)
            forcedSeatFollows.Remove(bot.Role);
        if (move is ForcedMove.PushAway away)
            move = new ForcedMove.Push(MathF.Atan2(bot.Position.X - away.From.X, bot.Position.Z - away.From.Z), away.Distance, away.DurationSeconds);
        if (move is ForcedMove.Teleport && OwnerCombat(owner)) FlushPackets(force: true);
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
    private long lastRolesMs;
    private long rolesFrame;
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
                    SimPartyNpc bot => (bot.SimulatedWalk?.WalkVelocity ?? default, false),
                    _ => (default, false),
                };
                roles.Add(new RoleState(role, member.Position.X, member.Position.Y, member.Position.Z, member.Rotation, velocity.X, velocity.Z, jumping)
                {
                    SeatRevision = seatRevisions.GetValueOrDefault(Session.ClaimedBy.GetValueOrDefault(role)),
                    Navigation = NavigationFor(member, Plugin.Game.World.Events.Elapsed),
                });
            }
        var world = Plugin.Game.World;
        var plan = currentRoomRun is RoomDragonsongCombatRun && ownerCombatPeers.Count != 0
            ? DragonsongFight.Of(world)?.RoomPlan(world) : null;
        if (lastRoles != null && roles.SequenceEqual(lastRoles) && NowMs - lastRolesMs < PoseRefreshMs &&
            (plan == null ? lastDragonsongPlan == null : plan.SameAs(lastDragonsongPlan))) return;
        lastDragonsongPlan = plan;
        lastRoles = roles;
        lastRolesMs = NowMs;
        pendingRolesSend = Send(new RolesSnapshotMessage(roles, Session.PullId) { Frame = ++rolesFrame, Dragonsong = plan });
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
        => _ = Send(new RoleKilledMessage(role, cause));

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
