using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Implementations;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AnoMech.Windows;

// The multiplayer parts of the main window: the setup screen it switches to, the session strip
// under the scenario header, and the session's Start button and scenario settings.
internal sealed class MultiplayerUi
{
    internal static readonly Vector4 GoodColor = new(0.4f, 0.9f, 0.4f, 1f);
    internal static readonly Vector4 WarnColor = new(1f, 0.7f, 0.3f, 1f);
    internal static readonly Vector4 BadColor = new(1f, 0.4f, 0.4f, 1f);
    internal static readonly Vector4 MutedColor = new(0.6f, 0.6f, 0.6f, 1f);
    private static readonly Vector4 CodeColor = new(1f, 0.85f, 0.3f, 1f);
    private bool showRoomGuide;
    private string inviteText = "";
    private string virtualIp = "";
    private const string LockedWhileRunning = "Locked while the fight is running -- changes apply to the next start.";

    private readonly Plugin plugin;
    private readonly MultiplayerManager mp;
    private string? embeddedError;

    internal MultiplayerUi(Plugin plugin)
    {
        this.plugin = plugin;
        mp = Plugin.Multiplayer;
    }

    // ---- Setup screen ---------------------------------------------------------------------

    internal void DrawSetupScreen(Action back, bool roomsOnly)
    {
        if (ImGui.Button("返回")) back();
        ImGui.SameLine();
        ImGui.TextUnformatted("联机房间");
        ImGui.Separator();

        if (!Plugin.ClientState.IsLoggedIn || Plugin.Game.Zone != null || !ZoneControl.IsInInn())
        {
            ImGui.TextWrapped("请先回到旅馆，再创建或加入房间。");
            return;
        }
        ImGui.InputTextWithHint("##roomHostIp", "房主虚拟 IP（UU 或 Radmin）", ref virtualIp, 32);
        ImGui.TextWrapped("从 UU 的「复制 IP 地址」或 Radmin 窗口复制。同机双开可填 127.0.0.1。");
        ImGui.BeginDisabled(virtualIp.Trim().Length == 0);
        if (ImGui.Button("创建房间"))
        {
            mp.SetRoomAlias(null);
            embeddedError = mp.CreateRoom(Moniqi.Control.Protocol.RoomOptions.LanPrefix + virtualIp.Trim(), 0);
        }
        ImGui.EndDisabled();
        ImGui.Separator();
        ImGui.InputTextWithHint("##roomInvite", "粘贴小队密钥", ref inviteText, 256, ImGuiInputTextFlags.Password);
        ImGui.SameLine();
        if (ImGui.Button("加入房间"))
        {
            if (LanInvite.TryParse(inviteText, out var invite))
            {
                mp.SetRoomAlias(null);
                embeddedError = null;
                mp.JoinLan(invite!);
                inviteText = "";
            }
            else embeddedError = Moniqi.Control.Protocol.RoomGuide.KeyHint;
        }
        if ((embeddedError ?? mp.ConnectionError ?? mp.SessionEndReason) is { } message) ImGui.TextColored(BadColor, message);
        ClientBridgeWindow.DrawRoomGuide(ref showRoomGuide);
    }
    // ---- Session strip --------------------------------------------------------------------

    internal void DrawSessionStrip(PartyPanelWindow partyPanel)
    {
        ImGui.AlignTextToFramePadding();
        DrawConnectionDot();
        ImGui.SameLine();

        var joining = !mp.IsHost && !mp.EverHeardFromHost;
        if (mp.IsHostConnecting || joining)
        {
            ImGui.TextUnformatted(mp.IsHostConnecting ? "正在创建房间…" : $"正在加入房间 · {JoinProgress()}");
            ImGui.SameLine();
            if (StripButton("取消")) LeaveSession();
            return;
        }

        if (mp.IsHost)
        {
            ImGui.TextUnformatted("房主");
            ImGui.SameLine();
            if (mp.FullInvite is { } invite)
            {
                if (StripButton("复制小队密钥")) ImGui.SetClipboardText(invite);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("小队密钥请只私发给可信队友。");
            }
            else ImGui.TextColored(WarnColor, "暂停分享");
        }
        else
        {
            ImGui.TextUnformatted($"房主 {mp.Session.NameOf(mp.Session.HostId)}");
        }

        ImGui.SameLine();
        if (StripButton($"队伍 {mp.Session.Names.Count}/8###partyToggle")) partyPanel.ToggleRequested();

        if (mp.Embedded.IsRunning)
        {
            ImGui.SameLine();
            ImGui.TextColored(GoodColor, $"Server :{mp.Embedded.Port}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Running the server on this PC (port {mp.Embedded.Port}). It stops when you leave.");
        }

        ImGui.SameLine();
        MainWindow.PushSemanticColors(MainWindow.StopColor);
        if (StripButton(mp.IsHost ? "解散房间###leave-session" : "离开房间###leave-session")) LeaveSession();
        MainWindow.PopSemanticColors();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(mp.IsHost
                ? "End the session for everyone and go back to solo play."
                : "Leave the session and go back to solo play. Mid-fight this ends the run for everyone.");
    }

