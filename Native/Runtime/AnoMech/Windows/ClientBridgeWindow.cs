using System;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.ActionLab;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Moniqi.Control.Protocol;

namespace AnoMech.Windows;

public sealed partial class ClientBridgeWindow : Window, IDisposable
{
    private static readonly Vector4 Gold = new(.94f, .81f, .52f, 1);
    private static readonly Vector4 Good = new(.52f, .89f, .72f, 1);
    private static readonly Vector4 Quiet = new(.74f, .78f, .85f, 1);
    private static readonly Vector4 Amber = new(1f, .73f, .45f, 1);
    private static readonly Vector4 Base = new(.19f, .23f, .29f, .95f);
    private static readonly Vector4 Enabled = new(.14f, .36f, .41f, .98f);
    private static readonly Vector4 Primary = new(.14f, .39f, .31f, 1);
    private static readonly Vector4 Danger = new(.47f, .20f, .22f, 1);

    private readonly Plugin plugin;
    private readonly Func<string?> unavailable;
    private readonly PracticeIcons icons = new();
    private Action? pending;
    private string? notice, confirm;
    private long noticeUntil;
    private long dismissedFault, copiedFault;
    private bool showFault;
    private bool errorNotice, compact;
    private DutyInfo? duty;
    private long dutyRevision = -1;
    private PracticeEntry[] entries = [];
    private PracticeEntry? selectedEntry;
    private object? context;
    private float Width => ImGui.GetContentRegionAvail().X;
    private float Half => (Width - ImGui.GetStyle().ItemSpacing.X) / 2;
    private static float Em => ImGui.GetFontSize();

