using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private sealed class FormationJob
        {
            public int Id { get; set; }
            public string Name => JobName(Id);
            public string Icon => "/MoniqiConsole;component/JobIcons/" + Id + ".png";
        }

        private string formationKey;
        private ComboBox[] formationJobs;
        private int formationPlayer;
        private string bonusRuntime;
        private AiBonusSettings savedBonuses;

        private static string RoleIconUri(int seatIndex, int jobId)
        {
            if (seatIndex >= 0 && seatIndex < 2) return "pack://application:,,,/MoniqiConsole;component/UiIcons/role_tank.png";
            if (seatIndex >= 2 && seatIndex < 4) return "pack://application:,,,/MoniqiConsole;component/UiIcons/role_healer.png";
            if (jobId == 23 || jobId == 31 || jobId == 38) return "pack://application:,,,/MoniqiConsole;component/UiIcons/role_pranged.png";
            if (jobId == 25 || jobId == 27 || jobId == 35 || jobId == 42) return "pack://application:,,,/MoniqiConsole;component/UiIcons/role_caster.png";
            return "pack://application:,,,/MoniqiConsole;component/UiIcons/role_melee.png";
        }

        private void RenderFormation(ControlClientView view, bool edenCombat)
        {
            var seats = current?.partySetup;
            bool visible = seats?.Length == 8 && current.dutyId == Id(Duty) &&
                (edenCombat || current.dutyId == "dragonsong" || current.dutyId == "top" || current.dutyId == "tea");
            FormationCard.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
            {
                bool canEdit = view.Can("setPartySetup");
                ApplyFormation.IsEnabled = canEdit;
                PresetRecommendedBtn.IsEnabled = canEdit;
                PresetStandardBtn.IsEnabled = canEdit;
                PresetDualCasterBtn.IsEnabled = canEdit;
                PresetHighMobilityBtn.IsEnabled = canEdit;
                var key = current.runtimeId + current.dutyId + current.dancePartnerSeat + "/" + string.Join("/", seats.Select(s =>
                    s.job + ":" + s.player + ":" + string.Join(",", s.choices)));
                if (key != formationKey)
                {
                    formationKey = key;
                    var recommendation = FormationRecommendation.ForDuty(current.dutyId);
                    PresetRecommendedBtn.Visibility = recommendation == null ? Visibility.Collapsed : Visibility.Visible;
                    PresetRecommendedBtn.Content = recommendation?.Label;
                    PresetRecommendedBtn.ToolTip = recommendation?.Describe(JobName);
                    RecommendationHint.Visibility = Visibility.Collapsed;
                    FormationSeats.Children.Clear();
                    formationPlayer = Array.FindIndex(seats, s => s.player);
                    formationJobs = new ComboBox[seats.Length];
                    for (int i = 0; i < seats.Length; i++)
                    {
                        var seat = seats[i];
                        var card = new Border
                        {
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(10, 7, 10, 8),
                            Margin = new Thickness(0, 0, i % 2 == 0 ? 8 : 0, 8),
                            BorderThickness = new Thickness(1)
                        };
                        card.SetResourceReference(Border.BackgroundProperty, seat.player ? "AccentSoft" : "CardAlt");
                        card.SetResourceReference(Border.BorderBrushProperty, seat.player ? "Accent" : "Line");

                        var panel = new StackPanel();
                        var roleColor = i < 2 ? "#5B9BF3" : i < 4 ? "#4CC38A" : "#E56E6E";
                        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };

                        var leftHeader = new StackPanel { Orientation = Orientation.Horizontal };
                        var roleImg = new Image
                        {
                            Width = 16,
                            Height = 16,
                            Margin = new Thickness(0, 0, 5, 0),
                            Source = new BitmapImage(new Uri(RoleIconUri(i, seat.job)))
                        };
                        RenderOptions.SetBitmapScalingMode(roleImg, BitmapScalingMode.HighQuality);
                        leftHeader.Children.Add(roleImg);
                        leftHeader.Children.Add(new TextBlock
                        {
                            Text = Seats[i],
                            FontSize = 12,
                            FontWeight = FontWeights.Bold,
                            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(roleColor)),
                            Margin = new Thickness(0, 0, 6, 0)
                        });
                        header.Children.Add(leftHeader);

                        var badge = new TextBlock
                        {
                            Text = seat.player ? "主控" : "AI",
                            FontSize = 11,
                            HorizontalAlignment = HorizontalAlignment.Right,
                            FontWeight = seat.player ? FontWeights.SemiBold : FontWeights.Normal
                        };
                        badge.SetResourceReference(TextBlock.ForegroundProperty, seat.player ? "Gold" : "Muted");
                        DockPanel.SetDock(badge, Dock.Right);
                        header.Children.Insert(0, badge);

                        panel.Children.Add(header);
                        var box = new ComboBox
                        {
                            ItemsSource = seat.choices.Select(id => new FormationJob { Id = id }).ToArray(),
                            ItemTemplate = (DataTemplate)FindResource("FormationJob"),
                            SelectedValuePath = "Id",
                            SelectedValue = seat.job,
                            MinHeight = 31,
                            IsEnabled = !seat.player && seat.choices.Length > 1
                        };
                        formationJobs[i] = box;
                        panel.Children.Add(box);
                        card.Child = panel;
                        FormationSeats.Children.Add(card);
                    }
                    foreach (var box in formationJobs) box.SelectionChanged += (sender, args) =>
                    {
                        RecommendationHint.Visibility = Visibility.Collapsed;
                        UpdatePartner();
                    };
                    UpdatePartner(current.dancePartnerSeat ?? -1);
                }
            }
            else
            {
                formationKey = null;
            }

            RenderAiBonuses(view);
            RenderLiveParty(view);
        }

        private void RenderAiBonuses(ControlClientView view)
        {
            var saved = current?.aiBonuses;
            bool room = RoomDisplay.InRoom(current);
            bool visible = saved?.IsValid() == true;
            AiBonusCard.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible)
            {
                savedBonuses = null;
                return;
            }
            var onRoomPage = RoomsPage.Visibility == Visibility.Visible;
            var slot = onRoomPage ? RoomAiBonusSlot : LocalAiBonusSlot;
            if (slot.Child != AiBonusCard)
            {
                (onRoomPage ? LocalAiBonusSlot : RoomAiBonusSlot).Child = null;
                slot.Child = AiBonusCard;
            }
            bool guest = room && !current.room.host;
            bool advanced = current.capabilities.Contains(ControlContract.AiSettingsFeature);
            AiAdvanced.Visibility = advanced ? Visibility.Visible : Visibility.Collapsed;
            var scope = current.runtimeId + (guest ? "/guest" : room ? "/host" : "/local");
            // Keep an unsaved local outfit or voice choice when the host edits combat settings.
            bool changedScope = bonusRuntime != scope || savedBonuses == null;
            bool combatChanged = changedScope || savedBonuses.damagePercent != saved.damagePercent ||
                savedBonuses.healingPercent != saved.healingPercent || savedBonuses.healingPriority != saved.healingPriority ||
                savedBonuses.autoStop != saved.autoStop;
            bool appearanceChanged = changedScope || savedBonuses.muteVoices != saved.muteVoices || savedBonuses.model != saved.model;
            if (combatChanged || appearanceChanged)
            {
                bonusRuntime = scope;
                savedBonuses = saved.Copy();
            }
            if (combatChanged)
            {
                AiDamageBonus.Value = saved.damagePercent;
                AiHealingBonus.Value = saved.healingPercent;
                AiHealingPriority.Value = saved.healingPriority;
                AiAutoStop.IsChecked = saved.autoStop;
            }
            if (appearanceChanged)
            {
                AiMuteVoices.IsChecked = saved.muteVoices;
                AiModel.SelectedIndex = AiBonusSettings.IsNpc(saved.model) ? AiBonusSettings.NpcLookup : saved.model;
                AiNpcQuery.Text = AiBonusSettings.IsNpc(saved.model) ? saved.model.ToString() : "";
            }
            AiBonusHint.Text = !advanced ? (guest ? "伤害和治疗提升跟随房主。" : "当前插件支持调整伤害和治疗提升。")
                : guest ? "战斗设置跟随房主。语音和模型可单独调整，仅对本机生效。"
                : room ? "战斗设置同步全队。语音和模型仅对本机生效。"
                : "进本前可保存。0 档沿用原治疗策略，档位越高越早治疗。";
            SaveAiBonusButton.Visibility = ResetAiBonusButton.Visibility = guest && !advanced ? Visibility.Collapsed : Visibility.Visible;
            AiDamageBonus.IsEnabled = AiHealingBonus.IsEnabled = AiHealingPriority.IsEnabled = AiAutoStop.IsEnabled =
                !guest && view.Can("setAiBonuses");
            AiNpcQuery.IsEnabled = AiModel.IsEnabled = AiMuteVoices.IsEnabled = advanced && (guest ? view.Can("setAiPresentation") : AiDamageBonus.IsEnabled);
            UpdateAiBonusButtons();
        }

        private void AiBonusChanged(object sender, RoutedPropertyChangedEventArgs<double> args) => UpdateAiBonusButtons();
        private void AiOptionChanged(object sender, RoutedEventArgs args) => UpdateAiBonusButtons();
        private void AiModelChanged(object sender, SelectionChangedEventArgs args) => UpdateAiBonusButtons();
        private void AiNpcChanged(object sender, TextChangedEventArgs args) => UpdateAiBonusButtons();

        private void UpdateAiBonusButtons()
        {
            if (savedBonuses == null) return;
            var npc = AiModel.SelectedIndex == AiBonusSettings.NpcLookup;
            AiNpcFields.Visibility = npc ? Visibility.Visible : Visibility.Collapsed;
            var modelChanged = npc ? AiNpcQuery.Text.Trim() != savedBonuses.model.ToString() : AiModel.SelectedIndex != savedBonuses.model;
            SaveAiBonusButton.IsEnabled = AiDamageBonus.IsEnabled && (AiDamageBonus.Value != savedBonuses.damagePercent ||
                AiHealingBonus.Value != savedBonuses.healingPercent || AiHealingPriority.Value != savedBonuses.healingPriority ||
                AiAutoStop.IsChecked != savedBonuses.autoStop) || AiModel.IsEnabled &&
                (modelChanged || AiMuteVoices.IsChecked != savedBonuses.muteVoices);
            if (npc && string.IsNullOrWhiteSpace(AiNpcQuery.Text)) SaveAiBonusButton.IsEnabled = false;
            ResetAiBonusButton.IsEnabled = AiDamageBonus.IsEnabled && (AiDamageBonus.Value != AiBonusSettings.DefaultDamage ||
                AiHealingBonus.Value != AiBonusSettings.DefaultHealing || AiHealingPriority.Value != 0 || AiAutoStop.IsChecked == true) ||
                AiModel.IsEnabled && (AiModel.SelectedIndex != 0 || AiMuteVoices.IsChecked == true);
        }

        private void ResetAiBonuses(object sender, RoutedEventArgs e)
        {
            if (AiDamageBonus.IsEnabled)
            {
                AiDamageBonus.Value = AiBonusSettings.DefaultDamage;
                AiHealingBonus.Value = AiBonusSettings.DefaultHealing;
                AiHealingPriority.Value = 0;
                AiAutoStop.IsChecked = false;
            }
            AiMuteVoices.IsChecked = false;
            AiModel.SelectedIndex = 0;
            UpdateAiBonusButtons();
        }

        private void SaveAiBonuses(object sender, RoutedEventArgs e)
        {
            var action = AiDamageBonus.IsEnabled ? "setAiBonuses" : "setAiPresentation";
            if (savedBonuses == null || !client.View.Can(action) || current.runtimeId != client.View.Snapshot.runtimeId) return;
            var settings = new AiBonusSettings
            {
                damagePercent = (int)Math.Round(AiDamageBonus.Value),
                healingPercent = (int)Math.Round(AiHealingBonus.Value),
                healingPriority = (int)Math.Round(AiHealingPriority.Value),
                autoStop = AiAutoStop.IsChecked == true,
                muteVoices = AiMuteVoices.IsChecked == true,
                model = AiModel.SelectedIndex,
                npc = AiModel.SelectedIndex == AiBonusSettings.NpcLookup ? AiNpcQuery.Text.Trim() : null
            };
            if (!settings.IsValid() || client.Submit(new ControlCommand { action = action, dutyId = current.dutyId, aiBonuses = settings }) == null)
                Notice.Text = "小队状态已变化，请重新保存 AI 设置。";
            Refresh();
        }

        private void ApplyRecommendedFormation(object sender, RoutedEventArgs e)
        {
            if (formationJobs == null || current == null || current.dutyId != Id(Duty) || !client.View.Can("setPartySetup")) return;
            var recommendation = FormationRecommendation.ForDuty(current.dutyId);
            if (recommendation == null || !recommendation.TryFill(current.partySetup, out var jobs, out var exact))
            {
                Notice.Text = "当前席位无法组成推荐阵容，请手动选择。";
                return;
            }
            for (int i = 0; i < jobs.Length; i++) formationJobs[i].SelectedValue = jobs[i];
            UpdatePartner(-1);
            RecommendationHint.Text = (exact ? "" : current.dutyId == "top" || current.dutyId == "tea" ? "已按主控职业和席位调整配队。" : "已保留主控并调整配队，与实测阵容不同。")
                + "点击「保存阵容」生效。";
            RecommendationHint.Visibility = Visibility.Visible;
        }

        private void ApplyFormationPreset(object sender, RoutedEventArgs e)
        {
            if (formationJobs == null || current?.partySetup == null) return;
            RecommendationHint.Visibility = Visibility.Collapsed;
            string preset = (string)((Button)sender).Tag;
            // Preferred jobs per seat (MT, ST, H1, H2, D1, D2, D3, D4) with graceful fallbacks to each seat's allowed choices
            int[][] preferences;
            if (preset == "dualcaster")
            {
                preferences = new[]
                {
                    new[] { 32, 21, 37, 19 },
                    new[] { 19, 37, 21, 32 },
                    new[] { 24, 33 },
                    new[] { 28, 40 },
                    new[] { 34, 20, 22, 30, 39, 41 },
                    new[] { 42, 27, 35, 39, 22, 30 },
                    new[] { 38, 23, 31 },
                    new[] { 42, 25, 35, 27 }
                };
            }
            else if (preset == "mobility")
            {
                preferences = new[]
                {
                    new[] { 21, 37, 32, 19 },
                    new[] { 37, 19, 21, 32 },
                    new[] { 33, 24 },
                    new[] { 40, 28 },
                    new[] { 41, 30, 39, 22, 20, 34 },
                    new[] { 39, 30, 22, 41, 20, 34 },
                    new[] { 38, 31, 23 },
                    new[] { 27, 35, 42, 25 }
                };
            }
            else
            {
                // Standard CN PF composition
                preferences = new[]
                {
                    new[] { 21, 32, 37, 19 },
                    new[] { 19, 37, 32, 21 },
                    new[] { 24, 33 },
                    new[] { 28, 40 },
                    new[] { 34, 30, 22, 20, 41, 39 },
                    new[] { 22, 39, 30, 41, 34, 20 },
                    new[] { 38, 23, 31 },
                    new[] { 42, 25, 27, 35 }
                };
            }

            var usedJobs = new HashSet<int>();
            if (formationPlayer >= 0 && formationPlayer < current.partySetup.Length)
                usedJobs.Add(current.partySetup[formationPlayer].job);

            for (int i = 0; i < current.partySetup.Length; i++)
            {
                var seat = current.partySetup[i];
                if (seat.player || seat.choices == null || seat.choices.Length <= 1) continue;
                int picked = seat.job;
                foreach (int candidate in preferences[i])
                {
                    if (seat.choices.Contains(candidate) && !usedJobs.Contains(candidate))
                    {
                        picked = candidate;
                        break;
                    }
                }
                if (usedJobs.Contains(picked))
                {
                    int fallback = seat.choices.FirstOrDefault(c => !usedJobs.Contains(c));
                    if (fallback > 0) picked = fallback;
                }
                usedJobs.Add(picked);
                formationJobs[i].SelectedValue = picked;
            }
            UpdatePartner();
            Notice.Text = "已填入预设阵容，点击「保存阵容」生效。";
        }

        private void RenderLiveParty(ControlClientView view)
        {
            if (LivePartyCard == null || LivePartyRows == null) return;
            bool inRoom = RoomDisplay.InRoom(current);
            BotAiActions.Visibility = inRoom ? Visibility.Collapsed : Visibility.Visible;
            var partyActors = (current?.actors ?? new ActorSnapshot[0])
                .Where(a => a != null && (a.kind == "player" || a.kind == "bot" || (inRoom && a.kind == "peer")) && a.role >= 0 && a.role < 8)
                .OrderBy(a => a.role)
                .ToArray();
            if (partyActors.Length == 0 || current?.state == "offline")
            {
                LivePartyCard.Visibility = Visibility.Collapsed;
                return;
            }
            LivePartyCard.Visibility = Visibility.Visible;
            bool canBotAi = !inRoom && view.CanNpc("ai");
            AllBotsAiOnBtn.IsEnabled = canBotAi && partyActors.Any(a => a.kind == "bot" && !a.aiEnabled);
            AllBotsAiOffBtn.IsEnabled = canBotAi && partyActors.Any(a => a.kind == "bot" && a.aiEnabled);

            LivePartyRows.Children.Clear();
            foreach (var actor in partyActors)
            {
                bool self = RoomDisplay.IsSelf(current, actor.role, actor.kind == "player");
                var member = inRoom ? RoomDisplay.Member(current.room, actor.role) : null;
                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 6),
                    BorderThickness = new Thickness(1)
                };
                rowBorder.SetResourceReference(Border.BackgroundProperty, self ? "AccentSoft" : "CardAlt");
                rowBorder.SetResourceReference(Border.BorderBrushProperty, self ? "Accent" : "Line");

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var roleColor = actor.role < 2 ? "#6EA0F2" : actor.role < 4 ? "#68CA92" : "#E07878";
                var seatText = new TextBlock
                {
                    Text = Seats[actor.role],
                    FontWeight = FontWeights.Bold,
                    FontSize = 12,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(roleColor)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                grid.Children.Add(seatText);

                var nameStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (actor.classJob >= 19 && actor.classJob <= 42)
                {
                    var icon = new Image
                    {
                        Width = 18,
                        Height = 18,
                        Margin = new Thickness(0, 0, 6, 0),
                        Source = new BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/JobIcons/" + actor.classJob + ".png"))
                    };
                    RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                    nameStack.Children.Add(icon);
                }
                nameStack.Children.Add(new TextBlock
                {
                    Text = JobName(actor.classJob) + (self ? " ★" : ""),
                    FontSize = 12,
                    FontWeight = self ? FontWeights.SemiBold : FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(nameStack, 1);
                grid.Children.Add(nameStack);

                var hpStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
                double maxHp = Math.Max(1u, actor.maxHp);
                double curHp = actor.alive ? actor.hp : 0u;
                var hpLabel = new TextBlock
                {
                    Text = !actor.alive ? "倒地 (0 HP)" : $"{actor.hp:N0} / {actor.maxHp:N0}",
                    FontSize = 11,
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                    Foreground = !actor.alive
                        ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E56B6B"))
                        : (Brush)Application.Current.Resources["Muted"]
                };
                var hpBar = new ProgressBar
                {
                    Style = (Style)FindResource("FlatMeterBar"),
                    Minimum = 0,
                    Maximum = maxHp,
                    Value = curHp,
                    Height = 4.5,
                    Margin = new Thickness(0, 3, 0, 0),
                    Foreground = !actor.alive
                        ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7A3333"))
                        : curHp / maxHp < 0.35
                            ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E69D45"))
                            : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4CC38A"))
                };
                hpBar.SetResourceReference(BackgroundProperty, "InputBg");
                hpStack.Children.Add(hpLabel);
                hpStack.Children.Add(hpBar);
                Grid.SetColumn(hpStack, 2);
                grid.Children.Add(hpStack);

                if (!inRoom && actor.kind == "bot")
                {
                    var aiBtn = new Button
                    {
                        Content = actor.aiEnabled ? "AI 运行" : "AI 暂停",
                        Padding = new Thickness(8, 3, 8, 3),
                        Margin = new Thickness(0),
                        FontSize = 11,
                        IsEnabled = canBotAi,
                        Tag = actor.id + "|" + (!actor.aiEnabled ? "true" : "false")
                    };
                    if (actor.aiEnabled) aiBtn.SetResourceReference(BorderBrushProperty, "Gold");
                    aiBtn.Click += ToggleSingleBotAi;
                    Grid.SetColumn(aiBtn, 3);
                    grid.Children.Add(aiBtn);
                }
                else
                {
                    bool ai = self ? current.playerAiEnabled : member?.ai ?? actor.aiEnabled;
                    var status = member?.disconnected == true ? "已断开"
                        : self && inRoom && current.playerAiStatus == "同步中" ? "同步中"
                        : self ? (ai ? "主控托管" : "手动操作")
                        : member != null ? (ai ? "AI 托管" : "手动操作")
                        : actor.kind == "bot" ? "AI 补位" : "队友";
                    var meTag = new TextBlock
                    {
                        Text = status,
                        FontSize = 11,
                        Margin = new Thickness(4, 0, 2, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    meTag.SetResourceReference(TextBlock.ForegroundProperty, ai ? "Gold" : "Muted");
                    Grid.SetColumn(meTag, 3);
                    grid.Children.Add(meTag);
                }

                rowBorder.Child = grid;
                LivePartyRows.Children.Add(rowBorder);
            }
        }

        private void ToggleSingleBotAi(object sender, RoutedEventArgs e)
        {
            var raw = (string)((Button)sender).Tag;
            var parts = raw.Split('|');
            if (parts.Length != 2) return;
            var cmd = new ControlCommand
            {
                action = "setNpc",
                npc = new NpcSettings { id = parts[0], operation = "ai", enabled = parts[1] == "true" }
            };
            if (client.Submit(cmd) == null) Notice.Text = "当前状态暂无法切换该队友 AI。";
            Refresh();
        }

        private void SetAllBotsAiClicked(object sender, RoutedEventArgs e)
        {
            bool enable = (string)((Button)sender).Tag == "on";
            var target = (current?.actors ?? new ActorSnapshot[0])
                .FirstOrDefault(a => a != null && a.kind == "bot" && a.aiEnabled != enable);
            if (target == null) return;
            var cmd = new ControlCommand
            {
                action = "setNpc",
                npc = new NpcSettings { id = target.id, operation = "ai", enabled = enable }
            };
            if (client.Submit(cmd) != null)
                Notice.Text = (enable ? "正在逐个恢复队友 AI：" : "正在暂停队友 AI：") + JobName(target.classJob);
            Refresh();
        }

        private sealed class PartnerChoice
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public override string ToString() => Name ?? "";
        }

        private void UpdatePartner(int? preferred = null)
        {
            var selected = preferred ?? (int?)FormationPartner.SelectedValue ?? -1;
            var jobs = formationJobs.Select(b => (int)b.SelectedValue).ToArray();
            var options = new[] { new PartnerChoice { Id = -1, Name = "自动选择" }, new PartnerChoice { Id = -2, Name = "主控玩家" } }
                .Concat(jobs.Select((job, i) => new PartnerChoice { Id = i, Name = Seats[i] + " · " + JobName(job) })
                    .Where(o => o.Id == formationPlayer || jobs[o.Id] != 38)).ToArray();
            FormationPartner.SelectedValuePath = "Id";
            FormationPartner.ItemsSource = options;
            FormationPartner.SelectedValue = options.Any(o => o.Id == selected) ? selected : -1;
            FormationPartner.IsEnabled = jobs.Where((j, i) => i != formationPlayer).Contains(38);
        }

        private void SaveFormation(object sender, RoutedEventArgs args)
        {
            if (formationJobs == null || formationPlayer < 0 || !client.View.Can("setPartySetup")) return;
            var jobs = formationJobs.Select(b => (int)b.SelectedValue).ToArray();
            var command = new ControlCommand
            {
                action = "setPartySetup",
                dutyId = current.dutyId,
                role = formationPlayer,
                playerJob = jobs[formationPlayer],
                partyJobs = jobs,
                dancePartnerSeat = (int)FormationPartner.SelectedValue
            };
            if (client.Submit(command) == null) Notice.Text = "配队状态已变化，请重新选择。";
            Refresh();
        }
    }
}
