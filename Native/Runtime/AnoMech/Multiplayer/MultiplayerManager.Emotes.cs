using System;
using System.Collections.Generic;
using AnoMech.Core;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private const int EmoteRefreshMs = 2000;
    private const int GestureLifetimeMs = 850;
    private readonly Dictionary<PartyRole, EmoteDisplay> roomEmotes = [];
    private RoomEmoteSample observedEmotes;
    private long emoteLife = -1;
    private long emoteRevision;
    private long nextEmoteRead;
    private long nextEmoteRefresh;
    private bool emoteLinkWasUp;
    private IRoomEmotes? EmoteNative => IsHost ? recorder?.RoomEmotes : peerNatives?.RealCharas as IRoomEmotes;

    private bool OnRoomStage => Session.PullId != Guid.Empty && Plugin.Game.World.Map.IsInInstance &&
        (IsHost ? hostScenarioStarted || Plugin.Game.Opening is { } stage && ReferenceEquals(stage.Parameters, hostRunParams)
            : peerEnteredInstance && !waitingForLanScene);

    private void TickRoomEmotes()
    {
        if (!OnRoomStage || EmoteNative is not { } native) return;
        var now = NowMs;
        var linked = IsConnected && !IsReconnecting;
        if (linked && !emoteLinkWasUp) nextEmoteRefresh = 0;
        emoteLinkWasUp = linked;
        if (now >= nextEmoteRead)
        {
            nextEmoteRead = now + 33;
            if (Plugin.Game.Player is { } player && player.Role == MyClaimedRole && player.IsAlive() &&
                native.TryReadLocalEmotes(out var sample))
                ReportRoomEmotes(player, sample, now, linked);
        }
        foreach (var (role, display) in roomEmotes)
        {
            var frame = display.Frame;
            if (role == MyClaimedRole || Session.ClaimedBy.GetValueOrDefault(role) != display.Owner ||
                Plugin.Game.World.Party.Get(role) is not SimNpc actor || actor.LifeRevision != frame.Life || actor.Dead)
            {
                roomEmotes.Remove(role);
                continue;
            }
            display.Tick(native, actor, now);
        }
    }

    private void ReportRoomEmotes(SimPlayer player, RoomEmoteSample sample, long now, bool linked)
    {
        if (emoteLife != player.LifeRevision)
        {
            observedEmotes = default;
            emoteLife = player.LifeRevision;
        }
        var before = observedEmotes;
        observedEmotes = sample;
        var state = sample.Emotes;
        var gesture = state.Gesture != 0 && (state.Gesture != before.Emotes.Gesture ||
            sample.GestureTime >= 0 && sample.GestureTime + .01f < before.GestureTime);
        // Never queue one-shots across a disconnection. Held rows refresh on
        // their own, including a clear when a dance or expression ends.
        if (!linked || !gesture && state.Held == before.Emotes.Held &&
            (state.Held == default || now < nextEmoteRefresh)) return;
        if (!gesture) state = state.Held;
        PartyRole? target = null;
        long targetLife = 0;
        if (gesture && sample.Target is not (0 or 0xE0000000))
            for (var i = 0; i < 8; ++i)
            {
                if (Plugin.Game.World.Party.Get((PartyRole)i) is not { } other || other == player ||
                    other.GameObjectId.Id != sample.Target || !other.IsAlive()) continue;
                target = (PartyRole)i;
                targetLife = other.LifeRevision;
                break;
            }
        nextEmoteRefresh = now + EmoteRefreshMs;
        var frame = new EmoteFrame(emoteLife, ++emoteRevision, state, target, targetLife);
        if (IsHost) _ = Send(new SeatEmotesMessage(Session.PullId, player.Role, frame));
        else _ = Send(new PeerEmotesMessage(MyPeerId, Session.PullId, frame));
        if (gesture || state.Held != before.Emotes.Held)
            DiagnosticLog.Info($"[LAN] Emote sent seat={player.Role} rows={state.Loop}/{state.Pose}/{state.Expression}/{state.Gesture} drawn={state.WeaponDrawn}");
    }

    private void ReceiveRoomEmotes(Guid pull, PartyRole role, EmoteFrame frame)
    {
        if (!OnRoomStage || !Enum.IsDefined(role) || role == MyClaimedRole || !CurrentLanReporter(role, pull, frame.Life) ||
            !Session.ClaimedBy.TryGetValue(role, out var owner) || owner == MyPeerId ||
            frame.Revision <= 0 || EmoteNative is not { } native || !native.SupportsEmotes(frame.Emotes)) return;
        if (frame.Target is { } target ? frame.Emotes.Gesture == 0 || target == role || !Enum.IsDefined(target) ||
            !CurrentLanReporter(target, pull, frame.TargetLife) : frame.TargetLife != 0) return;
        if (!roomEmotes.TryGetValue(role, out var display) || display.Owner != owner || display.Frame.Life != frame.Life)
            roomEmotes[role] = display = new(owner);
        if (frame.Revision <= display.Frame.Revision) return;
        display.Accept(frame, NowMs);
        if (IsHost) _ = Send(new SeatEmotesMessage(pull, role, frame));
    }

    private void ResetRoomEmotes()
    {
        if (EmoteNative is { } native)
            foreach (var (role, display) in roomEmotes)
                if (role != MyClaimedRole && Plugin.Game.World.Party.Get(role) is SimNpc actor)
                    display.Clear(native, actor);
        roomEmotes.Clear();
        observedEmotes = default;
        emoteLife = -1;
        emoteRevision = nextEmoteRead = nextEmoteRefresh = 0;
        emoteLinkWasUp = false;
    }

    private sealed class EmoteDisplay(Guid owner)
    {
        internal Guid Owner => owner;
        internal EmoteFrame Frame { get; private set; }
        private IBattleCharaProxy? shownOn;
        private RoomEmotes shown;
        private long expires;
        private long retryAt;
        private bool verifyHeld;
        private EmoteFrame? gesture;
        private long gestureUntil;

        internal void Accept(EmoteFrame frame, long now)
        {
            Frame = frame;
            expires = now + 3 * EmoteRefreshMs;
            verifyHeld = frame.Emotes.Held != default;
            if (frame.Emotes.Gesture == 0) return;
            gesture = frame;
            gestureUntil = now + GestureLifetimeMs;
        }

        internal void Tick(IRoomEmotes native, SimNpc actor, long now)
        {
            if (now > gestureUntil) gesture = null;
            if (actor.PacketSpawnPending || actor.Proxy is not { Exists: true, Slot: >= 0 } proxy ||
                actor.ExpectedPacketEntityId != proxy.EntityId)
            {
                shownOn = null;
                shown = default;
                return;
            }
            if (!ReferenceEquals(shownOn, proxy))
            {
                shownOn = proxy;
                shown = default;
            }
            var desired = now < expires ? Frame.Emotes.Held : default;
            if (desired == shown && gesture == null && !verifyHeld || now < retryAt || !actor.IsAlive() || proxy.IsCasting ||
                actor.IsForcedMoving || actor.ResurrectionActionLocked) return;
            ulong targetId = 0;
            if (gesture is { } cue)
            {
                if (cue.Target is not { } target) desired = desired with { Gesture = cue.Emotes.Gesture };
                else if (Plugin.Game.World.Party.Get(target) is { } other && other.LifeRevision == cue.TargetLife &&
                    other.IsAlive() && other.Proxy is { Exists: true })
                {
                    targetId = other.GameObjectId.Id;
                    desired = desired with { Gesture = cue.Emotes.Gesture };
                }
            }
            if (!native.TryShowEmotes(proxy.Slot, actor.ExpectedPacketEntityId, shown, desired, targetId))
            {
                retryAt = now + 100;
                return;
            }
            if (shown != desired.Held || desired.Gesture != 0)
                DiagnosticLog.Info($"[LAN] Emote shown rows={desired.Loop}/{desired.Pose}/{desired.Expression}/{desired.Gesture} drawn={desired.WeaponDrawn}");
            shown = desired.Held;
            verifyHeld = false;
            gesture = null;
        }

        internal void Clear(IRoomEmotes native, SimNpc actor)
        {
            if (shown != default && actor.IsAlive() && actor.LifeRevision == Frame.Life &&
                actor.Proxy is { Exists: true, Slot: >= 0 } proxy && ReferenceEquals(shownOn, proxy) &&
                proxy.EntityId == actor.ExpectedPacketEntityId)
                native.TryShowEmotes(proxy.Slot, actor.ExpectedPacketEntityId, shown, default, 0);
        }
    }
}
