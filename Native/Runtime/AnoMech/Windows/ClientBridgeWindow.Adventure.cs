using System;
using System.Numerics;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Scenarios.ActionLab;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AnoMech.Windows;

public sealed partial class ClientBridgeWindow
{
    // ImGui only queues a decision. A retry, a different client or a phase
    // transition invalidates it before any status, enemy or hotbar can change.
    private void Decide(ActionLabScenario run, Func<bool> apply)
    {
        if (LabBusy || plugin.Controls is not { } controls) return;
        var revision = controls.Revision;
        var state = run.State;
        pending = () =>
        {
            if (LabBusy || controls.Revision != revision || run.State != state ||
                Plugin.Game is not { Mode: SessionMode.Local, ZoneReady: true, Paused: false } game ||
                game.ActiveScenario != run || !run.HoldCombatClock) return;
            if (!apply()) { Notice("选择已变化，请重新选择。", true); return; }
            if (!run.HoldCombatClock) IsOpen = false;
        };
    }

    private static void DrawAdventureSummary(LabAdventure adventure)
    {
        ImGui.TextColored(Gold, $"第 {adventure.Round}/{LabAdventure.Rounds} 场  ·  代币 {adventure.Tokens}");
        if (adventure.Opening is { } opening)
        {
            ImGui.TextColored(Good, opening.Name + (opening.Blessing == LabBlessing.Rabbit ? $"  ·  剩余 {adventure.Reveals} 次" : ""));
            ImGui.TextWrapped(opening.Effect);
        }
        if (adventure.Deferred != null) ImGui.TextWrapped($"下次获胜取回「{adventure.Deferred.Name}」和一件同类遗物。");
        foreach (var relic in adventure.Owned)
        {
            ImGui.TextColored(Quiet, relic.Name);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(relic.Effect);
        }
    }

    private static bool AtAdventureChoice => Plugin.Game is
        { Mode: SessionMode.Local, ZoneReady: true, ActiveScenario: ActionLabScenario
            { Adventure: not null, State: LabState.Choosing or LabState.Reward } };

    public override bool DrawConditions() => !AtAdventureChoice;
    internal Window CreateAdventureWindow() => new AdventureWindow(this);

    // Share the command/visibility owner with /tataruhelper. The bridge's
    // saved position, narrow size constraints and controls stay independent.
    private sealed partial class AdventureWindow : Window
    {
        private static readonly Vector4 Sky = new(.51f, .81f, 1, 1);
        private static readonly Vector4 Pane = new(.085f, .115f, .155f, .99f);
        private readonly ClientBridgeWindow bridge;
        private LabAdventure? shown;
        private int round;
        private LabOpening? blessing;
        private LabRelic? item;
        private LabChoice? decision;

        internal AdventureWindow(ClientBridgeWindow bridge) : base("塔塔露帮手   ·   肉鸽冒险###TataruAdventure")
        {
            this.bridge = bridge;
            Flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking;
            RespectCloseHotkey = false;
            ShowCloseButton = false;
        }

        public override void PreOpenCheck()
        {
            IsOpen = bridge.IsOpen && AtAdventureChoice;
            if (!AtAdventureChoice) shown = null;
        }

