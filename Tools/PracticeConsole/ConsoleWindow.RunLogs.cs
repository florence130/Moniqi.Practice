using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private const int EntriesPerPage = 8;
        private LastRunLog[] recentLogs = Array.Empty<LastRunLog>();
        private LastRunLog[] filteredLogs = Array.Empty<LastRunLog>();
        private bool changingLogFilters;
        private int logPage;
        private double seatScrollOffset;

        private void AddRunSeat(int seat, LastRunRow row, long max, long total, string dps)
        {
            var roleHex = seat < 2 ? "#5B9BF3" : seat < 4 ? "#4CC38A" : "#E56E6E";
            var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(roleHex));
            var outer = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 10, 13, 10),
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1)
            };
            outer.SetResourceReference(Border.BackgroundProperty, row?.player == true ? "AccentSoft" : "CardAlt");
            outer.SetResourceReference(Border.BorderBrushProperty, row?.player == true ? "Accent" : "Line");

            var card = new StackPanel();
            var line = new DockPanel();
            var share = total > 0 && row != null ? (row.damage / (double)total).ToString("P1") : "—";
            var stats = new TextBlock
            {
                Text = row == null ? "暂无数据" : $"占比 {share}   ·   总伤 {row.damage:N0}   ·   DPS {dps}",
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap
            };
            DockPanel.SetDock(stats, Dock.Right);
            line.Children.Add(stats);

            var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var badge = new Border
            {
                Background = color,
                CornerRadius = new CornerRadius(5),
                Width = 34,
                Height = 20,
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = Seats[seat],
                    Foreground = Brushes.White,
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap
                }
            };
            leftInfo.Children.Add(badge);
            if (row != null && row.job >= 19 && row.job <= 42)
            {
                var jobImg = new Image
                {
                    Width = 19,
                    Height = 19,
                    Margin = new Thickness(0, 0, 6, 0),
                    Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/JobIcons/" + row.job + ".png"))
                };
                RenderOptions.SetBitmapScalingMode(jobImg, BitmapScalingMode.HighQuality);
                leftInfo.Children.Add(jobImg);
            }
            leftInfo.Children.Add(new TextBlock
            {
                Text = row == null ? "—" : JobName(row.job) + (row.player ? " · 本人" : ""),
                FontSize = 13.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                FontWeight = row?.player == true ? FontWeights.Bold : FontWeights.SemiBold
            });
            line.Children.Add(leftInfo);
            card.Children.Add(line);

            var ratio = max > 0 && row != null ? Math.Max(0, row.damage / (double)max) : 0;
            var barTrack = new Border { Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 7, 0, 6), ClipToBounds = true };
            barTrack.SetResourceReference(Border.BackgroundProperty, "InputBg");
            var bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - ratio), GridUnitType.Star) });
            if (ratio > 0) bar.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(3) });
            barTrack.Child = bar;
            card.Children.Add(barTrack);

            var events = recentLogs.Where(entry => entry.role == seat).ToArray();
            var logs = new DockPanel { Margin = new Thickness(0, 1, 0, 2) };
            var open = new Button
            {
                Content = $"事件记录 ({events.Length}) ›",
                Style = (Style)FindResource("PillButton"),
                Padding = new Thickness(10, 3.5, 10, 3.5),
                Margin = new Thickness(8, 0, 0, 0)
            };
            open.Click += (_, __) => OpenSeatLogs(seat);
            DockPanel.SetDock(open, Dock.Right);
            logs.Children.Add(open);

            var rating = new TextBlock
            {
                Text = LogRating(row) + (memoryOnly ? " · 仅本次窗口" : ""),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                ToolTip = (memoryOnly ? "历史文件不可读写，本次新增结算仅在内存中保留。\n" : "") + "非官方 FFLogs。同副本、起止阶段、职业、本人标记、结局，时长 ±5%。最多保留 256 局。"
            };
            rating.SetResourceReference(TextBlock.ForegroundProperty, "Gold");
            logs.Children.Add(rating);
            card.Children.Add(logs);

            var preview = events.Length > 0 ? "最近 · " + LogDescription(events[0]) : EmptyLogMessage(Seats[seat]);
            var previewBlock = new TextBlock { Text = preview, ToolTip = preview, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
            previewBlock.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            card.Children.Add(previewBlock);

            if (!string.IsNullOrWhiteSpace(row?.advice))
            {
                var adviceBlock = new TextBlock { Text = "建议 · " + row.advice, FontSize = 12, Margin = new Thickness(0, 3, 0, 0) };
                adviceBlock.SetResourceReference(TextBlock.ForegroundProperty, "InkSecondary");
                card.Children.Add(adviceBlock);
            }

            outer.Child = card;
            Rows.Children.Add(outer);
        }

        private string EmptyLogMessage(string source) => recentLogs.Length == 0 ? "本局未收到事件明细" :
            source + (displayedRun?.logsTruncated == true ? " · 记录已截断，未保留该席事件" : " · 未收到该席事件");

        private static string LogDescription(LastRunLog entry) =>
            $"{LogTime(entry)} · {LogKind(entry)} · {LogActor(entry)} → {LogTarget(entry)} · {LogSkill(entry)}" +
            (entry.actionId > 0 ? $"  #{entry.actionId}" : "") + (LogAmount(entry) == "—" ? "" : " · 伤害 " + LogAmount(entry));

        private void OpenSeatLogs(int seat)
        {
            changingLogFilters = true;
            LogSearch.Clear();
            LogSource.SelectedItem = Seats[seat];
            changingLogFilters = false;
            FilterRunLogs(null, null);
            ShowLogPanel(true);
        }

        private void ToggleRunLogs(object sender, RoutedEventArgs e)
        {
            var show = RunLogPanel.Visibility != Visibility.Visible;
            if (show) ClearLogFilters(null, null);
            ShowLogPanel(show);
        }

        private void ShowLogPanel(bool show)
        {
            var wasOpen = RunLogPanel.Visibility == Visibility.Visible;
            if (show && !wasOpen) seatScrollOffset = PageScroll.VerticalOffset;
            RunLogPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            RunSeatPanel.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            LogToggle.Content = show ? "‹ 返回八席统计" : "战斗记录 ›";
            if (show) RenderLogPage();
            if (MeterPage.IsVisible && show != wasOpen)
                PageScroll.ScrollToVerticalOffset(show ? 0 : seatScrollOffset);
        }

        private void ResetRunLogs(LastRunSnapshot run)
        {
            RememberLogRun(run);
            LogToggle.IsEnabled = run != null;
            if (run == null) ShowLogPanel(false);
            LogLines.Children.Clear();
            LogDetail.Text = "";
            recentLogs = (run?.logs ?? Array.Empty<LastRunLog>()).Where(x => x != null).OrderByDescending(x => x.time).ToArray();
            changingLogFilters = true;
            LogSource.ItemsSource = new[] { "全部来源" }.Concat(Seats).Concat(recentLogs.Select(LogActor)).Distinct().ToArray();
            ClearLogFilters(null, null);
        }

        private static string LogActor(LastRunLog entry) => entry.role >= 0 && entry.role < Seats.Length ? Seats[entry.role] : "环境 / 未知";
        private static string LogKind(LastRunLog entry) => entry.kind switch
        {
            "hit" => "伤害", "death" => "死亡", "failure" => "机制失败", "heal" => "治疗",
            "prevented" => "保护免死", "issue" => "失误", "lb" => "极限技", "" or null => "事件", _ => entry.kind
        };

        private static string LogTime(LastRunLog entry)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, entry.time));
            return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
        }

        private static string LogSkill(LastRunLog entry) => !string.IsNullOrWhiteSpace(entry.action) ? entry.action :
            entry.actionId > 0 ? "技能 #" + entry.actionId : "—";
        private static string LogTarget(LastRunLog entry) => string.IsNullOrWhiteSpace(entry.target) ? "未知目标" : entry.target;
        private static string LogAmount(LastRunLog entry) => entry.damage > 0 || entry.kind == "hit" ? entry.damage.ToString("N0") : "—";

        private void ClearLogFilters(object sender, RoutedEventArgs e)
        {
            changingLogFilters = true;
            LogSearch.Clear();
            LogSource.SelectedIndex = 0;
            changingLogFilters = false;
            FilterRunLogs(null, null);
        }

        private void FilterRunLogs(object sender, RoutedEventArgs e)
        {
            if (changingLogFilters || LogSearch == null || LogSource == null || LogLines == null) return;
            var terms = LogSearch.Text.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            filteredLogs = recentLogs.Where(entry =>
            {
                if (LogSource.SelectedIndex > 0 && LogActor(entry) != (LogSource.SelectedItem as string)) return false;
                var text = $"{LogTime(entry)} {LogActor(entry)} {LogKind(entry)} {entry.kind} {LogSkill(entry)} {entry.actionId} {LogTarget(entry)} {LogAmount(entry)} {entry.damage}";
                return terms.All(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            }).ToArray();
            logPage = 0;
            RenderLogPage();
        }

        private void ChangeLogPage(object sender, RoutedEventArgs e)
        {
            logPage += sender == LogNext ? 1 : -1;
            RenderLogPage();
        }

        private void RenderLogPage()
        {
            if (RunLogPanel.Visibility != Visibility.Visible) return;
            LogLines.Children.Clear();
            LogDetail.Text = "";
            LogCount.Text = recentLogs.Length == 0 ? "本局未收到明细。旧版插件或房主可能仅提供八席统计。" :
                $"匹配 {filteredLogs.Length} / {recentLogs.Length} 条 · 首击起计，最新在前 · 最多 64 条，优先保留死亡和失败" +
                (displayedRun?.logsTruncated == true ? " · 部分记录已截断" : "");
            if (filteredLogs.Length == 0)
                LogDetail.Text = !string.IsNullOrWhiteSpace(LogSearch.Text) ? "没有匹配记录，请调整搜索条件。" :
                    EmptyLogMessage(LogSource.SelectedItem as string);
            var pages = Math.Max(1, (filteredLogs.Length + EntriesPerPage - 1) / EntriesPerPage);
            logPage = Math.Min(pages - 1, Math.Max(0, logPage));
            LogPaging.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            LogPrev.IsEnabled = logPage > 0;
            LogNext.IsEnabled = logPage + 1 < pages;
            LogPageLabel.Text = $"{logPage + 1} / {pages}";
            foreach (var entry in filteredLogs.Skip(logPage * EntriesPerPage).Take(EntriesPerPage))
            {
                var title = $"{LogTime(entry)}   {LogKind(entry)}   {LogActor(entry)} → {LogTarget(entry)}   ·   {LogSkill(entry)}";
                var line = new DockPanel();
                var amount = new TextBlock { Text = LogAmount(entry), FontWeight = FontWeights.Bold, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(amount, Dock.Right);
                line.Children.Add(amount);
                var label = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis };
                if (entry.kind == "death" || entry.kind == "failure") label.SetResourceReference(TextBlock.ForegroundProperty, "Gold");
                line.Children.Add(label);
                var button = new Button { Content = line, ToolTip = title, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(8, 5, 8, 5) };
                if (LogLines.Children.Count == 0) LogDetail.Text = LogDescription(entry);
                button.Click += (_, __) => LogDetail.Text = LogDescription(entry);
                LogLines.Children.Add(button);
            }
        }
    }
}