    // Where the join is, and how long until it gives up.
    private string JoinProgress()
    {
        var step = mp.IsReconnecting ? "正在重连房主"
            : mp.IsWaitingForHost ? "等待房主确认"
            : "正在连接房主";
        return $"{step}... ({mp.JoinElapsedSeconds:F0}/{MultiplayerManager.JoinDeadlineSeconds:F0}s)";
    }

    // One fixed height for every strip button, whatever styling each pushes.
    private static bool StripButton(string label) =>
        ImGui.Button(label, new Vector2(0f, ImGui.GetFrameHeight()));

    private void DrawConnectionDot()
    {
        Vector4 color;
        string tooltip;
        if (mp.IsConnected)
        {
            color = mp.IsEncrypted ? GoodColor : WarnColor;
            tooltip = mp.IsLan ? "局域网直连 · TLS 加密" : mp.IsEncrypted ? "已加密" : "未加密";
        }
        else if (mp.IsReconnecting)
        {
            color = WarnColor;
            tooltip = $"正在重连房主，已尝试 {mp.ReconnectAttempt} 次。";
        }
        else if (mp.IsHostConnecting || (!mp.IsHost && !mp.EverHeardFromHost))
        {
            color = MutedColor;
            tooltip = "Connecting...";
        }
        else
        {
            color = BadColor;
            tooltip = "Not connected to the server.";
        }
        if (!mp.IsConnected && mp.ConnectionError is { } err) tooltip += $"\nLast error: {err}";

        ImGui.TextColored(color, "●");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
    }

    internal void LeaveSession()
    {
        mp.LeaveSession();
        // Leave() assumes a zone was entered.
        if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
    }

    // ---- Start ----------------------------------------------------------------------------

