using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

// A peer sends a single edit, never its (possibly stale) view of the other
// seven slots. The host returns its complete accepted layout in stream order.
internal sealed record SignRequestMessage(Guid PeerId, Guid Pull, Sign Sign, uint Target) : MpMessage, IPeerMessage
{
    // Button presses toggle. Native readback already contains the result of
    // the edit, so two clients observing the same assignment must not undo it.
    public bool? Assigned { get; init; }
    public long TargetSpawn { get; init; }
}
internal sealed record WaymarkRequestMessage(Guid PeerId, Guid Pull, WaymarkSlot? Only, RoomWaymark[] Points) : MpMessage, IPeerMessage;
internal sealed record WaymarksPacket(RoomWaymark[] Points) : GamePacket;

internal readonly record struct RoomWaymark(WaymarkSlot Slot, float X, float Y, float Z)
{
    internal static RoomWaymark[] Encode(IReadOnlyList<Waymark> layout) =>
        layout.Select(w => new RoomWaymark(w.Slot, w.Offset.X, w.Offset.Y, w.Offset.Z)).ToArray();

    internal static Waymark[]? Decode(RoomWaymark[]? points)
    {
        if (points is not { Length: <= 8 }) return null;
        var result = new Waymark[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var p = points[i];
            if (!NetGuard.TryPosition(p.X, p.Y, p.Z, out var offset)) return null;
            result[i] = new(p.Slot, offset);
        }
        return result;
    }
}

public sealed partial class MultiplayerManager : IRoomMarkerInput
{
    private bool CanSendMarker => running && IsConnected && Session.PullId != Guid.Empty &&
        (IsHost ? recorder != null : peerEnteredInstance && MyClaimedRole != null && !peerRunStartPending);

    private bool AcceptMarker(Guid peer, Guid pull) => IsHost && CanSendMarker && pull == Session.PullId &&
        peer != MyPeerId && Session.RoleOf(peer) != null && pendingEntered?.Contains(peer) != true &&
        Plugin.Game.Mode == SessionMode.Host && Plugin.Game.MarkersReady;

    private readonly ulong[] observedSigns = new ulong[(int)Sign.Attack8 + 1];
    private Guid observedSignPull;
    private bool signsReadable;

    // Report the last native read, including a clear, without sending local
    // object IDs to the desktop or treating a requested sign as visible.
    internal int ObservedSignMask(ulong actor)
    {
        if (!signsReadable || observedSignPull != Session.PullId || !running || actor == 0) return -1;
        var mask = 0;
        for (var i = 0; i < observedSigns.Length; ++i)
            if (observedSigns[i] == actor) mask |= 1 << i;
        return mask;
    }

    // Read before draining incoming messages. A sign drawn by the host stream
    // already matches the accepted target and must never become a new edit.
    private void ObserveRoomSigns()
    {
        signsReadable = false;
        if (!OnRoomStage || !CanSendMarker || !Plugin.Game.MarkersReady ||
            Natives.Waymarks is not IRoomTargetSigns native) return;
        Span<ulong> current = stackalloc ulong[observedSigns.Length];
        if (!native.TryReadTargetSigns(current)) return;
        signsReadable = true;
        if (observedSignPull != Session.PullId)
        {
            observedSignPull = Session.PullId;
            current.CopyTo(observedSigns);
            return;
        }
        for (var i = 0; i < current.Length; ++i)
        {
            var previous = observedSigns[i];
            if (previous == current[i]) continue;
            observedSigns[i] = current[i];
            var assigned = current[i] != 0;
            var id = assigned ? current[i] : previous;
            var sign = (Sign)i;
            if (Plugin.Game.SignTarget(id) is not { } target) continue;
            var shown = IsHost ? Plugin.Game.World.Party.HasMark(sign, target) : replay?.ShowsSign(sign, id) == true;
            if (shown == assigned || !EditRoomSign(sign, target, assigned)) continue;
            // This local change is already visible. A second press may clear it
            // before the host's ordered response arrives.
            if (!IsHost) replay?.ObserveDisplayedSign(sign, current[i]);
            DiagnosticLog.Info($"[PracticeMarkers] Room sign={sign} assigned={assigned} host={IsHost}.");
        }
    }

    bool IRoomMarkerInput.ToggleSign(Sign sign, SimCharacter target)
        => EditRoomSign(sign, target, null);

    private bool EditRoomSign(Sign sign, SimCharacter target, bool? assigned)
    {
        if (!CanSendMarker) return false;
        if (!IsHost)
        {
            if (replay is not { } mirror) return false;
            var actor = mirror.HostActorOfObject(target.GameObjectId.Id);
            if (actor == PacketActor.None) return false;
            _ = Send(new SignRequestMessage(MyPeerId, Session.PullId, sign, actor)
            {
                Assigned = assigned,
                TargetSpawn = target is SimEnemy ? mirror.GenerationOf(actor) : 0
            });
            return true;
        }
        return ToggleHostSign(sign, target);
    }

    private bool ToggleHostSign(Sign sign, SimCharacter target, uint? placedBy = null)
    {
        if (!recorder!.ToggleSign(Plugin.Game.World.Party, sign, target, placedBy)) return false;
        if (!hostScenarioStarted) FlushPackets(force: true);
        return true;
    }

    private void ReceiveSign(SignRequestMessage request)
    {
        if (!AcceptMarker(request.PeerId, request.Pull) || !Enum.IsDefined(request.Sign) ||
            Session.RoleOf(request.PeerId) is not { } role ||
            Plugin.Game.World.Party.Get(role) is not { Proxy.Exists: true } sender ||
            recorder!.ActorOf(sender.EntityId) != PacketActor.Seat(role) ||
            request.Target == PacketActor.None || HostActor(request.Target) is not { } target ||
            target is SimEnemy && !CurrentEnemySpawn(request.Target, request.TargetSpawn) ||
            recorder.ActorOf(target.EntityId) != request.Target || Plugin.Game.SignTarget(target.GameObjectId.Id) != target) return;
        if (request.Assigned == Plugin.Game.World.Party.HasMark(request.Sign, target)) return;
        ToggleHostSign(request.Sign, target, sender.EntityId);
    }

    bool IRoomMarkerInput.EditWaymarks(WaymarkSlot? only, Waymark[] points)
    {
        if (!CanSendMarker || Plugin.Game.Opening == null) return false;
        if (!IsHost)
        {
            _ = Send(new WaymarkRequestMessage(MyPeerId, Session.PullId, only, RoomWaymark.Encode(points)));
            return true;
        }
        var marks = Plugin.Game.World.Waymarks;
        if (!marks.Edit(only, points)) return false;
        recorder!.RecordWaymarks(marks.Current);
        FlushPackets(force: true);
        return true;
    }

    private void ReceiveWaymarks(WaymarkRequestMessage request)
    {
        if (!AcceptMarker(request.PeerId, request.Pull) ||
            RoomWaymark.Decode(request.Points) is not { } points) return;
        Plugin.Game.TryEditWaymarks(request.Only, points);
    }
}
