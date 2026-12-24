using System;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.ActionLab;
using Dalamud.Bindings.ImGui;
using Moniqi.Control.Protocol;
using Starlit.Hall;

namespace AnoMech.Windows;

public sealed partial class ClientBridgeWindow
{
    private enum LobbyPage { Practice, Hall, Rooms }
    private LobbyPage lobbyPage;
    private string lobbyDutyId = "", roomAlias = "", roomInvite = "";
    private static readonly string[] RoomSeats = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];

    internal void OpenRooms()
    {
        lobbyPage = LobbyPage.Rooms;
        IsOpen = true;
        BringToFront();
    }

    internal void ClearOnLogout()
    {
        pending = null;
        notice = confirm = null;
        lobbyDutyId = "";
        ResetLobby();
    }

    private void ResetLobby()
    {
        lobbyPage = LobbyPage.Practice;
        roomAlias = roomInvite = "";
        if (confirm == "leaveRoom") confirm = null;
    }

    private void DrawLobby(GameRuntimeControlAdapter controls, MultiplayerManager mp, bool busy)
    {
        if (mp.InSession)
        {
            // A room opened on the desktop owns the same panel, including while connecting.
            lobbyPage = LobbyPage.Rooms;
            roomAlias = roomInvite = "";
            DrawRoom(controls, mp, busy);
            return;
        }

        var atInn = controls.AtPracticeInn;
        ImGui.AlignTextToFramePadding();
        if (lobbyPage == LobbyPage.Practice)
        {
            ImGui.TextColored(Gold, "选择副本");
            if (Plugin.ObjectTable.LocalPlayer is { } player)
            {
                ImGui.SameLine();
                ImGui.TextColored(Quiet, $"·  {player.ClassJob.ValueNullable?.Name.ExtractText()}  Lv.{player.Level}");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("使用当前职业入场。配装和小队设置可在桌面控制台调整。");
            }
        }
        else
        {
            ImGui.TextColored(Gold, lobbyPage == LobbyPage.Hall ? "游戏大厅" : "联机房间");
            if (HeaderButton("返回")) ResetLobby();
        }
        ImGui.Separator();
        if (!atInn) ImGui.TextDisabled("请进入旅馆房间，等待场地就绪。");
        ImGui.BeginDisabled(busy);
        switch (lobbyPage)
        {
            case LobbyPage.Practice:
                DrawDutyPicker(controls, atInn, busy);
                break;
            case LobbyPage.Hall:
                if (HallFeatures.ActionLabEnabled && Button("lab", PracticeIcon.Duty, "进入动作练习场", Width,
                    "使用当前 100 级战斗职业，入场后选择练招、对练或肉鸽冒险。", !atInn, Primary))
                    Send("enter", dutyId: ActionLabDuty.Id);
                if (plugin.Cards is { } cards && Button("ddz", PracticeIcon.Party, "斗地主 · 单人开桌", Width,
                    "与两名电脑牌友对局。联机开桌请使用桌面游戏大厅。", !atInn || !controls.CanVisitCardRoom))
                    cards.Enqueue("");
                if (plugin.Cards == null && !HallFeatures.ActionLabEnabled)
                    ImGui.TextWrapped("请使用橙月登录后进入斗地主牌室。");
                break;
            case LobbyPage.Rooms:
                DrawRoomSetup(controls, mp);
                break;
        }
        ImGui.EndDisabled();
    }

    private void DrawDutyPicker(GameRuntimeControlAdapter controls, bool atInn, bool busy)
    {
        var choices = controls.PanelDuties;
        var index = Math.Max(0, Array.FindIndex(choices, d => d.Id == lobbyDutyId));
        var empty = choices.Length == 0;
        ImGui.BeginDisabled(empty);
        ImGui.SetNextItemWidth(Width);
        if (ImGui.BeginCombo("##lobby-duty", empty ? "暂无可用副本" : choices[index].Name))
        {
            for (var i = 0; i < choices.Length; i++)
            {
                if (ImGui.Selectable(choices[i].Name, i == index)) lobbyDutyId = choices[i].Id;
                if (i == index) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (Button("enter", PracticeIcon.Duty, busy ? "正在处理…" : "进入副本", Width,
            "入场后选择练习起点或木人配置。", empty || !atInn, Primary))
            Send("enter", dutyId: choices[index].Id);
        var half = Half;
        if (Button("hall", PracticeIcon.Victory, "游戏大厅", half, "查看可用的小游戏。"))
            lobbyPage = LobbyPage.Hall;
        ImGui.SameLine();
        if (Button("rooms", PracticeIcon.Party, "联机房间", half, "创建普通房间或使用 6 位邀请码加入。"))
            lobbyPage = LobbyPage.Rooms;
    }

    private void DrawRoomSetup(GameRuntimeControlAdapter controls, MultiplayerManager mp)
    {
        ImGui.SetNextItemWidth(Width);
        ImGui.InputTextWithHint("##room-alias", "联机昵称（留空随机）", ref roomAlias, 128);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("昵称对队友可见，请勿填写真实游戏 ID。");
        ImGui.SetNextItemWidth(Width);
        ImGui.InputTextWithHint("##room-invite", "6 位邀请码（加入时填写）", ref roomInvite, 64,
            ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.Password);
        var alias = roomAlias.Trim();
        var validName = alias.Length == 0 || PracticePresentation.IsValidAlias(alias);
        var validCode = RoomInvite.TryRelayCode(roomInvite, out var code);
        var disabled = !controls.CanManageRooms || !validName;
        var half = Half;
        if (Button("room-create", PracticeIcon.Party, "创建房间", half, "通过内置第三方中继创建普通房间。", disabled))
            Send(new ControlCommand { action = "createRoom", playerAlias = alias,
                roomOptions = new() { address = RoomOptions.BuiltInRelay } });
        ImGui.SameLine();
        if (Button("room-join", PracticeIcon.Ready, "加入房间", half, "输入房主提供的 6 位邀请码。直连请用桌面控制台。",
            disabled || !validCode, Primary))
            Send(new ControlCommand { action = "joinRoom", playerAlias = alias, roomOptions = new() { invite = code } });
        if (!validName) ImGui.TextWrapped("昵称限 31 个 UTF-8 字节，可用汉字、字母、数字、空格和间隔符。");
        else if (!validCode && code.Length >= 6) ImGui.TextWrapped("请检查 6 位邀请码。直连请用桌面控制台。");
        else ImGui.TextDisabled("普通房间通过第三方中继连接。");
        if (GameRuntimeControlAdapter.RoomDetail(mp) is { Length: > 0 } detail) ImGui.TextWrapped(detail);
    }

    private static bool RoomConnecting(MultiplayerManager mp) =>
        mp.IsHostConnecting || mp.PreparingRoomMapping || !mp.IsHost && !mp.EverHeardFromHost;

    private void DrawRoom(GameRuntimeControlAdapter controls, MultiplayerManager mp, bool busy)
    {
        var connecting = RoomConnecting(mp);
        var connected = !connecting && mp.IsConnected && !mp.IsReconnecting;
        var state = mp.IsReconnecting ? "正在重连…" : connecting ? mp.IsHost ? "正在创建房间…" : "正在加入房间…" :
            !mp.IsConnected ? "房间已断开" : mp.IsRunning ? "正在入场…" : mp.LobbyLocked ? "正在检查全队…" : "联机房间";
        ImGui.TextColored(Gold, state);
        if (connected && !mp.LobbyLocked)
        {
            ImGui.SameLine();
            ImGui.TextColored(Quiet, $"·  {(mp.IsHost ? "房主" : "队员")}  ·  {mp.Session.ClaimedBy.Count}/{mp.Session.Names.Count} 人已就座");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"我的联机昵称  ·  {mp.OwnRoomName}\n未占用的站位由 AI 补齐。");
        }
        ImGui.Separator();
        ImGui.BeginDisabled(busy || !controls.CanManageRooms);
        if (confirm == "leaveRoom") ConfirmAction(true, mp.IsHost);
        else
        {
            if (connected && !mp.LobbyLocked)
            {
                ImGui.BeginDisabled(!controls.RoomLobbyReady(mp));
                DrawRoomSelection(mp);
                ImGui.EndDisabled();
            }
            if (GameRuntimeControlAdapter.RoomDetail(mp) is { Length: > 0 } detail) ImGui.TextWrapped(detail);
            var half = Half;
            if (connected && mp.IsHost && RoomInvite.TryRelayCode(mp.FullInvite, out var invite))
            {
                if (Button("room-copy", PracticeIcon.Party, "复制邀请码", half, "仅将 6 位邀请码私发给可信队友。"))
                {
                    ImGui.SetClipboardText(invite);
                    Notice("邀请码已复制。");
                }
                ImGui.SameLine();
            }
            var label = connecting ? "取消连接" : mp.IsHost ? "解散房间" : "离开房间";
            if (Button("room-leave", PracticeIcon.Leave, label, Width, connecting ? "取消本次连接。" : "点击后需要再次确认。"))
            {
                if (connecting) Send("leaveRoom");
                else confirm = "leaveRoom";
            }
        }
        ImGui.EndDisabled();
    }

    private static string RoomTitle(ProjectRoomDuty duty)
    {
        // Keep the phase visible in the narrow preview. The tooltip carries the full catalog title.
        var level = duty.Title.IndexOf(" (Lv.", StringComparison.Ordinal);
        return (level < 0 ? duty.Title : duty.Title[..level]).Replace("绝境战", "");
    }

    private void DrawRoomSelection(MultiplayerManager mp)
    {
        var selected = ProjectRoomDuty.FromWire(mp.Session.ScenarioIndex);
        if (mp.IsHost)
        {
            ImGui.SetNextItemWidth(Width);
            if (ImGui.BeginCombo("##room-duty", selected == null ? "选择副本和起点…" : RoomTitle(selected)))
            {
                foreach (var option in ProjectRoomDuty.ListedDuties)
                {
                    if (ImGui.Selectable(RoomTitle(option) + "###" + option.Id, option == selected) && option != selected)
                        Send(new ControlCommand { action = "roomSelect", roomOptions = new() { scenario = option.Id } });
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(option.Title);
                    if (option == selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(selected?.Title ?? "选择后自动同步给全队。");
        }
        else ImGui.TextWrapped(selected?.Title ?? "等待房主选择副本。");

        var seat = mp.MyClaimedRole;
        ImGui.SetNextItemWidth(Width);
        if (ImGui.BeginCombo("##room-seat", seat.HasValue ? "我的站位  ·  " + RoomSeats[(int)seat.Value] : "选择我的站位…"))
        {
            for (var i = 0; i < RoomSeats.Length; i++)
            {
                var mine = seat == (PartyRole)i;
                var taken = !mine && mp.Session.ClaimedBy.ContainsKey((PartyRole)i);
                ImGui.BeginDisabled(taken);
                if (ImGui.Selectable(RoomSeats[i] + (taken ? "  ·  已占用" : ""), mine) && !mine && !taken)
                    Send(new ControlCommand { action = "roomSeat", role = i });
                ImGui.EndDisabled();
                if (mine) ImGui.SetItemDefaultFocus();
            }
            if (seat.HasValue && ImGui.Selectable("释放站位")) Send(new ControlCommand { action = "roomSeat", role = -1 });
            ImGui.EndCombo();
        }
        if (mp.IsHost)
        {
            var waiting = mp.Session.ClaimedBy.Count < mp.Session.Names.Count;
            if (Button("room-start", PracticeIcon.Ready, waiting ? "等待全员就座" : "全队入场", Width,
                "房间内所有玩家选好站位后，由房主带队入场。空位由 AI 补齐。",
                waiting || !seat.HasValue || selected?.Listed != true, Primary))
                Send(new ControlCommand { action = "roomStart", roomOptions = new() { scenario = selected!.Id } });
        }
        else if (seat.HasValue) ImGui.TextDisabled("已就座，等待房主带队入场。");
    }
}
