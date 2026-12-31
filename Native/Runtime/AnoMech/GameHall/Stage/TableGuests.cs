using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Starlit.Online;
using Starlit.World;
using Host = AnoMech.Plugin;
using RoomVisit = Starlit.Practice.Visit;

namespace Starlit.Stage;

internal sealed partial class CardRoomController
{
    private readonly LocalTableAvatar localAvatar = new();
    private readonly GuestActor left = new(), right = new();
    private TableView? rosterView;
    private bool rosterInitialized;

    private void ReleaseGuests()
    {
        left.Release(); right.Release();
        plates?.Dispose(); plates = null;
        actorsReady = false;
    }
    private void BindGuests(RoomVisit visit)
    {
        plates = new(Host.NamePlates, Host.ObjectTable.LocalPlayer!.GameObjectId, visit.LeftId, visit.RightId);
        plates.SetSeated(player != null);
        left.Bind(visit.Guest(Round.Left), Room.Left);
        right.Bind(visit.Guest(Round.Right), Room.Right);
        enteredFor = 0;
        scene = null;
    }
    private void TickGuests(RoomVisit visit)
    {
        var now = Environment.TickCount64;
        if (network is { Connected: true } room)
            localAvatar.Tick(room, visit.LocalPlayerPosition, player != null && !resuming, now);
        var people = network?.View?.Players;
        var ready = left.Tick(people?[Round.Left], now) & right.Tick(people?[Round.Right], now);
        if (!actorsReady && ready && player == null && !resuming && table.Place == Place.Ready)
            Say("点击牌桌或空椅入座。输入 /ddz leave 可随时返回旅馆。");
        actorsReady = ready;
    }
}

internal sealed class LocalTableAvatar
{
    private PartyAppearance? look;
    private TableAvatar? sent;
    private RoomEmoteSample previous;
    private long nextRead, nextLook, nextRefresh, gestureId;
    internal void Reset()
    {
        look = null; sent = null; previous = default;
        nextRead = nextLook = nextRefresh = gestureId = 0;
    }
    internal void Tick(CardRoom room, Vector3 position, bool sitting, long now)
    {
        if (now < nextRead && sent?.Sitting == sitting) return;
        nextRead = now + 80;
        var actors = Natives.BattleCharas;
        if (now >= nextLook)
        {
            nextLook = now + 2000;
            if (actors.ReadPartyAppearance() is { Valid: true } snapshot) look = snapshot;
        }
        var sample = actors is IRoomEmotes emotes && emotes.TryReadLocalEmotes(out var current) ? current : default;
        var motion = sample.Emotes;
        bool gesture = motion.Gesture != 0 && (motion.Gesture != previous.Emotes.Gesture ||
            sample.GestureTime >= 0 && sample.GestureTime + .01f < previous.GestureTime);
        previous = sample;
        if (gesture) ++gestureId;
        else motion = motion.Held;
        if (sitting) motion = motion with { Loop = motion.Loop == 50 ? (ushort)50 : (ushort)0,
            Pose = motion.Loop == 50 ? motion.Pose : (ushort)0, WeaponDrawn = false };
        static float Round(float value) => MathF.Round(value, 2);
        var next = new TableAvatar(look, sitting, sitting ? 0 : Round(position.X), sitting ? 0 : Round(position.Z),
            sitting ? 0 : Round(actors.LocalPlayer.Rotation), motion, gestureId);
        if (!next.Valid() || next == sent && now < nextRefresh) return;
        if (room.Submit(new("avatar", Avatar: next)))
        {
            sent = next.Held();
            nextRefresh = now + 2000;
        }
    }
}