    internal void DrawStartButton(Vector2 size, ScenarioSelection? selection)
    {
        if (!mp.IsHost)
        {
            ImGui.BeginDisabled();
            ImGui.Button("Waiting for host###start", size);
            ImGui.EndDisabled();
            return;
        }

        var blocked = StartBlockedReason(mp, selection);
        ImGui.BeginDisabled(blocked != null);
        MainWindow.PushSemanticColors(MainWindow.StartColor);
        if (ImGui.Button($"{(mp.StartWaitingOn != null || mp.IsStartCheckPending ? "Waiting to start..." : "Start")}###start", size))
            mp.StartScenario(selection);
        MainWindow.PopSemanticColors();
        ImGui.EndDisabled();
        if (blocked != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(blocked);
    }

    // Warnings and errors, between the session strip and Start.
    internal void DrawSessionMessages(ScenarioSelection? selection)
    {
        if (mp.IsHostConnecting) return;
        if (!mp.IsHost && !mp.EverHeardFromHost)
        {
            if (mp.ConnectionError is { } joinError) ImGui.TextColored(WarnColor, $"Last attempt: {joinError}");
            return;
        }

        if (!mp.IsConnected)
        {
            ImGui.TextColored(mp.IsReconnecting ? WarnColor : BadColor, mp.IsReconnecting
                ? $"⚠ Reconnecting to the server... (attempt {mp.ReconnectAttempt})"
                : "⚠ Not connected to the server.");
            if (mp.ConnectionError is { } err) ImGui.TextColored(BadColor, $"Last error: {err}");
        }

        // Shown with both checksums rather than as a silently rejected Claim.
        if (!mp.IsHost && mp.IsVersionMismatched(mp.Session.HostId))
        {
            var hostBuild = mp.Session.Builds.GetValueOrDefault(mp.Session.HostId);
            ImGui.TextColored(WarnColor, "⚠ Different AnoMech build than the host -- update before taking a seat.");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Yours: {PluginBuildInfo.Version} ({PluginBuildInfo.ShortChecksum})\nHost: {hostBuild?.Version ?? "?"} ({hostBuild?.ShortChecksum ?? "?"})");
        }

        if (mp.IsHost)
        {
            if (mp.IsStartCheckPending)
                ImGui.TextColored(CodeColor, "Checking everyone's ready...");
            else if (mp.StartWaitingOn is { } waitingOn)
                ImGui.TextColored(CodeColor, $"Waiting for {waitingOn} to settle...");
            else if (mp.StartCheckFailureReason is { } startFail)
                ImGui.TextColored(BadColor, startFail);
            else if (mp.IsConnected && StartBlockedReason(mp, selection) is { } blocked && !mp.Session.Started)
                ImGui.TextColored(WarnColor, $"⚠ {blocked}");
            else if (OwnStartRefusal() is { } own)
                ImGui.TextColored(WarnColor, own);
            else if (mp.RunEndReason is { } runEnd)
                ImGui.TextColored(WarnColor, $"Last run ended: {runEnd}");
        }
        else if (OwnStartRefusal() is { } own)
        {
            ImGui.TextColored(WarnColor, own);
        }
        else if (mp.RunEndReason is { } runEnd)
        {
            ImGui.TextColored(WarnColor, $"Last run ended: {runEnd}");
        }
    }

    // What keeps this client out of a run, shown before anyone presses Start; a settle passes by itself.
    private string? OwnStartRefusal()
        => mp.IsConnected && !mp.Session.Started && ZoneControl.StartBlockedReason(out var settling) is { } blocked && settling == null
            ? $"⚠ You can't start a run yet: {blocked}."
            : null;

    internal static string? StartBlockedReason(MultiplayerManager mp, ScenarioSelection? selection)
    {
        if (!mp.IsConnected) return "Not connected to the server.";
        if (selection is not { Scenario: { } scenario } || !mp.CanHost(scenario))
            return "Select a multiplayer-supported scenario.";
        if (selection.Strat is null) return "No strat available for the selected scenario/region.";
        var conflicts = scenario.SettingsConflicts;
        if (conflicts.Count > 0)
            return $"The fight can't produce these settings together:\n{string.Join("\n", conflicts)}";
        if (mp.Session.ClaimedBy.Values.Any(mp.IsVersionMismatched))
            return "A player is on a different plugin build -- everyone needs to match.";
        if (mp.MyClaimedRole == null) return "请先在控制台锁定自己的位置。";
        // A connected person without a seat would be left behind at Start.
        var seated = mp.Session.ClaimedBy.Values.ToHashSet();
        if (mp.Session.Names.Keys.FirstOrDefault(id => !seated.Contains(id)) is var unseated && unseated != Guid.Empty)
            return $"{mp.Session.NameOf(unseated)} 尚未选择队伍位置。";
        return null;
    }

    // ---- Scenario settings ----------------------------------------------------------------

    // The host edits the scenario as in solo play; everyone else sees what the host forced.
    // Speed is deliberately absent: a session always runs at 1x.
    internal void DrawScenarioSettings(IScenario scenario)
    {
        if (!mp.IsHost)
        {
            var lines = mp.Session.ScenarioSettings;
            ImGui.TextDisabled(lines.Count == 0 ? "Set by the host -- everything random." : "Set by the host:");
            foreach (var line in lines) ImGui.BulletText(line);
            return;
        }
        if (!mp.CanHost(scenario))
        {
            ImGui.TextDisabled("This scenario doesn't support multiplayer.");
            return;
        }
        ImGui.BeginGroup();
        ImGui.BeginDisabled(mp.Session.Started);
        scenario.DrawSettings();
        ImGui.EndDisabled();
        ImGui.EndGroup();
        if (mp.Session.Started && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(LockedWhileRunning);
        DrawAssignMechanicsButton(scenario, mp.Session.Started, LockedWhileRunning);
        scenario.DrawMultiplayerSettings();
    }

    private const string MechanicsPopupId = "Mechanics###AnoMechAssignMechanics";

    // The mechanic a given player carries (a number, an Accretion, a tether) is a different
    // question from the fight-wide rolls, so it gets its own dialog.
    private static void DrawAssignMechanicsButton(IScenario scenario, bool locked, string lockedReason)
    {
        if (!scenario.HasPerPlayerSettings) return;
        ImGui.BeginDisabled(locked);
        if (ImGui.Button("Assign specific mechanics to players")) ImGui.OpenPopup(MechanicsPopupId);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(locked
                ? lockedReason
                : $"Choose which mechanic each player gets in {scenario.Name}. Anyone left on Auto gets the fight's own roll.");

        if (!ImGui.BeginPopup(MechanicsPopupId)) return;
        ImGui.TextUnformatted($"{scenario.Name}: mechanics per player");
        ImGui.TextDisabled(PerRole.SeatsActive
            ? "Pick a seat, then what that player gets. Anyone left on Auto gets the fight's own roll."
            : "Yours only. Anything left on Auto gets the fight's own roll.");
        ImGui.Separator();
        scenario.DrawPerPlayerSettings();
        ImGui.Separator();
        if (ImGui.Button("Done")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
}