    public ClientBridgeWindow(Func<string?> practiceUnavailable, Plugin plugin)
        : base("塔塔露帮手  ·  副本练习###MoniqiClientBridge")
    {
        this.plugin = plugin;
        unavailable = practiceUnavailable;
        Flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize;
        var width = 312 * ImGuiHelpers.GlobalScale;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(width, 0), MaximumSize = new(width, float.MaxValue) };
    }

    public void Dispose()
    {
        pending = null;
        labInput.Clear();
        labFrame = null;
    }

    internal static Vector2 VisiblePosition(Vector2 position, Vector2 size, Vector2 origin, Vector2 extent)
    {
        if (extent.X <= 0 || extent.Y <= 0 || size.X <= 0 || size.Y <= 0) return position;
        return Vector2.Clamp(position, origin, origin + Vector2.Max(Vector2.Zero, extent - size));
    }

    private static void KeepPanelVisible()
    {
        // ImGui can restore a saved position with only a sliver of the title bar on screen.
        // Use the panel's own viewport so a detached window can stay on its chosen monitor.
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        var viewport = ImGui.GetWindowViewport();
        if (viewport.IsNull) return;
        var position = ImGui.GetWindowPos();
        var visible = VisiblePosition(position, ImGui.GetWindowSize(), viewport.WorkPos, viewport.WorkSize);
        if (position != visible) ImGui.SetWindowPos(visible, ImGuiCond.Always);
    }

    // Drawing cannot replace a scenario, dispose combat models or start a native cast.
    // Recheck the original session at execution time, including actions queued just before a wipe.
    internal void Tick()
    {
        var action = pending;
        pending = null;
        if (action == null) return;
        try { action(); }
        catch (Exception error)
        {
            var fault = PracticeFault.Prefix(error.Message) ?? PracticeFault.Panel;
            plugin.ReportFault(fault, error);
            Notice(error.Message, true, fault);
        }
    }

    private void Notice(string message, bool failure = false, PracticeFault? fault = null)
    {
        if (failure)
        {
            var tagged = PracticeFault.Prefix(message);
            fault = tagged ?? fault ?? PracticeFault.Panel;
            plugin.ReportFault(fault);
            if (tagged == null) message = fault.WithDetail(message);
        }
        notice = message;
        noticeUntil = Environment.TickCount64 + (failure ? 6500 : 3000);
        errorNotice = failure;
    }

    private void Send(string action, bool enabled = false, string phase = "", int seed = 0, string? dutyId = null) =>
        Send(new ControlCommand { action = action, dutyId = dutyId ?? duty?.id ?? "", phaseId = phase,
            seed = seed, enabled = enabled });

    private void Send(ControlCommand command)
    {
        if (pending != null || plugin.Controls is not { } controls) return;
        var action = command.action;
        var game = Plugin.Game;
        var room = Plugin.Multiplayer;
        var zone = game.Zone;
        var opening = game.Opening;
        var run = game.LastRun;
        var session = room.Session;
        var pull = session.PullId;
        var scenario = session.ScenarioIndex;
        var checkSeat = action is "roomSeat" or "roomStart";
        var seat = checkSeat ? room.MyClaimedRole : null;
        var cancellingConnection = action == "leaveRoom" && RoomConnecting(room);
        if (action == "start" && command.dutyId == "dragonsong")
            command.rerollOnRetry = opening == null || game.RerollOnRetry;
        if (action == "setLimitBreak") command.limitBreakControl = new() { reserveForPlayer = command.enabled };
        pending = () =>
        {
            if (game.Zone != zone || game.Opening != opening || game.LastRun != run || room.Session != session ||
                session.PullId != pull || controls.Busy || checkSeat && seat != room.MyClaimedRole ||
                action == "roomSelect" && scenario != session.ScenarioIndex ||
                cancellingConnection && !RoomConnecting(room))
            {
                Notice("练习状态已变化，请重新选择。", true, PracticeFault.Stale);
                return;
            }
            if (action == "medicine")
            {
                if (plugin.TryUseQuickMedicine(out var reason)) Notice("已使用练习爆发药。");
                else Notice(reason, true);
                return;
            }
            if (action == "leave")
            {
                if (room.InSession && !room.IsHost) controls.Begin(new() { action = "leaveRoom" }, OnResult);
                else plugin.Runs.Leave();
                return;
            }
            if (action == "victory")
            {
                if (game.ActiveScenario is DragonsongRun { ShowingVictory: true } victory) victory.FinishVictory();
                return;
            }
            try { controls.BeginFromPanel(command, OnResult); }
            catch (InvalidOperationException error) when (zone == null) { OnResult(new(false, error.Message)); }
        };
        void OnResult(ControlOutcome result)
        {
            if (!result.Succeeded) Notice(result.Message, true, PracticeFault.ForCommand(action));
            else if (command.dutyId == ActionLabDuty.Id && action is "start" or "restart" && game.ActiveScenario is ActionLabScenario lab)
                IsOpen = lab.HoldCombatClock;
            else if (action == "leaveRoom") ResetLobby();
            else if (action == "returnToOpening") Notice("已返回所选起点。");
            else if (action == "start" && game.Opening != null) Notice(game.OpeningNotice);
        }
    }

    public override void Draw()
    {
        KeepPanelVisible();
        if (unavailable() is { } reason) { ImGui.TextWrapped(reason); DrawFault(); return; }
        if (plugin.Controls is not { } controls || Plugin.Game is not { } game)
        {
            ImGui.TextDisabled("练习功能正在初始化…");
            return;
        }

        if (plugin.Cards is { Busy: true } cards)
        {
            ImGui.TextColored(Gold, "斗地主");
            ImGui.TextWrapped("点击牌桌入座。在桌面游戏大厅可邀请牌友、发牌和查看计分。");
            if (Button("ddz-view", PracticeIcon.Duty, "回正视角", Width, "将镜头对准牌桌。")) cards.Enqueue("view");
            if (Button("ddz-leave", PracticeIcon.Leave, "离开牌室", Width, "结束牌局并返回旅馆。")) cards.Enqueue("leave");
            return;
        }
        var mp = Plugin.Multiplayer;
        var inRoom = mp.InSession;
        var owner = !inRoom || mp.IsHost;
        var active = game.ActiveScenario;
        var opening = game.Opening;
        var current = (object?)opening ?? active ?? (object?)game.Zone ?? (inRoom ? mp.Session : null);
        if (!ReferenceEquals(current, context))
        {
            confirm = null;
            context = current;
            dutyRevision = -1;
            if (game.Zone != null && !inRoom) ResetLobby();
        }
        if (controls.Revision != dutyRevision)
        {
            duty = inRoom ? null : controls.SelectedDuty();
            if (duty != null && duty.id != ActionLabDuty.Id) lobbyDutyId = duty.id;
            entries = PracticeEntry.Available(duty);
            var selectedPhase = inRoom ? "" : controls.SelectedPhase;
            selectedEntry = PracticeEntry.Selected(entries, selectedPhase);
            dutyRevision = controls.Revision;
        }

        var busy = pending != null || controls.Busy;
        if (game.Zone == null)
        {
            DrawLobby(controls, mp, busy);
            DrawNotice();
            return;
        }
        var counting = PullCountdown.Remaining(game);
        var countingDown = counting is > 0 || opening?.Requested == true;
        var waiting = active == null && !countingDown;
        var ready = game.ZoneReady;
        if (!inRoom && game.Zone == ActionLabZone.Instance)
        {
            DrawLabPanel(game, busy);
            return;
        }
        var training = duty?.id == "training";
        var preview = !inRoom && waiting && duty != null
            ? PracticeEntry.Selected(entries, controls.EntryPreview(duty.id)) : null;
        var toConfirm = EntryToConfirm(game, preview);
        var state = !ready ? "载入中" : busy ? "处理中" : countingDown ? "开场倒计时" :
            active != null ? game.Paused ? "已暂停" : game.Status switch
            {
                SessionStatus.Succeeded => "已完成",
                SessionStatus.CompletedWithMistake => "已完成",
                SessionStatus.Failed or SessionStatus.CompletedFailed => "本轮结束",
                _ => "练习中"
            } : opening != null ? inRoom && !owner ? "等待房主" : game.CanPull ? "已就位" : "等待队伍" :
                inRoom ? "等待队伍" : toConfirm != null ? "待确认起点" : training ? "请选择木人配置" : "请选择起点";
        var statusColor = countingDown ? Gold : active != null || opening != null ? Good : Quiet;
        Header(state, statusColor, inRoom ? owner ? "房主" : "队员" : "单人", active != null && !countingDown ? game.Events.Elapsed : null);
        var title = game.Zone == DragonsongZone.Instance ? "龙诗绝境战" : game.Zone == FruZone.Instance ? "伊甸绝境战" : duty?.name ?? game.Zone.Name;
        if (!compact || waiting)
        {
            var stage = active switch
            {
                DragonsongRun dragon => PracticeEntry.ForStage("dragonsong", dragon.Current.Phase.Name),
                FruEncounterScenario eden => PracticeEntry.ForStage("fru", eden.CombatPhase.ToString()),
                _ => null
            };
            var entry = inRoom ? ProjectRoomDuty.FromWire(mp.Session.ScenarioIndex)?.Title : selectedEntry?.Label;
            ImGui.Separator();
            ImGui.TextColored(Gold, title);
            if (ImGui.IsItemHovered() && Plugin.ObjectTable.LocalPlayer is { } local)
                ImGui.SetTooltip($"{local.ClassJob.ValueNullable?.Name.ExtractText()}  Lv.{local.Level}");
            if (!inRoom && waiting && duty != null)
            {
                PhasePicker(duty, busy || !ready, preview);
                if (duty.id == "top" && (selectedEntry ?? preview)?.Id is not (TopControlDuty.Opening or TopControlDuty.P6))
                    DrawTopP5Strategy(game, controls, busy || !ready || pending != null);
            }
            else if ((stage?.Label ?? entry) is { Length: > 0 } phase)
            {
                if (ImGui.CalcTextSize(phase).X + ImGui.GetStyle().ItemSpacing.X <=
                    Width - ImGui.CalcTextSize(title).X) ImGui.SameLine();
                ImGui.TextWrapped(phase);
                if (!string.IsNullOrEmpty(entry) && ImGui.IsItemHovered()) ImGui.SetTooltip("练习起点  " + entry);
            }
        }

        ImGui.BeginDisabled(busy);
        if (confirm != null) ConfirmAction(inRoom, owner);
        else if (active is DragonsongRun { ShowingVictory: true } && owner)
        {
            if (Button("victory", PracticeIcon.Victory, "跳过胜利演出", Width, "跳过托尔丹倒下动作。", color: Primary)) Send("victory");
        }
        else if (countingDown)
        {
            var label = counting is > 0 ? $"开战倒计时  {PullCountdown.DisplaySeconds(counting.Value)} 秒" : "等待开战";
            if (Button("cancel", PracticeIcon.Countdown, owner ? label + "   ·   取消" : label, Width,
                owner ? "停止倒计时并返回本次选择的开场。" : "房主掌握倒计时，队员无需操作。", !owner, Enabled))
                Send("returnToOpening");
        }
        else if (active != null)
        {
            if (Button("retry", PracticeIcon.Reset, training ? "结束木人练习" : "返回开场", Width,
                owner ? "结束本轮，返回所选开场。" : "只有房主可以让全队重来。", !owner))
                confirm = training || !game.ManualPulls || game.LastRun?.Interactive != true ? "reset" : "returnToOpening";
        }
        else if (opening != null || inRoom)
        {
            var canPull = owner && (inRoom ? mp.CanBeginCountdown : game.CanPull);
            var seconds = PullCountdown.Clamp(Plugin.Config.PracticeCountdownSeconds);
            if (owner)
            {
                ImGui.SetNextItemWidth(Width);
                if (ImGui.SliderInt("##pullSeconds", ref seconds, PullCountdown.Minimum, PullCountdown.Maximum, "倒计时  %d 秒"))
                    Plugin.Config.PracticeCountdownSeconds = seconds = PullCountdown.Clamp(seconds);
                if (ImGui.IsItemDeactivatedAfterEdit()) Plugin.Config.Save();
            }
            var label = !owner ? "等待房主开始倒计时" : canPull ? $"开始倒计时   ·   {seconds} 秒" :
                mp.WaitingForEntry > 0 ? $"等待 {mp.WaitingForEntry} 名队员入场" : "等待队伍就位";
            if (Button("pull", PracticeIcon.Countdown, label, Width,
                canPull ? "倒数结束时开战。倒数期间可取消。" : "全员进入场地并同步后，由房主发起。", !canPull, Primary, large: true)) Send("pull");
        }
        else if (toConfirm != null)
        {
            if (Button("prepare", PracticeIcon.Ready, "确认起点并就位", Width,
                "按上方起点安排队伍。就位后可开始倒计时。", color: Primary, large: true))
                SelectEntry(toConfirm);
        }
        if (!inRoom && ready && waiting && opening == null && controls.DragonsongEquipmentNotice is { } notice)
            ImGui.TextWrapped(notice);
        if (ready && confirm == null) DrawTools(game, controls, mp, active != null);
        ImGui.EndDisabled();
        if (active != null && game.World.UnconfirmedHits > 0 && !compact)
            ImGui.TextColored(Amber, $"有 {game.World.UnconfirmedHits} 次效果未确认，练习继续");
        DrawNotice();
    }

    private void Header(string state, Vector4 color, string role, float? elapsed)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(color, state);
        ImGui.SameLine();
        ImGui.TextColored(Quiet, "·  " + role);
        if (elapsed is { } t)
        {
            ImGui.SameLine();
            ImGui.TextUnformatted($"{(int)t / 60:00}:{(int)t % 60:00}");
        }
        var label = compact ? "展开" : "精简";
        if (HeaderButton(label)) compact = !compact;
    }

    private bool HeaderButton(string label)
    {
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, Width - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2));
        return ImGui.SmallButton(label);
    }

    internal static PracticeEntry? EntryToConfirm(Game game, PracticeEntry? preview) =>
        game.Mode == SessionMode.Local && game.ZoneReady && game.Opening == null && game.ActiveScenario == null &&
        (game.Zone == DragonsongZone.Instance || game.Zone == FruZone.Instance ||
            game.Zone == Scenarios.Top.TopZone.Instance || game.Zone == Scenarios.Tea.TeaZone.Instance) ? preview : null;

    private void SelectEntry(PracticeEntry entry) =>
        Send("start", phase: entry.Id, seed: Plugin.Game.Opening?.Parameters.Seed ?? Random.Shared.Next());

    private void DrawTopP5Strategy(Game game, GameRuntimeControlAdapter controls, bool disabled)
    {
        var opening = game.Opening;
        var selected = opening?.Parameters.Scenario is TopRun run
            ? run.P5Strategy : Plugin.Config.TopP5Mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard;
        static string Label(TopP5Strategy strategy) => strategy == TopP5Strategy.Mlm
            ? "莫灵喵＋莫古力无脑塔" : "原打法 · Standard";
        ImGui.BeginDisabled(disabled);
        ImGui.SetNextItemWidth(Width);
        if (ImGui.BeginCombo("##topP5Strategy", "P5 打法  ·  " + Label(selected)))
        {
            foreach (var choice in new[] { TopP5Strategy.Standard, TopP5Strategy.Mlm })
            {
                if (ImGui.Selectable(Label(choice), choice == selected) && choice != selected && pending == null)
                    pending = () =>
                    {
                        if (game.Opening != opening || !controls.SelectTopP5Strategy(choice))
                        {
                            Notice("练习状态已变化，请在倒计时前选择 P5 打法。", true, PracticeFault.Stale);
                            return;
                        }
                        Plugin.Config.Save();
                    };
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(choice == TopP5Strategy.Mlm
                    ? "一运远锁 1、近锁 2，闲人无标。二运斜米字分散、莫古力无脑塔。二至四传禁止 1/2 负责引导。"
                    : "一运近禁 1、远禁 2。二、三运使用原有站位，三角标近世界，十字标远世界。");
                if (choice == selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
    }

    private void PhasePicker(DutyInfo info, bool disabled, PracticeEntry? preview)
    {
        var empty = entries.Length == 0;
        ImGui.BeginDisabled(disabled || empty);
        ImGui.SetNextItemWidth(Width);
        var hint = empty ? "暂无可用起点" : info.id == "training" ? "选择木人配置…" :
            preview == null ? "选择练习起点…" : preview.Label;
        if (ImGui.BeginCombo("##entry", selectedEntry?.Label ?? hint))
        {
            string? group = null;
            foreach (var entry in entries)
            {
                if (entry.Group != group && info.id != "training")
                {
                    if (group != null) ImGui.Separator();
                    group = entry.Group;
                    ImGui.TextDisabled(group);
                }
                if (ImGui.Selectable(entry.Label + "###" + entry.Id, entry == selectedEntry) && !disabled && entry != selectedEntry)
                    SelectEntry(entry);
                if (entry == selectedEntry) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (empty && info.id == "fru") ImGui.TextWrapped("请在桌面控制台勾选「连续练习」。");
        else if (ImGui.IsItemHovered() && info.id != "training")
        {
            var mode = info.id == "dragonsong" ? "从所选阶段连续练习至 P7。\n" :
                info.id is "top" or "tea" ? info.validation + "\n" :
                info.id == "fru" ? "从 P1 可连续练习至 P5。\n" : "";
            ImGui.SetTooltip(mode + "切换阶段保留本轮种子，继续上次进度使用存档种子。团灭后回到所选起点。");
        }
    }

    internal static string CooldownLabel(double remaining)
    {
        if (!double.IsFinite(remaining) || remaining <= 0) return "";
        var seconds = (int)Math.Ceiling(remaining);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    private void DrawTools(Game game, GameRuntimeControlAdapter controls, MultiplayerManager mp, bool active)
    {
        var room = mp.InSession;
        var ai = room ? mp.DebugBotControlled : controls.LocalAi;
        var medicine = controls.MedicineItem;
        var cooldown = CooldownLabel(controls.MedicineCooldown);
        var gap = 4 * ImGuiHelpers.GlobalScale;
        int count = compact ? 1 : room ? 4 : 6;
        var working = Width - count * gap;
        var width = MathF.Floor((working - MathF.Min(working * .42f, 4.65f * Em)) / count);
        var medicineWidth = working - width * count;
        var medicineTip = ai ? "托管时由 AI 管理爆发药。" : !active || medicine == 0 ? "等待职业战斗模型就绪。" :
            game.Paused ? "暂停中" : "使用当前职业的练习爆发药，不消耗背包物品。";
        if (cooldown.Length > 0) medicineTip = $"爆发药冷却  {cooldown}\n" + medicineTip;
        if (Button("potion", PracticeIcon.Medicine, cooldown.Length > 0 ? cooldown : "药", medicineWidth, medicineTip,
            !active || ai || medicine == 0 || game.Paused || cooldown.Length > 0, item: medicine, timer: cooldown.Length > 0))
            Send("medicine");

        bool Tool(string id, PracticeIcon icon, string fallback, string name, string tip, bool on = false, bool disabled = false)
        {
            ImGui.SameLine(0, gap);
            var state = on ? "  ·  已开启" : "";
            return Button(id, icon, compact ? name : "", width, name + state + "\n" + tip, disabled,
                on ? Enabled : Base, fallback: fallback);
        }
        var canToggle = room ? mp.CanChangeLiveSeatAi && mp.OwnAiConfirmed : ai || controls.CanEnableLocalAi;
        if (Tool("ai", PracticeIcon.Assist, "AI", "AI 托管", canToggle ? "切换自己座位的 AI 控制。" :
            room ? "请等待开战和座位同步。" : "请在准备阶段开启。", ai, !canToggle)) Send("setPlayerAi", !ai);
        if (compact) return;

        var brief = game.World.Teaching.BriefEnabled;
        if (Tool("brief", PracticeIcon.Briefing, "简", "机制简述", "提示与自己有关的机制。", brief)) Send("setBriefing", !brief);
        if (room)
            Tool("room", PracticeIcon.Party, "队", $"{mp.Session.ClaimedBy.Count} 人联机", "在桌面控制台调整队伍。", disabled: true);
        else
        {
            if (Tool("god", PracticeIcon.Invincible, "盾", "无敌练习", "防止死亡，仍然记录失误。", game.GodMode))
                Send("setInvincible", !game.GodMode);
            var teach = game.World.Teaching.Enabled;
            if (Tool("teach", PracticeIcon.Teaching, "教", "机制教学", "显示场地标记与教学说明。", teach)) Send("setTeaching", !teach);
            var reserve = game.World.Party.LimitBreak.BotUsageDisabled;
            if (Tool("lb", PracticeIcon.LimitBreak, "LB", "保留 LB", "禁止 AI 自动使用极限技。", reserve)) Send("setLimitBreak", !reserve);
        }
        var exit = room ? mp.IsHost ? "全队返回旅馆" : "离开房间并返回旅馆" : "返回旅馆";
        if (Tool("exit", PracticeIcon.Leave, "退", exit, "点击后需要再次确认。")) confirm = "leave";
    }

    private void ConfirmAction(bool inRoom, bool owner)
    {
        var leaving = confirm is "leave" or "leaveRoom";
        var question = confirm switch
        {
            "leaveRoom" => owner ? "解散房间并让全员退出？" : "确定离开当前房间？",
            "leave" => inRoom && owner ? "结束练习，让全队返回旅馆？" : "确定离开练习并返回旅馆？",
            _ => inRoom ? "结束本轮，让全队回到所选起点？" : "确定结束这一轮练习？"
        };
        var label = confirm == "leaveRoom" && owner ? "确认解散" : leaving ? "确认离开" : "确认结束";
        ImGui.TextColored(Amber, question);
        var width = Half;
        if (Button("yes", leaving ? PracticeIcon.Leave : PracticeIcon.Reset, label, width,
            question, color: Danger))
        {
            Send(confirm!);
            confirm = null;
        }
        ImGui.SameLine();
        if (Button("no", PracticeIcon.Ready, "取消", width, confirm == "leaveRoom" ? "保留当前房间。" : "保留当前练习。")) confirm = null;
    }

    private void DrawNotice()
    {
        if (notice != null && Environment.TickCount64 < noticeUntil)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, errorNotice ? Amber : Good);
            ImGui.TextWrapped(notice);
            ImGui.PopStyleColor();
        }
        DrawFault();
    }

    private void DrawFault()
    {
        if (plugin.LastFault is not { } item || item.utcTicks == dismissedFault ||
            PracticeFault.Find(item.code) is not { } fault) return;
        ImGui.Separator();
        if (ImGui.SmallButton($"最近错误  {fault.Code}  ·  {(showFault ? "收起" : "查看")}###practice-fault")) showFault = !showFault;
        ImGui.SameLine();
        if (ImGui.SmallButton("忽略###practice-dismiss")) { dismissedFault = item.utcTicks; showFault = false; return; }
        if (!showFault) return;
        ImGui.TextColored(Amber, fault.Title);
        ImGui.TextWrapped(fault.Advice);
        if (ImGui.SmallButton(copiedFault == item.utcTicks ? "已复制报告" : "复制错误报告"))
        {
            var assembly = typeof(Plugin).Assembly;
            ImGui.SetClipboardText(fault.Report(item, null, assembly.GetName().Version?.ToString(),
                Cn.CnBuildBinding.VerifiedFramework, assembly.ManifestModule.ModuleVersionId.ToString("D")));
            copiedFault = item.utcTicks;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("仅复制错误码、时间、版本、构建、系统错误号和处理建议。不会上传日志。");
    }

    private bool Button(string id, PracticeIcon icon, string label, float width, string tip,
        bool disabled = false, Vector4? color = null, bool large = false, uint item = 0, string fallback = "", bool timer = false)
    {
        var normal = color ?? Base;
        var height = Em * (large ? 2.15f : 1.85f);
        ImGui.PushStyleColor(ImGuiCol.Button, normal);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(normal, Vector4.One, .13f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(normal, Vector4.UnitW, .17f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * ImGuiHelpers.GlobalScale);
        ImGui.BeginDisabled(disabled);
        var pressed = ImGui.Button("###practice-" + id, new(width, height));
        var min = ImGui.GetItemRectMin();
        var draw = ImGui.GetWindowDrawList();
        var text = ImGui.CalcTextSize(label);
        var size = MathF.Min(Em * (large ? 1.6f : 1.38f), width - .3f * Em);
        var space = label.Length == 0 ? 0 : .32f * Em;
        var x = (width - text.X - size - space) / 2;
        var origin = min + new Vector2(x, (height - size) / 2);
        var painted = x >= 0 && icons.Paint(icon, origin, size, item);
        if (!painted && label.Length == 0)
        {
            label = fallback;
            text = ImGui.CalcTextSize(label);
        }
        var tint = ImGui.GetColorU32(ImGuiCol.Text);
        ImGui.EndDisabled();
        if (label.Length > 0)
            draw.AddText(min + new Vector2(painted ? x + size + space : (width - text.X) / 2, (height - text.Y) / 2),
                timer ? ImGui.GetColorU32(Gold) : tint, label);
        if (normal == Enabled)
            draw.AddRectFilled(min + new Vector2(.35f * Em, height - .15f * Em),
                min + new Vector2(width - .35f * Em, height), ImGui.GetColorU32(Good));
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(3);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tip);
        return pressed && !disabled;
    }

}
