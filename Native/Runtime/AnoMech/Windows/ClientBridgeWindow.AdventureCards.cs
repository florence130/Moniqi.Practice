using System;
using System.Linq;
using System.Numerics;
using AnoMech.Scenarios.ActionLab;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Windows;

public sealed partial class ClientBridgeWindow
{
    private sealed partial class AdventureWindow
    {
        private static (string Name, Vector4 Color) Family(LabRelic relic) => relic.Family switch
        {
            LabFamily.Attack => ("进攻", Amber),
            LabFamily.Recovery => ("恢复", Good),
            _ => ("防护", Sky)
        };

        private static float CardHeight(float width, string effect) =>
            2.68f * Em + ImGui.CalcTextSize(effect, false, width - 1.6f * Em).Y;

        private bool Card(string id, string title, string tag, string effect, Vector4 accent, bool selected,
            float width, float height, PracticeIcon icon = PracticeIcon.Action, uint row = 0)
        {
            var bg = selected ? new Vector4(.105f, .29f, .285f, 1) : new Vector4(.143f, .183f, .235f, 1);
            ImGui.PushStyleColor(ImGuiCol.Button, bg);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(bg, accent, .14f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(bg, accent, .23f));
            bool pressed = ImGui.Button("###adventure-" + id, new(width, height));
            ImGui.PopStyleColor(3);
            if (!ImGui.IsItemVisible()) return pressed;
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            var draw = ImGui.GetWindowDrawList();
            draw.PushClipRect(min, max, true);
            var line = selected ? Good : accent;
            draw.AddRectFilled(min + new Vector2(.12f, .43f) * Em, min + new Vector2(.28f, 1.59f) * Em,
                ImGui.GetColorU32(line), .08f * Em);
            if (selected) draw.AddRect(min, max, ImGui.GetColorU32(Good), .34f * Em, .10f * Em);
            float x = min.X + .74f * Em;
            if (row != 0 && bridge.icons.Paint(icon, new(x, min.Y + .32f * Em), 1.42f * Em, row)) x += 1.68f * Em;
            var pos = new Vector2(x, min.Y + .52f * Em);
            draw.AddText(pos, ImGui.GetColorU32(selected ? Good : Gold), title);
            string label = selected ? $"已选  ·  {tag}" : tag;
            float start = pos.X + ImGui.CalcTextSize(title).X + .5f * Em;
            float right = max.X - .72f * Em;
            if (right - ImGui.CalcTextSize(label).X < start) label = selected ? "已选" : tag;
            draw.AddText(new(Math.Max(start, right - ImGui.CalcTextSize(label).X), pos.Y), ImGui.GetColorU32(line), label);
            draw.AddText(ImGui.GetFont(), Em, min + new Vector2(.76f, 2.02f) * Em,
                ImGui.GetColorU32(new Vector4(.89f, .92f, .96f, 1)), effect, width - 1.6f * Em);
            draw.PopClipRect();
            return pressed;
        }

        private void Openings(LabAdventure a)
        {
            var choices = a.Openings;
            bool columns = bridge.Width >= 36 * Em;
            float width = columns ? bridge.Half : bridge.Width;
            for (int i = 0; i < choices.Length;)
            {
                int count = columns && i + 1 < choices.Length ? 2 : 1;
                float w = count == 1 ? bridge.Width : width;
                float height = CardHeight(w, choices[i].Effect);
                if (count == 2) height = Math.Max(height, CardHeight(w, choices[i + 1].Effect));
                for (int j = 0; j < count; j++)
                {
                    if (j == 1) ImGui.SameLine();
                    var choice = choices[i++];
                    var (tag, color) = choice.Blessing switch
                    {
                        LabBlessing.Rabbit => ("代币 · 换宝", Gold),
                        LabBlessing.Fate => ("首胜 · 抽卡", Gold),
                        LabBlessing.Fishing => ("延迟收益", Gold),
                        LabBlessing.Veteran => ("职业就绪", Sky),
                        LabBlessing.Edge => ("第 10 格 · 扣血", Amber),
                        _ => ("第 10 格 · 主动", Good)
                    };
                    if (Card($"opening-{choice.Blessing}", choice.Name, tag, choice.Effect, color, choice == blessing,
                            w, height, row: choice.Action)) blessing = choice;
                }
            }
        }

        private void Relic(LabRelic relic, LabChoice choice, string label, string? extra = null)
        {
            var (family, color) = Family(relic);
            string effect = extra == null ? relic.Effect : relic.Effect + "\n" + extra;
            float width = bridge.Width;
            if (Card($"relic-{choice}-{relic.Status}", relic.Name, $"{family}  ·  {label}", effect, color,
                decision == choice && item == relic, width, CardHeight(width, effect), PracticeIcon.Status, relic.Status))
            {
                item = relic;
                decision = choice;
            }
        }

