#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private static RoomSnapshot CaptureRoom(MultiplayerManager mp)
    {
        var roster = mp.InSession ? CaptureRoomRoster(mp.Session, mp.MyPeerId, id =>
            id == mp.MyPeerId ? !mp.IsConnected || mp.IsReconnecting :
            id == mp.Session.HostId ? mp.IsHostStale : mp.IsPeerStale(id)) : [];
        var selected = ProjectRoomDuty.FromWire(mp.Session.ScenarioIndex);
        var host = mp.InSession && mp.IsHost;
        return new()
        {
            savedAlias = Plugin.Config.SavedRoomAlias,
            state = RoomState(mp),
            selectedJob = mp.RoomJob,
            mySeat = (int?)mp.MyClaimedRole ?? -1,
            availableSeats = mp.InSession ? Enumerable.Range(0, 8).Where(i => !mp.Session.ClaimedBy.ContainsKey((PartyRole)i)).ToArray() : [],
            scenarios = host ? RoomIds : [],
            scenarioTitles = host ? RoomTitles : [],
            selectedScenario = selected?.Id,
            selectedDuty = selected?.Title,
            roomPhase = mp.Session.RoomPhase,
            startFailure = mp.StartCheckFailureReason,
            detail = RoomDetail(mp),
            host = host,
            invite = mp.FullInvite ?? "",
            mappingDetail = mp.RoomMappingDetail,
            lobbyLocked = mp.InSession && mp.LobbyLocked,
            roster = roster,
            members = roster.Select(member => member.ai ? member.alias + " · 托管" : member.alias).ToArray(),
        };
    }

    private static string RoomState(MultiplayerManager mp)
    {
        if (!mp.InSession) return "idle";
        if (mp.IsHostConnecting || mp.PreparingRoomMapping) return "creating";
        if (mp.IsReconnecting) return "reconnecting";
        if (!mp.IsHost && !mp.EverHeardFromHost) return "joining";
        if (!mp.IsConnected) return "disconnected";
        return mp.IsRunning ? "running" : "lobby";
    }

    private ActorSnapshot CaptureActor(SimCharacter actor, MultiplayerManager? mp, bool ready)
    {
        var proxy = actor.Proxy!;
        var position = game.World.Coordinates.ToLocal(proxy.Position);
        var lan = ready && mp is { IsLan: true, IsRunning: true };
        var roomSeat = lan && actor is ISimPartyMember;
        var health = proxy.Health;
        return new()
        {
            id = Id(actor),
            name = ActorName(actor),
            kind = ActorKind(actor, mp),
            classJob = actor is SimNetworkPuppet remote ? remote.ClassJob : proxy.ClassJob,
            role = actor is ISimPartyMember member ? (int)member.Role : -1,
            x = position.X,
            y = position.Y,
            z = position.Z,
            rotation = proxy.Rotation,
            hp = health,
            maxHp = proxy.MaxHealth,
            shieldHp = roomSeat ? actor.ConfirmedShieldHp : 0,
            shieldPercent = roomSeat && proxy is ICombatShieldReadback hud && hud.ReadCombatShieldPercent() is { } percent ? percent : -1,
            targetSignMask = lan ? mp!.ObservedSignMask(proxy.GameObjectId.Id) : -1,
            statusIds = roomSeat && proxy is ICombatStatusReadback statuses
                ? statuses.ReadCombatStatuses()?.Take(60).Select(s => s.StatusId).ToArray() : null,
            alive = !actor.Dead && health > 0,
            castActionId = proxy.IsCasting ? proxy.CastActionId : 0,
            aiEnabled = actor is SimPartyNpc { AiEnabled: true } or SimNetworkPuppet { BotDriven: true },
        };
    }

    // Never fall back to a native character name for a network seat.
    private static string ActorName(SimCharacter actor) => actor switch
    {
        SimNetworkPuppet peer => peer.DisplayName,
        SimEnemy enemy => enemy.DisplayName,
        SimPartyNpc bot => bot.DisplayName,
        _ => Plugin.Presentation?.Alias is { Length: > 0 } alias ? alias : "Player",
    };

    private static string ActorKind(SimCharacter actor, MultiplayerManager? mp) => actor switch
    {
        SimPlayer => "player",
        SimNetworkPuppet => "peer",
        SimPartyNpc seat when mp is { InSession: true, IsHost: true } && mp.Session.ClaimedBy.ContainsKey(seat.Role) => "peer",
        SimPartyNpc => "bot",
        _ => "enemy",
    };
}
