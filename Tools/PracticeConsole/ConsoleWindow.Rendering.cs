using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private void ObserveRun(RuntimeSnapshot snapshot)
        {
            if (lastRuntime != snapshot.runtimeId) lastRun = displayedRun = null;
            lastRuntime = snapshot.runtimeId;
            var run = snapshot.lastRun;
            if (run == null) return;
            RecordHistoricalRun(run);
            bool moreLogs = lastRun != null && lastRun.runId == run.runId && (lastRun.logs?.Length ?? 0) < (run.logs?.Length ?? 0);
            if (lastRun != null && run.rows?.Length != Seats.Length && !moreLogs) return;
            lastRun = run;
            RememberLogRun(run);
        }

        private void RenderConnection(ControlClientView view, PracticeDisplay display)
        {
            bool readOnly = connectedGamePid != 0;
            Connection.Content = display.ConnectionText(readOnly);
            TataruOnlineDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(display.ConnectionColor(readOnly)));
            var installedPluginBuild = InstalledFor(ConnectedChannel)?.pluginBuildId;
            if (current != null && view.State == "connected" && !string.IsNullOrEmpty(installedPluginBuild))
            {
                bool matches = string.Equals(current.pluginBuildId, installedPluginBuild, StringComparison.OrdinalIgnoreCase);
                if (!matches && !string.IsNullOrEmpty(current.pluginBuildId)) Connection.Content += " · 待重载";
                var framework = current.practiceFramework == "soil" || current.practiceFramework == "blue" ? ChannelName(ConnectedChannel) + " · " : "";
                Connection.ToolTip = framework + (matches ? "已加载当前安装的练习插件。" : "可在卫月中重载「塔塔露帮手」插件。");
            }
            else Connection.ToolTip = view.State == "error" ? view.Message : null;
        }

        private void EnableEdenPracticeOnce(ControlClientView view)
        {
            if (settings.edenAutoEnabled || !view.Can("setPracticeOptions") || current?.practiceOptions == null) return;
            settings.edenAutoEnabled = true;
            Save();
            if (current.practiceOptions.edenFullPractice) return;
            var draft = current.practiceOptions.Copy();
            draft.edenFullPractice = true;
            client.Submit(new ControlCommand { action = "setPracticeOptions", practiceOptions = draft });
        }

        private void RenderLocalSelection(ControlClientView view, RuntimeSnapshot connectedSnapshot)
        {
            var followRuntime = entrySelection.Observe(connectedSnapshot);
            Options(Duty, (current?.duties ?? new DutyInfo[0]).Where(x => x.available && x.id != "uwu" &&
                (x.id != "actionlab" || Starlit.Hall.HallFeatures.ActionLabEnabled)).Select(x => new Option(x.id, CleanDutyLabel(x))), current?.dutyId, followRuntime);
            UpdateDutyBanner();
            UpdatePhases(followRuntime);

            var jobs = current?.practiceJob?.supportedJobs ?? new PracticeJobOption[0];
            string duty = Id(Duty);
            var edenCombat = duty == "umad" || duty == "fru" && Id(Phase)?.StartsWith("FruEncounterScenario", StringComparison.Ordinal) == true;
            RenderFormation(view, edenCombat);
            Options(Job, jobs.Where(j => j.available && (!edenCombat || j.level == 100) &&
                    (current?.dutyId != "top" || j.level == 90) && (current?.dutyId != "tea" || j.level == 80))
                .Select(j => new Option(j.jobId + "/" + j.level, j.name, j.jobId)),
                current?.practiceJob?.effectiveJob + "/" + current?.practiceJob?.effectiveLevel);

            bool preparingSummoner = !RoomDisplay.InRoom(current) && (current?.state == "offline" || current?.state == "ready") &&
                duty is "dragonsong" or "fru" or "umad" or "top" or "tea" or "training" or "actionlab" &&
                (Id(Job)?.StartsWith("27/", StringComparison.Ordinal) == true || current?.practiceJob?.effectiveJob == 27);
            SummonerEntryHint.Visibility = preparingSummoner ? Visibility.Visible : Visibility.Collapsed;
            if (preparingSummoner)
                SummonerEntryHint.Text = "召唤师进场或场内施放「宝石兽召唤」后自动同步巴哈/三神循环。";

            bool fixedDps = current?.capabilities?.Contains("party.fixedDpsSeats") == true;
            Options(Role, new[] { new Option("-1", "自动分配") }.Concat(Seats.Select((s, i) => new Option(i.ToString(), s)).Skip(fixedDps ? 4 : 0)), current?.playerRoleOverride.ToString());
        }

        private void RenderPracticeCommands(ControlClientView view, PracticeDisplay display)
        {
            bool active = current?.dutyId == Id(Duty) && !string.IsNullOrEmpty(Id(Duty));
            bool ready = current?.state == "ready";
            bool running = current?.state == "running" || current?.state == "paused";
            bool inInn = current?.state == "offline";
            Enter.IsEnabled = view.Can("enter") && inInn && Id(Duty) != null;
            Start.IsEnabled = view.Can("start") && active && ready && Id(Phase) != null;
            Jump.IsEnabled = view.Can("jump") && active && (ready || running) && Id(Phase) != null;
            Restart.IsEnabled = view.Can("restart") && active && running;
            RerollRestart.IsEnabled = active && ((running && (view.Can("restart") || view.Can("jump"))) || (ready && view.Can("start") && Id(Phase) != null));
            ResetRun.IsEnabled = view.Can("reset") && active && (running || display.WaitingForPull || display.CountingDown);
            Leave.IsEnabled = view.Can("leave") && current != null && !inInn;

            var primaryStyle = (Style)FindResource("PrimaryButton");
            var normalStyle = (Style)FindResource(typeof(Button));
            Enter.Style = inInn ? primaryStyle : normalStyle;
            Start.Style = !inInn ? primaryStyle : normalStyle;

            SetJob.IsEnabled = (view.Can("setPracticeJob") || view.Can("equipPracticeGearset")) && Id(Job) != null;
            SetJob.Content = inInn ? "装备 100 级套装" : "切换职业";
            SetRole.IsEnabled = view.Can("setPlayerRole");
            ApplyLook.IsEnabled = view.Can("setPresentation");
        }

        private void SyncAppearance()
        {
            if (current != null && (current.room == null || current.room.state == "idle") && !string.IsNullOrEmpty(current.playerAlias))
            {
                bool first = appearanceRuntime != current.runtimeId;
                if (first || appliedAlias != current.playerAlias)
                {
                    if (!Alias.IsKeyboardFocusWithin && (!first || string.IsNullOrEmpty(settings.alias) || settings.alias == "冒险者"))
                        Alias.Text = current.playerAlias;
                    appliedAlias = current.playerAlias;
                }
                if (first || appliedOutfit != current.jobOutfit)
                {
                    Outfit.IsChecked = current.jobOutfit;
                    appliedOutfit = current.jobOutfit;
                }
                appearanceRuntime = current.runtimeId;
            }
            if (current == null) appearanceRuntime = null;
        }

        private void RenderNotice(ControlClientView view, PracticeDisplay display)
        {
            LookState.Text = current == null || RoomDisplay.InRoom(current) ? ""
                : !view.Can("setPresentation") && current.state == "ready" && string.IsNullOrEmpty(current.outfitStatus) ? "当前插件版本未启用外观设置。"
                : string.Join(" · ", new[] { current.playerAlias, current.outfitStatus }.Where(s => !string.IsNullOrEmpty(s)));

            var receipt = view.Receipts?.LastOrDefault();
            if (receipt != null && noticeId != receipt.commandId + receipt.status)
            {
                noticeId = receipt.commandId + receipt.status;
                if (receipt.status == "failed" || receipt.status == "rejected" || receipt.status == "unknown")
                {
                    var tag = PracticeFault.Prefix(receipt.message);
                    var fault = receipt.status == "unknown" ? PracticeFault.Unconfirmed :
                        tag ?? (receipt.status == "rejected" ? PracticeFault.Rejected : PracticeFault.ForCommand(receipt.action));
                    if (current?.diagnostic?.code != fault.Code) RememberError(fault);
                    Notice.Text = receipt.status == "unknown" ? fault.Message : tag != null ? receipt.message : fault.WithDetail(receipt.message);
                }
                else Notice.Text = receipt.status == "completed"
                    ? (string.IsNullOrWhiteSpace(receipt.message) ? "已完成。" : receipt.message) : "处理中…";
            }
            else if (display.CompatibilityOnly || current?.state == "unavailable") Notice.Text = PracticeLoadDiagnostic.Explain(current.blockReason);
            else if (display.Starting) Notice.Text = "已连接塔塔露帮手 " + current.pluginVersion;
            else if (current == null && practiceLoadFailure != null) Notice.Text = practiceLoadFailure;
            else if (view.State == "error") Notice.Text = view.Message;
            else if (receipt == null)
                Notice.Text = current == null
                    ? (connectedGamePid != 0 ? "已识别游戏进程，等待插件响应。" : "等待游戏与练习插件连接。")
                    : RoomDisplay.InRoom(current) ? RoomRoleSummary.Text : JobName(current.practiceJob?.effectiveJob ?? 0) + " · " + (IsRoomSeat(current.playerRoleOverride) ? Seats[current.playerRoleOverride] : "自动站位");
        }

        private void RenderRoom(ControlClientView view, PracticeDisplay display)
        {
            EnsureRunHistoryLoaded();
            var latestRoomRun = lastRun ?? runHistory.FirstOrDefault()?.ToSnapshot();
            RoomLastRun.Text = latestRoomRun == null ? "暂无战绩历史" : "最近 · " + string.Join(" · ",
                new[] { latestRoomRun.duty, latestRoomRun.phase, latestRoomRun.summary }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var room = current?.room;
            var runtime = room == null ? null : current.runtimeId;
            var runtimeChanged = runtime != roomRuntime;
            if (runtimeChanged)
            {
                roomRuntime = runtime;
                RoomVirtualIp.Clear();
                PeerInvite.Clear();
                RoomInputError.Visibility = Visibility.Collapsed;
            }
            var idle = room?.state == "idle";
            if (!idle && RoomSetup.Visibility == Visibility.Visible) PeerInvite.Clear();
            RoomSetup.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            RoomMappingStatus.Text = room?.mappingDetail ?? "";
            RoomMappingStatus.Visibility = RoomMappingStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            RoomStatus.Text = display.RoomStatus;
            RoomDetail.Text = display.RoomDetail;
            RoomStartFailure.Text = room?.state == "lobby" ? room.startFailure ?? "" : "";
            RoomStartFailure.Visibility = RoomStartFailure.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            RoomDetail.Visibility = RoomDetail.Text.Length == 0 || RoomDetail.Text == RoomStartFailure.Text ? Visibility.Collapsed : Visibility.Visible;
            bool inRoom = room != null && !idle;
            LocalAppearance.Visibility = LocalRoleControls.Visibility = inRoom ? Visibility.Collapsed : Visibility.Visible;
            RoomRoleSummary.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            RoomRoleSummary.Text = inRoom ? JobName(RoomDisplay.Job(current)) + " · " + SeatLabel(current) : "";
            RenderRoomIdentity(view, room, inRoom, runtimeChanged);
            HostInvitation.Visibility = room?.host == true && !string.IsNullOrEmpty(room.invite) ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoom.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoom.Content = room?.state == "joining" || room?.state == "creating" ? "取消" : room?.host == true ? "解散房间" : "离开房间";
            RoomPartyActions.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            RoomHostActions.Visibility = inRoom && room.host ? Visibility.Visible : Visibility.Collapsed;
            RoomStart.IsEnabled = OpenLobby(room) && view.Can("roomStart");
            RoomStop.IsEnabled = view.Can("roomStop");
            bool arranging = OpenLobby(room) && current.state == "ready";
            RoomStart.Content = arranging ? "全队就位" : "全队入场";
            RoomReopenSetup.Visibility = current?.capabilities?.Contains("command.roomSetup") == true ? Visibility.Visible : Visibility.Collapsed;
            RoomReopenSetup.IsEnabled = view.Can("roomSetup");
            RenderRoomSeats(view, runtimeChanged);
            RenderRoomSelection(view, room, arranging, idle);
            LeaveRoom.IsEnabled = view.Can("leaveRoom");
        }

        private void RenderRoomIdentity(ControlClientView view, RoomSnapshot room, bool inRoom, bool runtimeChanged)
        {
            if (runtimeChanged) lastRoomAlias = null;
            if (room != null && lastRoomAlias != (room.savedAlias ?? "") && !RoomAliasBox.IsKeyboardFocusWithin)
                RoomAliasBox.Text = lastRoomAlias = room.savedAlias ?? "";
            bool supported = SupportsRoomAlias;
            CreateRoom.IsEnabled = supported && view.Can("createRoom") && SupportsRoomLan;
            RoomCreateHint.Text = !SupportsRoomLan && view.Can("createRoom") ? UpdateRoomsHint :
                "从 UU 或 Radmin 复制自己的 IP。同机双开填 127.0.0.1。";
            JoinRoom.IsEnabled = supported && view.Can("joinRoom") && SupportsRoomLan;
            ApplyRoomAlias.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            ApplyRoomAlias.IsEnabled = supported && OpenLobby(room) && view.Can("roomAlias");
            RoomAliasBox.IsEnabled = !inRoom || ApplyRoomAlias.IsEnabled;
            RenderRoomMembers(inRoom ? room : null);
            RoomAliasHint.Text = !supported && (view.Can("createRoom") || view.Can("joinRoom") || inRoom)
                ? "当前插件不支持匿名联机，请更新并重载插件后再创建或加入房间。"
                : inRoom ? "队友会看到此角色名。开战前可修改，留空改为随机名。"
                : "自动记住上次使用的昵称，清空后将随机生成。队友可见，请勿填写真实游戏 ID。";
        }

        private void RenderRoomSelection(ControlClientView view, RoomSnapshot room, bool arranging, bool idle)
        {
            bool sync = current?.capabilities?.Contains(ControlContract.RoomSelectionFeature) == true;
            updatingRoomScenario = true;
            try
            {
                var choices = (room?.scenarios ?? new string[0]).Select((id, i) => new Option(id, room.scenarioTitles?.ElementAtOrDefault(i) ?? id)).ToArray();
                var group = RoomGroup(room?.selectedScenario);
                RoomUmadCredit.Visibility = group == "umad" ? Visibility.Visible : Visibility.Collapsed;
                Options(RoomDutyGroup, choices.Select(o => RoomGroup(o.Id)).Distinct().Select(k => new Option(k, RoomGroupName(k))),
                    group, sync && !view.CommandPending);
                Options(RoomScenario, choices.Where(o => !sync || RoomGroup(o.Id) == Id(RoomDutyGroup)));
                if (sync && room?.host == true && !view.CommandPending && Id(RoomScenario) != room.selectedScenario)
                    RoomScenario.SelectedItem = RoomScenario.Items.OfType<Option>().FirstOrDefault(o => o.Id == room.selectedScenario);
            }
            finally { updatingRoomScenario = false; }
            RoomScenario.IsEnabled = OpenLobby(room) && view.Can(sync ? "roomSelect" : "roomStart");
            RoomDutyGroup.Visibility = sync ? Visibility.Visible : Visibility.Collapsed;
            RoomDutyGroup.IsEnabled = RoomScenario.IsEnabled && sync;
            UpdateRoomTargetEditor(room);
            RoomSelectionHint.Text = !sync || idle ? "" : room?.host == true ? "选择副本或阶段后自动同步给全队" : "副本和阶段跟随房主";
            if (arranging) RoomSelectionHint.Text = "当前可调整职业、位置和起点。更换到另一个副本时全队需要切换场地。";
            else if (room?.state == "running") RoomSelectionHint.Text = room.host
                ? "点击「换副本 / 阶段」可重新选择起点、职业、位置和点名，保留当前房间。"
                : "需要更换职业或位置时，请房主开启「场内调整」。";
            RenderRoomCombat(view, sync);
            RenderRoomJob(view, room, sync);
        }

        private void RenderRoomJob(ControlClientView view, RoomSnapshot room, bool sync)
        {
            bool isFruRoom = sync ? room?.selectedScenario?.StartsWith("fru.", StringComparison.Ordinal) == true :
                Id(RoomScenario)?.StartsWith("fru.", StringComparison.Ordinal) == true || room?.selectedDuty?.Contains("伊甸") == true;
            var roomId = sync ? room?.selectedScenario : Id(RoomScenario);
            if (isFruRoom || roomId?.StartsWith("training.100.", StringComparison.Ordinal) == true)
            {
                Options(RoomJob, new[] { new Option("0", "当前 100 级职业") });
                RoomJobLabel.Text = "使用当前装备的 100 级职业（空位自动补 AI）";
            }
            else
            {
                var level = roomId?.StartsWith("tea.", StringComparison.Ordinal) == true || roomId?.StartsWith("training.80.", StringComparison.Ordinal) == true ? 80 : 90;
                Options(RoomJob, new[] { new Option("0", "当前职业") }.Concat((current?.practiceJob?.supportedJobs ?? new PracticeJobOption[0])
                    .Where(j => j.level == level && j.jobId > 0).Select(j => new Option(j.jobId.ToString(), j.name))));
                RoomJobLabel.Text = (room?.selectedJob > 0 ? "已选：" + JobName(room.selectedJob) : "当前职业") + "（空位自动补 AI）";
            }
            ApplyRoomJob.IsEnabled = OpenLobby(room) && view.Can("roomJob");
        }
    }
}