        private void Rewards(ActionLabScenario run, LabAdventure a)
        {
            if (a.Gained.Count > 0)
            {
                ImGui.TextColored(Good, "本场获得");
                ImGui.TextWrapped(string.Join("、", a.Gained.Select(r => r.Name)));
            }
            if (a.Pending is { } original)
            {
                ImGui.TextColored(Gold, a.CanDefer ? "现在领取，还是暂存到下场？" :
                    a.Alternative != null ? "任选一件保留，已消耗一次翻宝机会" : "保留这件遗物，或使用一次幸福兔祝福");
                if (a.Picked) ImGui.TextColored(Quiet, $"加购已支付 {LabAdventure.ExtraPrice} 枚代币，翻宝不再扣费。");
                Relic(original, LabChoice.Keep, a.CanDefer ? "立即领取" : "保留原件");
                if (a.CanDefer)
                    Relic(original, LabChoice.Defer, "以小钓大", "下场暂不生效。下次获胜时取回，并加送一件同类遗物。");
                else if (a.Alternative is { } other)
                    Relic(other, LabChoice.Replace, "换成这件");
                else if (a.CanReveal && ActionButton($"翻出另一件    ·    剩 {a.Reveals} 次", "reveal", bridge.Width, Enabled))
                    Commit(run, LabChoice.Reveal);
                Recap(run);
                return;
            }
            if (!a.Picked || a.CanBuy)
            {
                ImGui.TextColored(Gold, a.Picked ? "可额外购买一件，也可直接进入下一场" : "免费选择一件遗物，后续每场生效");
                foreach (var relic in a.Offers)
                    Relic(relic, LabChoice.Pick, a.Picked ? $"加购 {LabAdventure.ExtraPrice} 枚" : "免费");
                if (!a.Picked)
                {
                    if (ActionButton($"刷新候选    ·    {LabAdventure.RefreshPrice} 枚代币", "refresh", bridge.Width, Base, !a.CanRefresh))
                        Commit(run, LabChoice.Refresh);
                    if (a.Preview is { } preview)
                    {
                        ImGui.Separator();
                        ImGui.TextColored(Gold, "命运抽卡   ·   可放弃上方三选一");
                        Relic(preview, LabChoice.Fate, "明牌 ＋ 暗牌", "同时领取这件和另一件随机遗物，暗牌领取后揭晓。");
                    }
                }
            }
            else
            {
                if (a.Deferred is { } bait) ImGui.TextWrapped($"「{bait.Name}」已暂存。下次获胜时取回并额外获得一件同类遗物。");
                foreach (var gained in a.Gained)
                {
                    var (family, color) = Family(gained);
                    ImGui.TextColored(color, $"{family}   ·   {gained.Name}");
                    ImGui.TextWrapped(gained.Effect);
                }
                if (a.Round == LabAdventure.Rounds - 1)
                    ImGui.TextWrapped("这是最后一次奖励。剩余代币将在本局结束时清空。");
                else if (a.Offers.Count > 0)
                    ImGui.TextWrapped($"加购需 {LabAdventure.ExtraPrice} 枚代币，还差 {LabAdventure.ExtraPrice - a.Tokens} 枚。未使用的代币可留到下一场。");
            }
            if (a.CanContinue)
            {
                ImGui.Separator();
                ImGui.TextColored(Sky, "下一场准备");
                ImGui.TextWrapped("当前生命、复唱、充能和已开启的祝福效果将保留。遗物在进入下一场时生效。");
            }
            Recap(run);
        }

        private static void Recap(ActionLabScenario run)
        {
            ImGui.Separator();
            ImGui.TextColored(Sky, $"本场用时 {run.Duration:F1} 秒   ·   本局累计");
            ImGui.TextWrapped($"伤害 {run.ActionDamage:N0}    治疗 {run.Healing:N0}    精准闪避 {run.Evades} 次    反击 {run.Counters} 次    中招 {run.Caught} 次");
            if (run.UsedInvincibility) ImGui.TextColored(Amber, "本局使用过无敌练习");
        }

        private static bool ActionButton(string label, string id, float width, Vector4 color, bool disabled = false)
        {
            ImGui.BeginDisabled(disabled);
            ImGui.PushStyleColor(ImGuiCol.Button, color);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(color, Vector4.One, .12f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(color, Vector4.UnitW, .2f));
            var pressed = ImGui.Button($"{label}###adventure-{id}", new(width, Em * 2.12f));
            ImGui.PopStyleColor(3);
            ImGui.EndDisabled();
            return pressed;
        }

        private void Footer(ActionLabScenario run, LabAdventure a, bool busy, bool disabled)
        {
            float small = bridge.Width >= 37 * Em ? 6.2f * Em : 5.1f * Em;
            if (ActionButton("换模式", "modes", small, Base, busy)) bridge.confirm = "reset";
            ImGui.SameLine();
            if (ActionButton("返回旅馆", "leave", small, Base, busy)) bridge.confirm = "leave";
            ImGui.SameLine();
            if (!a.Rewarding)
            {
                var selected = blessing;
                if (ActionButton(selected == null ? "请选择开局祝福" : $"开始冒险   ·   {selected.Name}", "start",
                        bridge.Width, Primary, disabled || selected == null) && selected != null)
                    bridge.Decide(run, () => run.ChooseOpening(selected.Blessing));
                return;
            }

            bool canSkip = a.CanContinue;
            if (!canSkip || a.CanBuy)
            {
                var label = decision switch
                {
                    LabChoice.Fate => "确认抽取两件",
                    LabChoice.Keep => a.CanDefer ? "确认领取" : "保留原件",
                    LabChoice.Replace => "确认更换",
                    LabChoice.Defer => "确认暂存",
                    LabChoice.Pick when a.Picked => $"加购 · {LabAdventure.ExtraPrice} 枚",
                    LabChoice.Pick => $"选定   ·   {item?.Name}",
                    _ => canSkip ? "可选加购" : "请先选择"
                };
                if (ActionButton(label, "claim", canSkip ? bridge.Half : bridge.Width,
                    Primary, disabled || decision == null) && decision is { } selected)
                    Commit(run, selected, item);
                if (canSkip) ImGui.SameLine();
            }
            if (canSkip && ActionButton($"进入第 {a.Round + 1} 场", "continue", bridge.Width,
                    decision.HasValue ? Base : Primary, disabled))
                Commit(run, LabChoice.Continue);
        }
    }
}