        public override void PreDraw()
        {
            var view = ImGui.GetMainViewport();
            var limit = view.WorkSize * .95f;
            ImGui.SetNextWindowPos(view.WorkPos + view.WorkSize * .5f, ImGuiCond.Appearing, new Vector2(.5f));
            ImGui.SetNextWindowSize(Vector2.Min(new(66 * Em, 35 * Em), limit), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(Vector2.Min(new(31 * Em, 21 * Em), limit), limit);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Em, .72f * Em));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(.62f * Em, .46f * Em));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, .34f * Em);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Pane);
            ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(.11f, .25f, .28f, 1));
        }

        public override void PostDraw()
        {
            ImGui.PopStyleColor(2);
            ImGui.PopStyleVar(3);
        }

        private void ResetPick()
        {
            item = null;
            decision = null;
        }

        private void Commit(ActionLabScenario run, LabChoice choice, LabRelic? relic = null) =>
            bridge.Decide(run, () =>
            {
                if (!run.ChooseReward(choice, relic)) return false;
                ResetPick();
                return true;
            });

        public override void Draw()
        {
            if (Plugin.Game is not { Player: { } player, ActiveScenario: ActionLabScenario { Adventure: { } a } run } game) return;
            KeepPanelVisible();
            if (shown != a || round != a.Round)
            {
                shown = a;
                round = a.Round;
                blessing = null;
                ResetPick();
                bridge.confirm = null;
            }
            if (bridge.unavailable() is { } reason)
            {
                ImGui.TextWrapped(reason);
                bridge.DrawFault();
                return;
            }
            bool busy = bridge.LabBusy;
            DrawChoices(run, a, player.Health, player.MaxHealth, busy, busy || game.Paused || !run.HoldCombatClock);
            if (game.Paused) ImGui.TextColored(Amber, "游戏已暂停，恢复后可确认选择。");
            bridge.DrawNotice();
        }

        private void DrawChoices(ActionLabScenario run, LabAdventure a, uint health, uint maximum, bool busy, bool disabled)
        {
            Header(a, health, maximum);
            if (bridge.confirm != null)
            {
                ImGui.BeginDisabled(busy);
                bridge.ConfirmAction(false, true);
                ImGui.EndDisabled();
                return;
            }
            var height = MathF.Max(Em * 6, ImGui.GetContentRegionAvail().Y - 3.65f * Em);
            bool split = bridge.Width >= 54 * Em;
            float side = split ? MathF.Min(20 * Em, bridge.Width * .314f) : 0;
            float left = split ? bridge.Width - side - ImGui.GetStyle().ItemSpacing.X : 0;
            ImGui.BeginDisabled(disabled);
            if (ImGui.BeginChild($"###adventure-{a.Round}-{a.Rewarding}-{a.Picked}-{a.Pending?.Status}", new(left, height), false))
            {
                if (a.Rewarding) Rewards(run, a);
                else Openings(a);
                if (!split) { ImGui.Separator(); Details(run, a); }
            }
            ImGui.EndChild();
            ImGui.EndDisabled();
            if (split)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(.11f, .15f, .20f, 1));
                if (ImGui.BeginChild($"###adventure-inventory-{a.Round}", new(0, height), true)) Details(run, a);
                ImGui.EndChild();
                ImGui.PopStyleColor();
            }
            ImGui.Separator();
            Footer(run, a, busy, disabled);
        }

        private void Header(LabAdventure a, uint health, uint maximum)
        {
            ImGui.TextColored(Gold, a.Rewarding ? $"第 {a.Round} 场胜利   /   战利品" : "开局祝福   /   七选一");
            ImGui.SameLine();
            ImGui.TextColored(Good, "计时暂停");
            if (bridge.Width >= 39 * Em) ImGui.SameLine();
            ImGui.TextUnformatted($"{a.JobName}    生命 {health:N0} / {maximum:N0}");
            var tokens = a.Rewarding ? $"代币 {a.Tokens}   本场 +{a.Payout}" : $"全程 {LabAdventure.Rounds} 场";
            if (ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - ImGui.GetItemRectMax().X > ImGui.CalcTextSize(tokens).X + Em)
                ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(tokens).X);
            ImGui.TextColored(Gold, tokens);
            float gap = .35f * Em;
            float width = (bridge.Width + gap) / LabAdventure.Rounds - gap;
            var origin = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            for (int n = 1; n <= LabAdventure.Rounds; n++)
            {
                var start = origin + new Vector2((n - 1) * (width + gap), 0);
                var end = start + new Vector2(width, 1.86f * Em);
                bool next = n == a.NextRound, won = n < a.NextRound;
                string label = $"{n:00}   {LabAdventure.Encounter(n).Title}";
                if (ImGui.CalcTextSize(label).X + Em > width) label = LabAdventure.Encounter(n).Title;
                draw.AddRectFilled(start, end, ImGui.GetColorU32(next ? Enabled : won ? Primary : Base), .20f * Em);
                if (next) draw.AddRectFilled(new(start.X, end.Y - .11f * Em), end, ImGui.GetColorU32(Gold));
                draw.AddText((start + end - ImGui.CalcTextSize(label)) * .5f, ImGui.GetColorU32(next ? Gold : won ? Good : Quiet), label);
            }
            ImGui.Dummy(new(bridge.Width, 1.86f * Em));
        }

        private static void Details(ActionLabScenario run, LabAdventure a)
        {
            var encounter = a.Upcoming;
            ImGui.TextColored(Gold, $"第 {a.NextRound} 场   ·   {encounter.Title}");
            foreach (var spawn in encounter.Enemies)
                ImGui.TextUnformatted($"{(spawn.Enemy == LabOpponent.Stone ? "石像" : "骑士")}     {spawn.Health:N0}  生命");
            ImGui.TextWrapped(encounter.Hint);
            ImGui.Separator();
            if (a.Opening is not { } opening)
            {
                ImGui.TextColored(Sky, "战斗规则");
                ImGui.TextWrapped($"第一次命中后开战。第 8 格闪步，精准闪避后 4 秒内，下一次职业攻击威力 +{AdventureBalance.CounterPercent}%。");
                ImGui.TextWrapped($"范围直击对次要目标威力为 {AdventureBalance.SecondaryPercent}%，完美音调为 50%。祝福和遗物的增伤相加。");
                ImGui.Separator();
                ImGui.TextColored(Gold, "战利品");
                ImGui.TextWrapped($"前三场各得 10 枚代币和一次遗物三选一。{LabAdventure.RefreshPrice} 枚可刷新，{LabAdventure.ExtraPrice} 枚可加购一件。");
                ImGui.TextWrapped("生命、复唱和已开启的祝福效果带入下一场。");
                return;
            }
            ImGui.TextColored(Good, opening.Name + (opening.Blessing == LabBlessing.Rabbit ? $"    余 {a.Reveals} 次" : ""));
            ImGui.TextWrapped(opening.Effect);
            if (opening.Action != 0)
            {
                float cooldown = run.Slot(9).Remaining;
                ImGui.TextColored(Sky, cooldown > 0 ? $"第 10 格   复唱还剩 {cooldown:F1} 秒" : "第 10 格   技能已就绪");
            }
            if (a.Deferred is { } bait)
                ImGui.TextWrapped($"已暂存「{bait.Name}」，下次获胜取回并加送同类遗物。");
            ImGui.Separator();
            ImGui.TextColored(Gold, $"持有遗物   {a.Owned.Count}");
            if (a.Owned.Count == 0) ImGui.TextColored(Quiet, "尚未获得遗物");
            foreach (var relic in a.Owned)
            {
                var (family, color) = Family(relic);
                ImGui.TextColored(color, $"{family}   {relic.Name}");
                ImGui.TextWrapped(relic.Effect);
            }
        }
    }
}
