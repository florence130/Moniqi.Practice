using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

// A peer sends a single edit, never its (possibly stale) view of the other
// seven slots. The host returns its complete accepted layout in stream order.
internal sealed record SignRequestMessage(Guid PeerId, Guid Pull, Sign Sign, uint Target) : MpMessage, IPeerMessage;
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

    bool IRoomMarkerInput.ToggleSign(Sign sign, SimCharacter target)
    {
        if (!CanSendMarker) return false;
        if (!IsHost)
        {
            var actor = replay?.HostActorOfObject(target.GameObjectId.Id) ?? PacketActor.None;
            if (actor == PacketActor.None) return false;
            _ = Send(new SignRequestMessage(MyPeerId, Session.PullId, sign, actor));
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
            recorder.ActorOf(target.EntityId) != request.Target || Plugin.Game.SignTarget(target.GameObjectId.Id) != target) return;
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
