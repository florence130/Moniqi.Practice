using System;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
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
    private bool errorNotice, compact, showLimitBreak;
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
        if (action == "start" && command.dutyId is "dragonsong" or "top")
            command.rerollOnRetry = opening == null || game.RerollOnRetry;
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
            else if (action is "returnToOpening" or "setInvincible" or "roomSetup") Notice(result.Message);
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
        RefreshDuty(game, controls, mp);
        var busy = pending != null || controls.Busy;
        if (game.Zone == null || mp.InSession && !mp.IsRunning && mp.IsLan && game.ZoneReady &&
            game.Mode is SessionMode.Host or SessionMode.Peer)
        {
            DrawLobby(controls, mp, busy);
            DrawNotice();
            return;
        }
        if (!mp.InSession && game.Zone == ActionLabZone.Instance)
        {
            DrawLabPanel(game, busy);
            return;
        }

        var panel = new PracticePanel(game, mp, busy, duty?.id == "training", PullCountdown.Remaining(game));
        var preview = !panel.InRoom && panel.Waiting && duty != null
            ? PracticeEntry.Selected(entries, controls.EntryPreview(duty.id)) : null;
        var toConfirm = EntryToConfirm(game, preview);
        Header(panel.Status(toConfirm), panel.Color, panel.Role, panel.Elapsed);
        if (!compact || panel.Waiting) DrawDutyHeading(controls, panel, preview);

        ImGui.BeginDisabled(busy);
        DrawPrimaryAction(panel, toConfirm);
        if (game.ZoneReady && !panel.InRoom && panel.Waiting && game.Opening == null && controls.DragonsongEquipmentNotice is { } notice)
            ImGui.TextWrapped(notice);
        if (game.ZoneReady && confirm == null) DrawTools(game, controls, mp, panel.Active);
        ImGui.EndDisabled();
        if (panel.Active && game.World.UnconfirmedHits > 0 && !compact)
            ImGui.TextColored(Amber, $"有 {game.World.UnconfirmedHits} 次效果未确认，练习继续");
        DrawNotice();
    }

    private void RefreshDuty(Game game, GameRuntimeControlAdapter controls, MultiplayerManager mp)
    {
        var inRoom = mp.InSession;
        var current = (object?)game.Opening ?? game.ActiveScenario ?? (object?)game.Zone ?? (inRoom ? mp.Session : null);
        if (!ReferenceEquals(current, context))
        {
            confirm = null;
            context = current;
            dutyRevision = -1;
            if (game.Zone != null && !inRoom) ResetLobby();
        }
        if (controls.Revision == dutyRevision) return;
        duty = inRoom ? null : controls.SelectedDuty();
        if (duty != null && duty.id != ActionLabDuty.Id) lobbyDutyId = duty.id;
        entries = PracticeEntry.Available(duty);
        var selectedPhase = inRoom ? "" : controls.SelectedPhase;
        selectedEntry = PracticeEntry.Selected(entries, selectedPhase);
        dutyRevision = controls.Revision;
    }

    internal readonly record struct PracticePanel(Game Game, MultiplayerManager Room, bool Busy, bool Training, float? Countdown)
    {
        internal bool InRoom => Room.InSession;
        internal bool Owner => !InRoom || Room.IsHost;
        internal bool Active => Game.ActiveScenario != null;
        internal bool CountingDown => Countdown is > 0 || Game.Opening?.Requested == true;
        internal bool Waiting => !Active && !CountingDown;
        internal bool CannotRequestRestart => !Owner && (!Room.IsConnected || Room.MyClaimedRole == null);
        internal Vector4 Color => CountingDown ? Gold : Active || Game.Opening != null ? Good : Quiet;
        internal string Role => !InRoom ? "单人" : Owner ? "房主" : "队员";
        internal float? Elapsed => Active && !CountingDown ? Room.PeerEncounterTime ?? Game.Events.Elapsed : null;

        internal string Status(PracticeEntry? toConfirm)
        {
            if (!Game.ZoneReady) return "载入中";
            if (Busy) return "处理中";
            if (CountingDown) return "开场倒计时";
            if (Active) return Game.Paused ? "已暂停" : Game.Status switch
            {
                SessionStatus.Succeeded or SessionStatus.CompletedWithMistake => "已完成",
                SessionStatus.Failed or SessionStatus.CompletedFailed => "本轮结束",
                _ => "练习中"
            };
            if (Game.Opening != null)
            {
                if (!Owner) return "等待房主";
                return Game.CanPull ? "已就位" : "等待队伍";
            }
            if (InRoom) return "等待队伍";
            if (toConfirm != null) return "待确认起点";
            return Training ? "请选择木人配置" : "请选择起点";
        }
    }

    private void DrawDutyHeading(GameRuntimeControlAdapter controls, PracticePanel panel, PracticeEntry? preview)
    {
        var game = panel.Game;
        var title = game.Zone == DragonsongZone.Instance ? "龙诗绝境战" : game.Zone == FruZone.Instance ? "伊甸绝境战" : duty?.name ?? game.Zone!.Name;
        ImGui.Separator();
        ImGui.TextColored(Gold, title);
        if (ImGui.IsItemHovered() && Plugin.ObjectTable.LocalPlayer is { } local)
            ImGui.SetTooltip($"{local.ClassJob.ValueNullable?.Name.ExtractText()}  Lv.{local.Level}");
        if (game.Zone == Scenarios.Umad.UmadZone.Instance && panel.Waiting) DrawUmadCredit();
        if (!panel.InRoom && panel.Waiting && duty != null)
        {
            var disabled = panel.Busy || !game.ZoneReady;
            PhasePicker(duty, disabled, preview);
            if (duty.id == "top" && (selectedEntry ?? preview)?.Id is not (TopControlDuty.Opening or TopControlDuty.P6))
                DrawTopP5Strategy(game, controls, disabled || pending != null);
            return;
        }

        var stage = game.ActiveScenario switch
        {
            DragonsongRun dragon => PracticeEntry.ForStage("dragonsong", dragon.Current.Phase.Name),
            Scenarios.Umad.UmadRun umad => PracticeEntry.ForStage("umad", $"P{umad.Stage}"),
            FruEncounterScenario eden => PracticeEntry.ForStage("fru", panel.Room.DisplayedEdenPhase(eden).ToString()),
            _ => null
        };
        var entry = panel.InRoom ? ProjectRoomDuty.FromWire(panel.Room.Session.ScenarioIndex)?.Title : selectedEntry?.Label;
        if ((stage?.Label ?? entry) is not { Length: > 0 } phase) return;
        if (ImGui.CalcTextSize(phase).X + ImGui.GetStyle().ItemSpacing.X <= Width - ImGui.CalcTextSize(title).X)
            ImGui.SameLine();
        ImGui.TextWrapped(phase);
        if (!string.IsNullOrEmpty(entry) && ImGui.IsItemHovered()) ImGui.SetTooltip("练习起点  " + entry);
    }

    private void DrawPrimaryAction(PracticePanel panel, PracticeEntry? toConfirm)
    {
        if (confirm != null) ConfirmAction(panel.InRoom, panel.Owner);
        else if (panel.Game.ActiveScenario is DragonsongRun { ShowingVictory: true } && panel.Owner)
        {
            if (Button("victory", PracticeIcon.Victory, "跳过胜利演出", Width, "跳过托尔丹倒下动作。", color: Primary)) Send("victory");
        }
        else if (panel.CountingDown) DrawCancelCountdown(panel);
        else if (panel.Active) DrawRetry(panel);
        else if (panel.Game.Opening != null || panel.InRoom) DrawStartCountdown(panel);
        else if (toConfirm != null && Button("prepare", PracticeIcon.Ready, "确认起点并就位", Width,
            "按上方起点安排队伍。就位后可开始倒计时。", color: Primary, large: true))
            SelectEntry(toConfirm);
    }

    private void DrawCancelCountdown(PracticePanel panel)
    {
        var label = panel.Countdown is > 0 ? $"开战倒计时  {PullCountdown.DisplaySeconds(panel.Countdown.Value)} 秒" : "等待开战";
        if (!Button("cancel", PracticeIcon.Countdown, label + (panel.Owner ? "   ·   取消" : "   ·   请求重开"), Width,
            panel.Owner ? "停止倒计时并返回本次选择的开场。" : "请求房主停止倒计时，让全队回到所选开局。",
            panel.CannotRequestRestart, Enabled)) return;
        if (panel.Owner) Send("returnToOpening");
        else confirm = "returnToOpening";
    }

    private void DrawRetry(PracticePanel panel)
    {
        var label = panel.Training ? "结束木人练习" : panel.Owner ? "返回开局" : "请求返回开局";
        if (!Button("retry", PracticeIcon.Reset, label, Width,
            panel.Owner ? "结束本轮，返回所选开场。" : "请求房主让全队回到所选开局，保留房间与席位。",
            panel.CannotRequestRestart)) return;
        var reset = !panel.InRoom && (panel.Training || !panel.Game.ManualPulls || panel.Game.LastRun?.Interactive != true);
        confirm = reset ? "reset" : "returnToOpening";
    }

    private void DrawStartCountdown(PracticePanel panel)
    {
        var canPull = panel.Owner && (panel.InRoom ? panel.Room.CanBeginCountdown : panel.Game.CanPull);
        var seconds = PullCountdown.Clamp(Plugin.Config.PracticeCountdownSeconds);
        if (panel.Owner)
        {
            ImGui.SetNextItemWidth(Width);
            if (ImGui.SliderInt("##pullSeconds", ref seconds, PullCountdown.Minimum, PullCountdown.Maximum, "倒计时  %d 秒"))
                Plugin.Config.PracticeCountdownSeconds = seconds = PullCountdown.Clamp(seconds);
            if (ImGui.IsItemDeactivatedAfterEdit()) Plugin.Config.Save();
        }
        var label = !panel.Owner ? "等待房主开始倒计时" : canPull ? $"开始倒计时   ·   {seconds} 秒" :
            panel.Room.WaitingForEntry > 0 ? $"等待 {panel.Room.WaitingForEntry} 名队员入场" : "等待队伍就位";
        if (Button("pull", PracticeIcon.Countdown, label, Width,
            canPull ? "倒数结束时开战。倒数期间可取消。" : "全员进入场地并同步后，由房主发起。", !canPull, Primary, large: true)) Send("pull");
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

    private static void DrawUmadCredit()
    {
        ImGui.TextWrapped(PracticeEntry.UmadEquipment + " · 满队含食物");
        ImGui.PushStyleColor(ImGuiCol.Text, Gold);
        ImGui.TextWrapped(PracticeEntry.UmadThanks);
        ImGui.PopStyleColor();
        ImGui.TextColored(Good, PracticeEntry.UmadCredit);
        ImGui.SameLine();
        if (ImGui.SmallButton("阪鈴主页 ↗"))
            Dalamud.Utility.Util.OpenLink(PracticeEntry.UmadAuthorPage);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("在浏览器中打开阪鈴的哔哩哔哩主页");
    }

    private bool HeaderButton(string label)
    {
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, Width - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2));
        return ImGui.SmallButton(label);
    }

    internal static PracticeEntry? EntryToConfirm(Game game, PracticeEntry? preview) =>
        game.Mode == SessionMode.Local && game.ZoneReady && game.Opening == null && game.ActiveScenario == null &&
        (game.Zone == DragonsongZone.Instance || game.Zone == FruZone.Instance || game.Zone == Scenarios.Umad.UmadZone.Instance ||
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
                info.id is "fru" or "umad" ? "从 P1 可连续练习至 P5。\n" : "";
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
        var inPull = room && (active || game.Opening?.Requested == true);
        int count = compact || room ? 1 : 6;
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
            return Button(id, icon, compact || room && id == "ai" ? name : "", width, name + state + "\n" + tip, disabled,
                on ? Enabled : Base, fallback: fallback);
        }
        var canToggle = room ? mp.CanChangeLiveSeatAi && mp.OwnAiConfirmed : ai || controls.CanEnableLocalAi;
        if (Tool("ai", PracticeIcon.Assist, "AI", "AI 托管", canToggle ? "切换自己座位的 AI 控制。" :
            room ? "请等待开战和座位同步。" : "请在准备阶段开启。", ai, !canToggle)) Send("setPlayerAi", !ai);
        if (room)
        {
            var personal = mp.MySeatProtected;
            var label = mp.IsHost ? "自己和 AI 无敌" : "个人无敌";
            if (Button("personalProtection", PracticeIcon.Invincible, label + (personal ? " · 开" : ""), mp.IsHost ? Half : Width,
                mp.IsHost ? "保护自己和 AI 队友，不影响其他玩家。" : "仅保护自己，仍记录失误。", !mp.CanProtectMySeat, personal ? Enabled : Base))
                Send("setInvincible", !personal);
            if (mp.IsHost)
            {
                ImGui.SameLine();
                if (Button("roomSetup", PracticeIcon.Party, "换副本 / 阶段", Half,
                    "结束本轮，保留房间和站位，重新选择副本或起点。", !mp.CanReopenSetup)) confirm = "roomSetup";
            }
        }
        if (compact)
        {
            DrawLimitBreak(game, controls, room, gap);
            return;
        }

        var brief = game.World.Teaching.BriefEnabled;
        if (!room && Tool("brief", PracticeIcon.Briefing, "简", "机制简述", "提示与自己有关的机制。", brief)) Send("setBriefing", !brief);
        if (room)
        {
            var tools = (mp.IsHost ? 3 : 2) + (inPull ? 0 : 1);
            width = MathF.Floor((Width - (tools - 1) * gap) / tools);
            if (Button("roomBrief", PracticeIcon.Briefing, "", width, "机制简述", color: brief ? Enabled : Base))
                Send("setBriefing", !brief);
            if (mp.IsHost)
            {
                if (Tool("roomTeach", PracticeIcon.Teaching, "教", "机制教学", "显示场地教学标记。", game.World.Teaching.Enabled))
                    Send("setTeaching", !game.World.Teaching.Enabled);
            }
        }
        else
        {
            if (Tool("god", PracticeIcon.Invincible, "盾", "无敌练习", "防止死亡，仍然记录失误。", game.GodMode))
                Send("setInvincible", !game.GodMode);
            var teach = game.World.Teaching.Enabled;
            if (Tool("teach", PracticeIcon.Teaching, "教", "机制教学", "显示场地标记与教学说明。", teach)) Send("setTeaching", !teach);
        }
        var marks = SimParty.AutomaticMarksEnabled;
        if (Tool("marks", PracticeIcon.TargetSign, "标", "开启科技", "切换副本自动目标标记。联机时由房主设置。",
            marks, room && !mp.CanSetRoomAiBonuses)) Send("setAutomaticMarks", !marks);
        if (!inPull)
        {
            var exit = room ? mp.IsHost ? "结束练习并返回旅馆" : "离开房间并返回旅馆" : "返回旅馆";
            if (Tool("exit", PracticeIcon.Leave, "退", exit, "点击后需要再次确认。")) confirm = "leave";
        }
        DrawLimitBreak(game, controls, room, gap);
    }

    private void DrawLimitBreak(Game game, GameRuntimeControlAdapter controls, bool room, float gap)
    {
        var lb = game.World.Party.LimitBreak;
        var label = $"{(room ? "队伍 " : "")}LB  {lb.FilledBars}/{lb.AvailableBars} 格" +
            (lb.Locked ? " · 锁定" : "") + (lb.BotUsageDisabled ? " · 禁 AI" : "") + (showLimitBreak ? "  收起" : "  设置");
        if (Button("lb", PracticeIcon.LimitBreak, label, Width, room ? "调整全队共用的极限技槽，由房主同步。" : "调整极限技槽和 AI 使用权限。"))
            showLimitBreak = !showLimitBreak;
        if (!showLimitBreak) return;
        void Change(LimitBreakControlOptions options) => Send(new ControlCommand { action = "setLimitBreak", limitBreakControl = options });
        var disabled = !controls.CanAdjustLimitBreak;
        var width = MathF.Floor((Width - 3 * gap) / 4);
        for (int i = 0; i <= 3; ++i)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            if (Button($"lb{i}", PracticeIcon.LimitBreak, i == 0 ? "清空" : $"{i} 格", width,
                $"设置为 {i} 格", disabled, lb.CurrentUnits == i * 10000 ? Enabled : Base)) Change(new() { bars = i });
        }
        var half = Half;
        if (Button("lbLock", PracticeIcon.LimitBreak, lb.Locked ? "解除锁定" : "锁定格数", half,
            "锁定后释放不消耗，停止自然增长。", disabled, lb.Locked ? Enabled : Base)) Change(new() { locked = !lb.Locked });
        ImGui.SameLine();
        if (Button("lbBot", PracticeIcon.Assist, lb.BotUsageDisabled ? "允许 AI" : "禁止 AI", half,
            "禁止 AI 自动使用极限技。", disabled, lb.BotUsageDisabled ? Enabled : Base)) Change(new() { reserveForPlayer = !lb.BotUsageDisabled });
    }

    private void ConfirmAction(bool inRoom, bool owner)
    {
        var leaving = confirm is "leave" or "leaveRoom";
        var question = confirm switch
        {
            "leaveRoom" => owner ? "解散房间并让全员退出？" : "确定离开当前房间？",
            "roomSetup" => "结束本轮，保留房间并重选副本或阶段？",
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
