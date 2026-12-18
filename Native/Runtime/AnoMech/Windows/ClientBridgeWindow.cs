using System;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Moniqi.Control.Protocol;

namespace AnoMech.Windows;

public sealed class ClientBridgeWindow : Window, IDisposable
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
    private bool errorNotice, compact;
    private DutyInfo? duty;
    private long dutyRevision = -1;
    private string selectedPhase = "";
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
        var width = 354 * ImGuiHelpers.GlobalScale;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(width, 0), MaximumSize = new(width, float.MaxValue) };
    }

    public void Dispose() => pending = null;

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
            Core.DiagnosticLog.Warn("[PracticePanel] " + error.Message);
            Notice(error.Message, true);
        }
    }

    private void Notice(string message, bool failure = false)
    {
        notice = message;
        noticeUntil = Environment.TickCount64 + (failure ? 6500 : 3000);
        errorNotice = failure;
    }

    private void Send(string action, bool enabled = false, float speed = 1, string phase = "", int seed = 0)
    {
        if (pending != null || plugin.Controls is not { } controls) return;
        var game = Plugin.Game;
        var room = Plugin.Multiplayer;
        var zone = game.Zone;
        var opening = game.Opening;
        var run = game.LastRun;
        var pull = room.Session.PullId;
        var command = new ControlCommand { action = action, dutyId = duty?.id ?? "", phaseId = phase,
            seed = seed, enabled = enabled, speed = speed };
        if (action == "setLimitBreak") command.limitBreakControl = new() { reserveForPlayer = enabled };
        pending = () =>
        {
            if (game.Zone != zone || game.Opening != opening || game.LastRun != run || room.Session.PullId != pull || controls.Busy)
            {
                Notice("练习状态已变化，请重新选择。", true);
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
            controls.BeginFromPanel(command, OnResult);
        };
        void OnResult(ControlOutcome result)
        {
            if (!result.Succeeded) Notice(result.Message, true);
            else if (action == "returnToOpening") Notice("已返回所选起点。");
            else if (action == "start" && game.Opening != null) Notice("队伍已就位，可以开始倒计时。");
        }
    }

    public override void Draw()
    {
        KeepPanelVisible();
        if (unavailable() is { } reason) { ImGui.TextWrapped(reason); return; }
        if (plugin.Controls is not { } controls || Plugin.Game is not { } game)
        {
            ImGui.TextDisabled("练习功能正在初始化…");
            return;
        }

        var mp = Plugin.Multiplayer;
        var inRoom = mp.InSession;
        var owner = !inRoom || mp.IsHost;
        var active = game.ActiveScenario;
        var opening = game.Opening;
        var current = (object?)opening ?? active ?? (object?)game.Zone;
        if (!ReferenceEquals(current, context))
        {
            confirm = null;
            context = current;
            dutyRevision = -1;
        }
        if (controls.Revision != dutyRevision)
        {
            duty = inRoom ? null : controls.SelectedDuty();
            selectedPhase = inRoom ? "" : controls.SelectedPhase;
            dutyRevision = controls.Revision;
        }

        var counting = PullCountdown.Remaining(game);
        var countingDown = counting is > 0 || opening?.Requested == true;
        var waiting = active == null && !countingDown;
        var ready = game.ZoneReady;
        var busy = pending != null || controls.Busy;
        var training = duty?.id == "training";
        var state = game.Zone == null ? "未入场" : !ready ? "载入中" : busy ? "处理中" : countingDown ? "开场倒计时" :
            active != null ? game.Paused ? "已暂停" : game.Status switch
            {
                SessionStatus.Succeeded => "已完成",
                SessionStatus.CompletedWithMistake => "已完成",
                SessionStatus.Failed or SessionStatus.CompletedFailed => "本轮结束",
                _ => "练习中"
            } : opening != null ? inRoom && !owner ? "等待房主" : game.CanPull ? "已就位" : "等待队伍" : "准备中";
        var statusColor = countingDown ? Gold : active != null || opening != null ? Good : Quiet;
        Header(state, statusColor, inRoom ? owner ? "房主" : "队员" : "单人", active != null && !countingDown ? game.Events.Elapsed : null);
        if (game.Zone == null)
        {
            ImGui.Separator();
            ImGui.TextWrapped(inRoom ? "请在桌面控制台确认队伍和练习起点，等待房主安排入场。" :
                "在桌面控制台选择副本和职业。进入场地后，可在这里选择起点、开倒计时和重来。");
            ImGui.TextDisabled("输入 /tataruhelper 可随时开关控制台");
            DrawNotice();
            return;
        }

        var title = game.Zone == DragonsongZone.Instance ? "龙诗绝境战" : game.Zone == FruZone.Instance ? "伊甸绝境战" : duty?.name ?? game.Zone.Name;
        ImGui.Separator();
        ImGui.TextColored(Gold, title);
        if (Plugin.ObjectTable.LocalPlayer is { } local)
        {
            var job = local.ClassJob.ValueNullable?.Name.ExtractText();
            if (!string.IsNullOrEmpty(job)) { ImGui.SameLine(); ImGui.TextColored(Quiet, $"  {job}  Lv.{local.Level}"); }
        }

        string? phase = null;
        if (!inRoom && waiting && duty != null && !compact)
            PhasePicker(duty, busy || !ready);
        else
        {
            phase = inRoom ? ProjectRoomDuty.FromWire(mp.Session.ScenarioIndex)?.Title :
                duty?.phases.FirstOrDefault(x => x.id == selectedPhase)?.name;
            if (!string.IsNullOrEmpty(phase)) ImGui.TextWrapped(phase);
        }
        if (!compact && active != null && !countingDown)
        {
            var now = active switch
            {
                DragonsongRun dragon => dragon.Current.DisplayName(),
                FruEncounterScenario eden => EdenPhaseName(eden.CombatPhase),
                _ => null
            };
            if (!string.IsNullOrEmpty(now) && now != phase) ImGui.TextColored(Quiet, "当前  " + now);
        }

        ImGui.Spacing();
        ImGui.BeginDisabled(busy);
        if (confirm != null) ConfirmAction(inRoom, owner);
        else if (active is DragonsongRun { ShowingVictory: true } && owner)
        {
            if (Button("victory", PracticeIcon.Victory, "跳过胜利演出", Width, "跳过托尔丹倒下动作。", color: Primary)) Send("victory");
        }
        else if (countingDown)
        {
            var label = counting is > 0 ? $"距离开战还有 {PullCountdown.DisplaySeconds(counting.Value)} 秒" : "等待开战";
            if (Button("cancel", PracticeIcon.Countdown, owner ? label + "   ·   取消" : label, Width,
                owner ? "停止倒计时并返回本次选择的开场。" : "房主掌握倒计时，队员无需操作。", !owner, Enabled))
                Send("returnToOpening");
        }
        else if (active != null)
        {
            if (Button("retry", PracticeIcon.Reset, training ? "结束木人练习" : "返回所选开场", Width,
                owner ? "结束这一轮并回到准备状态。" : "只有房主可以让全队重来。", !owner))
                confirm = training || !game.ManualPulls || game.LastRun?.Interactive != true ? "reset" : "returnToOpening";
        }
        else if (opening != null || inRoom)
        {
            var canPull = owner && (inRoom ? mp.CanBeginCountdown : game.CanPull);
            var label = !owner ? "等待房主开始倒计时" : canPull ? $"开始倒计时   ·   {PullCountdown.Seconds} 秒" :
                mp.WaitingForEntry > 0 ? $"等待 {mp.WaitingForEntry} 名队员入场" : "等待队伍就位";
            if (Button("pull", PracticeIcon.Countdown, label, Width,
                canPull ? "倒数结束时开战。倒数期间可取消。" : "全员进入场地并同步后，由房主发起。", !canPull, Primary, large: true)) Send("pull");
        }
        else if (training || duty != null)
        {
            if (compact) PhasePicker(duty!, busy || !ready);
            ImGui.TextDisabled(training ? "选择木人配置即可开始" : "选择练习起点后可发起倒计时");
        }

        if (ready)
        {
            ImGui.Spacing();
            DrawTools(game, controls, mp, active != null, countingDown);
        }
        if (!compact && confirm == null)
        {
            ImGui.Separator();
            var exit = inRoom ? owner ? "全队返回旅馆" : "离开房间并返回旅馆" : "返回旅馆";
            if (Button("exit", PracticeIcon.Leave, exit, Width, "需要再次确认，不会误触立即退出。")) confirm = "leave";
        }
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
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, Width - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2));
        if (ImGui.SmallButton(label)) compact = !compact;
    }

    private void PhasePicker(DutyInfo info, bool disabled)
    {
        var selected = info.phases.FirstOrDefault(p => p.id == selectedPhase);
        ImGui.BeginDisabled(disabled);
        ImGui.SetNextItemWidth(Width);
        if (ImGui.BeginCombo("##entry", selected?.name ?? (info.id == "training" ? "选择木人配置…" : "选择练习起点…")))
        {
            foreach (var phase in info.phases)
            {
                ImGui.BeginDisabled(!phase.available);
                if (ImGui.Selectable(phase.name + "###" + phase.id, phase == selected) && phase.available && !disabled)
                    Send("start", phase: phase.id, seed: Plugin.Game.Opening?.Parameters.Seed ?? Random.Shared.Next());
                if (phase == selected) ImGui.SetItemDefaultFocus();
                ImGui.EndDisabled();
                if (!phase.available && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(phase.validation);
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("切换起点会保留本轮种子。团灭后也会回到所选起点。");
    }

    private void DrawTools(Game game, GameRuntimeControlAdapter controls, MultiplayerManager mp, bool active, bool counting)
    {
        var room = mp.InSession;
        var ai = room ? mp.DebugBotControlled : controls.LocalAi;
        var medicine = controls.MedicineItem;
        var width = Half;
        var medicineTip = ai ? "托管时由 AI 管理爆发药。" : !active || medicine == 0 ? "等待职业战斗模型就绪。" :
            "使用当前职业的练习爆发药，不消耗背包物品。";
        if (Button("potion", PracticeIcon.Medicine, "爆发药", width, medicineTip, !active || ai || medicine == 0 || game.Paused, item: medicine))
            Send("medicine");
        ImGui.SameLine();
        var canToggle = room ? mp.CanChangeLiveSeatAi && mp.OwnAiConfirmed : ai || controls.CanEnableLocalAi;
        if (Button("ai", PracticeIcon.Assist, ai ? "AI 托管中" : "AI 托管", width,
            canToggle ? "切换自己座位的 AI 控制。" : room ? "请等待开战和座位同步。" : "本地托管需要在准备期间开启。",
            !canToggle, ai ? Enabled : Base)) Send("setPlayerAi", !ai);
        if (compact) return;

        var brief = game.World.Teaching.BriefEnabled;
        if (Button("brief", PracticeIcon.Briefing, brief ? "简述已开" : "机制简述", width,
            "显示与自己有关的机制提示。", color: brief ? Enabled : Base)) Send("setBriefing", !brief);
        ImGui.SameLine();
        if (room)
        {
            var members = mp.Session.ClaimedBy.Count;
            Button("room", PracticeIcon.Party, $"{members} 人联机", width, "显示实际占用座位的玩家数。队伍设置在桌面控制台。", true);
        }
        else
        {
            if (Button("god", PracticeIcon.Invincible, game.GodMode ? "无敌已开" : "无敌练习", width,
                "只在单人练习中防止死亡，仍然记录失误。", color: game.GodMode ? Enabled : Base)) Send("setInvincible", !game.GodMode);
            var teach = game.World.Teaching.Enabled;
            if (Button("teach", PracticeIcon.Teaching, teach ? "教学已开" : "机制教学", width,
                "切换本地机制教学标记与说明。", color: teach ? Enabled : Base)) Send("setTeaching", !teach);
            ImGui.SameLine();
            var reserve = game.World.Party.LimitBreak.BotUsageDisabled;
            if (Button("lb", PracticeIcon.LimitBreak, reserve ? "已保留 LB" : "保留 LB", width,
                "开启后 AI 不会主动使用极限技，留给你手动释放。", color: reserve ? Enabled : Base)) Send("setLimitBreak", !reserve);
            if (!counting)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Quiet, "机制速度");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(Width);
                if (ImGui.BeginCombo("##speed", $"{game.EventTimeScale:0.##} 倍"))
                {
                    foreach (var speed in Speeds)
                        if (ImGui.Selectable($"{speed:0.##} 倍", game.EventTimeScale == speed)) Send("setSpeed", speed: speed);
                    ImGui.EndCombo();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("只调整单人机制时间轴。开场倒计时保持正常速度。");
            }
        }
    }

    private static readonly float[] Speeds = [.5f, .75f, 1, 1.25f, 1.5f, 2];

    private void ConfirmAction(bool inRoom, bool owner)
    {
        var leaving = confirm == "leave";
        var question = leaving ? inRoom && owner ? "结束练习，让全队返回旅馆？" : "确定离开练习并返回旅馆？" :
            inRoom ? "结束本轮，让全队回到所选起点？" : "确定结束这一轮练习？";
        ImGui.TextColored(Amber, question);
        var width = Half;
        if (Button("yes", leaving ? PracticeIcon.Leave : PracticeIcon.Reset, leaving ? "确认离开" : "确认结束", width,
            question, color: Danger))
        {
            Send(confirm!);
            confirm = null;
        }
        ImGui.SameLine();
        if (Button("no", PracticeIcon.Ready, "取消", width, "保留当前练习。")) confirm = null;
    }

    private void DrawNotice()
    {
        if (notice == null || Environment.TickCount64 >= noticeUntil) return;
        ImGui.PushStyleColor(ImGuiCol.Text, errorNotice ? Amber : Good);
        ImGui.TextWrapped(notice);
        ImGui.PopStyleColor();
    }

    private bool Button(string id, PracticeIcon icon, string label, float width, string tip,
        bool disabled = false, Vector4? color = null, bool large = false, uint item = 0)
    {
        var normal = color ?? Base;
        var height = Em * (large ? 2.65f : 2.05f);
        ImGui.PushStyleColor(ImGuiCol.Button, normal);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(normal, Vector4.One, .13f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(normal, Vector4.UnitW, .17f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * ImGuiHelpers.GlobalScale);
        ImGui.BeginDisabled(disabled);
        var pressed = ImGui.Button("###practice-" + id, new(width, height));
        var min = ImGui.GetItemRectMin();
        var size = Em * (large ? 1.85f : 1.48f);
        var text = ImGui.CalcTextSize(label);
        var x = MathF.Max(.32f * Em, (width - text.X - size - .42f * Em) / 2);
        var origin = min + new Vector2(x, (height - size) / 2);
        icons.Paint(icon, origin, size, item: item);
        ImGui.GetWindowDrawList().AddText(min + new Vector2(x + size + .42f * Em, (height - text.Y) / 2),
            ImGui.GetColorU32(ImGuiCol.Text), label);
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(3);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tip);
        return pressed && !disabled;
    }

    private static string? EdenPhaseName(EdenPhase phase) => phase switch
    {
        EdenPhase.Fatebreaker => "P1  命运破坏者",
        EdenPhase.Usurper => "P2  希瓦·米特隆",
        EdenPhase.Ice => "P2.5  永久冰晶",
        EdenPhase.Oracle => "P3  暗之巫女",
        EdenPhase.Both => "P4  双首领",
        EdenPhase.Pandora => "P5  潘多拉",
        _ => null
    };
}