// The chair owns sitting and its offset. Only the ordinary room emote adapter
// may replay supported sheet rows, and only on the matching party doppel.
internal sealed class GuestActor
{
    private SimNpc? actor;
    private Seat seat;
    private ChairPose? chair;
    private TableAvatar? last;
    private RoomEmotes shown;
    private long gestureId, retry, expires;
    private ushort pending;
    internal bool Bot => actor is SimPartyNpc;
    internal string Report() => chair?.Report() ?? (actor == null ? "empty" : "standing");
    internal void Bind(SimNpc? member, Seat destination) => (actor, seat) = (member, destination);
    private void ClearStandingLoop()
    {
        if (shown == default || chair != null || actor is not SimNetworkPuppet puppet ||
            puppet.Proxy is not { Exists: true, Slot: >= 0 } proxy || proxy.EntityId != puppet.ExpectedPacketEntityId ||
            Natives.BattleCharas is not IRoomEmotes native) return;
        if (native.TryShowEmotes(proxy.Slot, puppet.ExpectedPacketEntityId, shown, default, 0)) shown = default;
    }
    internal void Release()
    {
        ClearStandingLoop();
        chair?.Dispose(); chair = null;
        actor = null; last = null; shown = default; gestureId = retry = expires = pending = 0;
    }
    internal void Accept(TableAvatar avatar, long now)
    {
        if (actor is not SimNetworkPuppet || avatar.Motion.Gesture == 0 || avatar.GestureId <= gestureId) return;
        pending = avatar.Motion.Gesture; expires = now + 850; gestureId = avatar.GestureId;
    }
    internal bool Tick(Player? member, long now)
    {
        if (actor == null) return true;
        if (actor.PacketSpawnPending || actor.Proxy is not { Exists: true, Slot: >= 0 } proxy ||
            actor.ExpectedPacketEntityId != proxy.EntityId) return false;
        var avatar = member?.Avatar;
        bool sitting = Bot || (avatar?.Sitting ?? member?.Ready == true);
        if (sitting)
        {
            if (chair == null)
            {
                ClearStandingLoop();
                actor.SetPosition(new AnoMech.Core.Game.Placement(seat.Position, seat.Yaw));
                chair = new(Host.ObjectTable, actor.EntityId, false, seat, Bot);
            }
            // A remote player's emote can still be transitioning when their seated
            // update arrives. Retry the pose next frame without blocking our seat.
            if (!chair.Sit()) return actor is SimNetworkPuppet;
            chair.LevelChair();
        }
        else if (actor is SimNetworkPuppet puppet)
        {
            bool stood = chair != null;
            chair?.Dispose(); chair = null;
            if (avatar != null && (stood || last == null || avatar.X != last.X || avatar.Z != last.Z || avatar.Yaw != last.Yaw))
            {
                var point = new Vector3(avatar.X, seat.Position.Y, avatar.Z);
                if (last == null || Vector3.DistanceSquared(point, puppet.Position) > 9)
                    puppet.SetPosition(new AnoMech.Core.Game.Placement(point, avatar.Yaw));
                else puppet.ApplyNetworkPose(point, avatar.Yaw, Vector3.Zero, false);
            }
        }
        last = avatar;
        if (avatar == null || Natives.BattleCharas is not IRoomEmotes native) return true;
        var motion = avatar.Motion;
        if (now > expires) pending = 0;
        // Chair mode is already set by ChairPose. A transition must not ask
        // the emote controller to end that loop while the seat still owns it.
        if (sitting && motion.Loop == 50 && native.SupportsEmotes(motion)) shown = shown with { Loop = 50 };
        if (sitting && motion.Loop == 0 && shown.Loop == 50) motion = motion with { Loop = 50 };
        if (!sitting && shown.Loop == 50) shown = shown with { Loop = 0, Pose = 0 };
        var desired = motion with { Gesture = pending };
        if (sitting && desired.Loop == 50 && !native.SupportsEmotes(desired))
            desired = desired with { Loop = 0, Pose = 0 };
        if (now >= retry && (pending != 0 || desired.Held != shown))
        {
            if (native.SupportsEmotes(desired) && native.TryShowEmotes(proxy.Slot, actor.ExpectedPacketEntityId, shown, desired, 0))
            { shown = desired.Held; pending = 0; }
            else retry = now + 100;
        }
        return true;
    }
}
