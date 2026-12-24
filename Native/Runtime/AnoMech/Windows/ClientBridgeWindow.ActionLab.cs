using System;
using System.Numerics;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Scenarios.ActionLab;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Windows;

public sealed partial class ClientBridgeWindow
{
    private readonly ActionLabInput labInput = new();
    private ActionLabScenario? labFrame;
    private LabState? labState;
    private LabAim labAim;
    private Vector3? labCursor;
    private bool labGuide, labEnded;
    private int? labRole;
    private ActionBoon? labUpgrade;
    private long labFeedbackUntil;
    private string labFeedback = "";
    private bool LabBusy => pending != null || plugin.Controls is not { Busy: false } ||
        Plugin.Multiplayer?.InSession != false || unavailable() != null;

    internal void DispatchLabInput()
    {
        var game = Plugin.Game;
        if (game?.ActiveScenario is not ActionLabScenario run)
        {
            if (labFrame != null)
            {
                labInput.Clear();
                labFrame = null;
                labCursor = null;
                labFeedbackUntil = 0;
            }

            return;
        }
        if (run != labFrame)
        {
            labInput.Clear();
            labFrame = run;
            labCursor = null;
            labFeedbackUntil = 0;
            labRole = null;
            labUpgrade = null;
            labEnded = false;
            labState = null;
            IsOpen = false;
        }
        if (labState != run.State)
        {
            labState = run.State;
            if (run.State is LabState.Choosing or LabState.Reward)
            {
                labInput.Clear();
                labUpgrade = null;
                labRole = null;
                confirm = null;
                IsOpen = true;
            }
        }
        run.Aim = labAim;
        if (!labEnded && run.State is LabState.Won or LabState.Lost or LabState.Failed)
        {
            labEnded = true;
            IsOpen = true;
        }
        if (labRole is { } role)
        {
            labRole = null;
            if (run.State == LabState.Ready && ActionLabInput.Enabled(game, LabBusy)) run.Book.SelectedRole = role;
        }
        run.Cursor = labCursor;
        run.SelectedTarget = Plugin.TargetManager.Target?.GameObjectId ?? 0;
        if (labUpgrade is { } boon)
        {
            labUpgrade = null;
            if (ActionLabInput.Enabled(game, LabBusy)) run.Upgrade(boon);
        }
        var response = labInput.Dispatch(game, plugin.Controls?.Revision ?? -1, LabBusy, Environment.TickCount64);
        if (response == null) return;
        labFeedback = response switch
        {
            ActionResponse.Recovering => "动作尚未恢复",
            ActionResponse.Spent => "技能冷却中",
            ActionResponse.Blocked => run.Note.Length > 0 ? run.Note : "当前无法行动",
            _ => ""
        };
        labFeedbackUntil = Environment.TickCount64 + 450;
    }

    private void OfferLab(ActionButton button)
    {
        if (plugin.Controls is { } controls && Plugin.Game is { ActiveScenario: ActionLabScenario } game)
            labInput.Offer(game, controls.Revision, LabBusy, button, Environment.TickCount64);
    }

    internal void LabCommand(string command)
    {
        switch (command)
        {
            case "light": OfferLab(ActionButton.Light); break;
            case "heavy": OfferLab(ActionButton.Heavy); break;
            case "step": OfferLab(ActionButton.Step); break;
            case "comet": OfferLab(ActionButton.Comet); break;
            case "blade": OfferLab(ActionButton.Blade); break;
        }
    }

    private void DrawLabPanel(Game game, bool busy)
    {
        var run = game.ActiveScenario as ActionLabScenario;
        ImGui.TextColored(Gold, "动作练习场");
        ImGui.SameLine();
        ImGui.TextColored(Quiet, run?.Name ?? (game.ZoneReady ? "选择模式" : "正在入场"));
        ImGui.Separator();
        ImGui.BeginDisabled(busy || !game.ZoneReady);
        if (confirm != null) ConfirmAction(false, true);
        else
        {
            if (run == null)
            {
                ImGui.TextWrapped("按当前 100 级职业配发 PvP 技能组。首次命中后开战。");
                if (duty?.id == ActionLabDuty.Id)
                    foreach (var phase in duty.phases)
                        if (Button("lab-" + phase.id, PracticeIcon.Ready, phase.name, Width, phase.validation,
                                !phase.available, phase.id == ActionLabDuty.Drill ? Primary : Base))
                            Send("start", phase: phase.id, seed: phase.id == ActionLabDuty.Rogue ? 0 : ActionLabDuty.Seed, dutyId: ActionLabDuty.Id);
            }
            else
            {
                if (Button("lab-close", PracticeIcon.Ready, "收起设置", Width, "使用游戏原有热键操作。输入 /tataruhelper 可再次打开。", color: Primary)) IsOpen = false;
                if (run.Adventure is { } current)
                {
                    DrawAdventureSummary(current);
                    if (run.Ready) DrawLabRole(run);
                }
                else if (run.Ready) DrawLabUpgrades(run);
                if (run.State is LabState.Won or LabState.Lost or LabState.Failed)
                    ImGui.TextColored(run.State == LabState.Won ? Good : Amber, run.State switch
                    { LabState.Won => run.Adventure != null ? "四场全胜，冒险完成" : "对练完成", LabState.Lost => "你倒下了", _ => run.Note });
                ImGui.TextWrapped($"伤害 {run.ActionDamage:N0}  ·  命中 {run.Landed}/{run.Attacks}  ·  治疗 {run.Healing:N0}（吸血 {run.Drained:N0}）");
                ImGui.TextWrapped($"闪避 {run.Evades}  ·  反击 {run.Counters}  ·  中招 {run.Caught}");
                if (run.UsedInvincibility) ImGui.TextColored(Amber, "本轮使用过无敌练习");
                var half = Half;
                if (Button("lab-retry", PracticeIcon.Reset, "重来", half, "重置生命、敌人和连段。"))
                    Send("restart", seed: run.Mode == ActionLabDuty.Rogue ? 0 : ActionLabDuty.Seed, dutyId: ActionLabDuty.Id);
                ImGui.SameLine();
                if (Button("lab-modes", PracticeIcon.Duty, "换模式", half, "结束这一轮并返回模式选择。")) Send("reset");
            }
            ImGui.Separator();
            ImGui.TextColored(Quiet, "瞄准方式");
            var aim = (int)labAim;
            ImGui.SetNextItemWidth(Width);
            if (ImGui.Combo("##lab-aim", ref aim, "前方辅助\0严格面向\0鼠标指向地面\0\0"))
                labAim = (LabAim)aim;
            ImGui.TextWrapped(labAim switch
            {
                LabAim.Assist => "朝前方 36° 内的目标修正方向，优先选中目标。",
                LabAim.Facing => "沿角色面向出手，起手后可边走边打。",
                _ => "指向场地确定方向，移到动作栏时保留瞄点。未指向地面时沿面向。"
            });
            ImGui.Checkbox("显示教学范围和闪步落点", ref labGuide);
            ImGui.TextWrapped("使用游戏热键栏。精准闪避后，4 秒内下一次职业攻击获得反击加成。输入 /tataruhelper 查看本局或退出。");
            if (run is { Ready: true } && Button("lab-god", PracticeIcon.Invincible, game.GodMode ? "关闭本轮无敌" : "开启本轮无敌",
                    Width, "仍会记录中招次数。重来或离场时恢复练习前的设置。", color: game.GodMode ? Enabled : Base))
                Send("setInvincible", !game.GodMode);
            if (Button("lab-leave", PracticeIcon.Leave, "返回旅馆", Width, "结束练习并返回旅馆。")) confirm = "leave";
        }
        ImGui.EndDisabled();
        DrawNotice();
    }

