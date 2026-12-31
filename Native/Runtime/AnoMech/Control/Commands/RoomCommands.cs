#nullable enable
using System;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private ControlOutcome ReopenRoomSetup()
    {
        if (!CanManageRooms || !Plugin.Multiplayer.ReopenSetup())
            throw new InvalidOperationException("请等待全队就位后，由房主开启场内调整。");
        return Changed("全队留在场内。调整完成后由房主点击「全队就位」。");
    }

    private ControlOutcome SetRoomProtection(MultiplayerManager room, bool enabled)
    {
        if (!room.SetMyProtection(enabled)) throw new InvalidOperationException("请先连接房间并选择自己的站位。");
        var message = enabled ? "自己和 AI 的无敌已开启" : "自己和 AI 的无敌已关闭";
        return Changed(room.IsHost ? message : "已向房主同步个人无敌设置。");
    }

    private ControlOutcome ChangeConnection(ControlCommand command)
    {
        var mp = Plugin.Multiplayer;
        if (mp == null || !CanManageRooms || mp.InSession != (command.action == "leaveRoom"))
            throw new InvalidOperationException("房间状态已变化。请在旅馆创建或加入房间。");
        if (command.action == "leaveRoom")
        {
            mp.LeaveSession();
            if (game.World.Map.IsInInstance) game.Leave();
            return new(true, "已退出房间。");
        }
        mp.SetRoomAlias(command.playerAlias);
        var options = command.roomOptions;
        if (command.action == "createRoom")
        {
            if (options?.address?.StartsWith(RoomOptions.LanPrefix, StringComparison.Ordinal) != true)
                throw new InvalidOperationException("请填写房主的 UU 或 Radmin 虚拟 IP。");
            if (mp.CreateRoom(options?.address, options?.port ?? 0, options?.portMapping) is { } error) throw new InvalidOperationException(error);
        }
        else if (LanInvite.TryParse(options?.invite, out var invite)) mp.JoinLan(invite!);
        else throw new InvalidOperationException(PracticeFault.Invite.Message);
        return new(true, "房间连接请求已提交。");
    }

    private ControlOutcome ChangeLobby(ControlCommand command)
    {
        var mp = Plugin.Multiplayer;
        if (!RoomLobbyReady(mp) && !CanChangeLiveRoom(mp, command.action))
            throw new InvalidOperationException("请等待房间连接就绪。");
        switch (command.action)
        {
            case "roomSelect": mp.SelectRoomScenario(command.roomOptions?.scenario ?? ""); break;
            case "roomAlias": mp.SetRoomAlias(command.playerAlias); break;
            case "roomJob": mp.SelectRoomJob(command.playerJob); break;
            case "roomSeat": SelectRoomSeat(mp, command.role); break;
            case "setPlayerAi":
                if (!MultiplayerManager.SupportsSeatAi(mp.TryResolveScenario()) ||
                    !mp.IsHost && mp.IsVersionMismatched(mp.Session.HostId) || !mp.SetDebugBotControlled(command.enabled))
                    throw new InvalidOperationException("当前无法调整自己的 AI 托管，请等待房间同步或开战。");
                break;
            case "roomStart" when mp.IsHost && startRoom != null:
                return StartRoom(mp, command, startRoom);
            case "roomStop" when mp.CanReturnToOpening && stopRoom != null:
                stopRoom();
                break;
            default: throw new InvalidOperationException("当前房间状态不支持此操作。");
        }
        return new(true, "已处理房间操作。");
    }

    private bool CanChangeLiveRoom(MultiplayerManager mp, string action) => action switch
    {
        "roomStop" => CanManageRooms && mp.CanReturnToOpening,
        "setPlayerAi" => CanManageRooms && mp.CanChangeLiveSeatAi,
        _ => false,
    };

    private static void SelectRoomSeat(MultiplayerManager mp, int role)
    {
        if (!mp.IsHost && mp.IsVersionMismatched(mp.Session.HostId)) throw new InvalidOperationException("请与房主使用同一版本。");
        if (role == -1) mp.ReleaseRole();
        else if (role is >= 0 and < 8 && !mp.Session.ClaimedBy.ContainsKey((PartyRole)role)) mp.ClaimRole((PartyRole)role);
        else throw new InvalidOperationException("该位置已经被占用。");
    }

    private static ControlOutcome StartRoom(MultiplayerManager mp, ControlCommand command, Action<string, DragonsongTarget[]?> start)
    {
        if (ProjectRoomDuty.FromWire(mp.Session.ScenarioIndex) is not { Listed: true } published ||
            published.Id != command.roomOptions?.scenario)
            throw new InvalidOperationException("副本已变化，请确认房间当前副本后再开始。");
        start(published.Id, published.Id.StartsWith("fru.", StringComparison.Ordinal) ? command.fruTargets : command.dragonsongTargets);
        if (mp.StartCheckFailureReason is { } failure) throw new InvalidOperationException(failure);
        return new(true, mp.IsRunning ? "正在进入副本…" : "正在检查全队入场条件…");
    }
}