    private void DrawLabUpgrades(ActionLabScenario run)
    {
        var book = run.Book;
        var rules = book.Rules;
        ImGui.Separator();
        ImGui.TextColored(Gold, $"局内强化   {rules.Points} 点    命中 {rules.Progress}/{ActionRules.HitsPerPoint}");
        ImGui.TextWrapped($"吸血 {rules.DrainPercent}%  ·  急速 +{rules.HastePercent}%  ·  每轮重置");
        void Boon(ActionBoon boon, string label, string tip, bool right = false)
        {
            if (right) ImGui.SameLine();
            int rank = rules.Rank(boon), max = ActionRules.Limit(boon);
            ImGui.BeginDisabled(rules.Points == 0 || rank >= max || labUpgrade != null || Plugin.Game.Paused);
            if (ImGui.Button($"{label}  {rank}/{max}###lab-boon-{boon}", new(Half, Em * 1.85f))) labUpgrade = boon;
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tip);
        }
        Boon(ActionBoon.Comet, rules.Rank(ActionBoon.Comet) == 0 ? "魔彗星" : "陨石", "目标周围的范围魔法。第二次强化为自身周围的陨石。");
        Boon(ActionBoon.Blade, rules.Rank(ActionBoon.Blade) == 0 ? "魔法剑·石化" : "魔法剑·核爆", "近战单体攻击。第二次强化后提高后续伤害。", true);
        Boon(ActionBoon.Drain, "吸血 +8%", "按实际扣除的生命值回复，最多 40%。");
        Boon(ActionBoon.Haste, "急速 +15%", "缩短后续技能的读条和复唱时间。", true);
        Boon(ActionBoon.Surge, "终结爆发", "连击终结或精准反击命中后，3 秒内威力提高 50%。");
        DrawLabRole(run);
    }

    private void DrawLabRole(ActionLabScenario run)
    {
        var book = run.Book;
        ImGui.Separator();
        ImGui.TextColored(Quiet, "职能技能（开战前可换）");
        ImGui.BeginDisabled(run.PartyEngaged);
        int selected = book.SelectedRole;
        ImGui.SetNextItemWidth(Width);
        if (ImGui.Combo("##pvp-role", ref selected, string.Join('\0', Array.ConvertAll(book.RoleActions, book.Name)) + "\0\0")) labRole = selected;
        ImGui.EndDisabled();
        if (book.Loadout.Buttons[0] is 29058 or 29416) ImGui.TextWrapped("需要队友的卫护或闭式舞姿在单人场不可用。");
        var info = Environment.TickCount64 < labFeedbackUntil && labFeedback.Length > 0 ? labFeedback : run.Note;
        if (info.Length > 0) ImGui.TextColored(Quiet, info);
    }

    internal void DrawActionLab()
    {
        if (Plugin.Game is not { Mode: SessionMode.Local, ActiveScenario: ActionLabScenario run } game ||
            game.Zone != ActionLabZone.Instance || !game.ZoneReady || Plugin.GameGui.GameUiHidden || labFrame != run || !run.Ready) return;
        if (labAim != LabAim.Cursor) labCursor = null;
        else if (!ImGui.GetIO().WantCaptureMouse && !ImGui.GetIO().AppFocusLost)
            labCursor = Plugin.GameGui.ScreenToWorld(ImGui.GetMousePos(), out var world, 100f)
                ? ActionLabInput.Floor(game.World.Coordinates.ToLocal(world)) : null;
        if (labGuide && game.Player is { } player) ActionLabOverlay.Draw(game, run, player);
    }
}
