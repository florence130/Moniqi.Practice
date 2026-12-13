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
            var color = new SolidColorBrush(seat < 2 ? Color.FromRgb(80, 139, 226) :
                seat < 4 ? Color.FromRgb(55, 173, 117) : Color.FromRgb(216, 96, 96));
            var card = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            var line = new DockPanel();
            var share = total > 0 && row != null ? (row.damage / (double)total).ToString("P1") : "—";
            var stats = new TextBlock { Text = row == null ? "暂无数据" : $"贡献 {share}    总伤 {row.damage:N0}    DPS {dps}",
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(stats, Dock.Right);
            line.Children.Add(stats);
            var badge = new Border { Background = color, CornerRadius = new CornerRadius(4), Width = 34,
                Margin = new Thickness(0, 0, 7, 0), Child = new TextBlock { Text = Seats[seat], Foreground = Brushes.White,
                    FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            line.Children.Add(badge);
            line.Children.Add(new TextBlock { Text = row == null ? "—" : JobName(row.job) + (row.player ? " · 本人" : ""),
                TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = row?.player == true ? FontWeights.Bold : FontWeights.Normal });
            card.Children.Add(line);
            var ratio = max > 0 && row != null ? Math.Max(0, row.damage / (double)max) : 0;
            var bar = new Grid { Height = 8, Margin = new Thickness(0, 5, 0, 2) };
            bar.SetResourceReference(Panel.BackgroundProperty, "Soft");
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
            if (ratio > 0) bar.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(3) });
            card.Children.Add(bar);
            var events = recentLogs.Where(entry => entry.role == seat).ToArray();
            var logs = new DockPanel { Margin = new Thickness(0, 3, 0, 2) };
            var open = new Button { Content = $"{Seats[seat]} 个人记录 ({events.Length}) ›",
                Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(6, 0, 0, 0) };
            open.Click += (_, __) => OpenSeatLogs(seat);
            DockPanel.SetDock(open, Dock.Right);
            logs.Children.Add(open);
            var rating = new TextBlock { Text = LogRating(row) + (memoryOnly ? " · 仅本次窗口" : ""), FontWeight = FontWeights.Bold, FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                ToolTip = (memoryOnly ? "历史文件不可读写，本次新增结算仅在内存中保留。\n" : "") + "非官方 FFLogs。同副本、起止阶段、职业、本人标记、结局，时长 ±5%。最多保留 256 局。\n历史同组重复职业局不计。百分位 = (较低 DPS 局数 + 同分局数的一半) / 可比局数 × 100。" };
            rating.SetResourceReference(TextBlock.ForegroundProperty, "Gold");
            logs.Children.Add(rating);
            card.Children.Add(logs);
            var preview = events.Length > 0 ? "最近 · " + LogDescription(events[0]) : EmptyLogMessage(Seats[seat]);
            card.Children.Add(new TextBlock { Text = preview, ToolTip = preview, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!string.IsNullOrWhiteSpace(row?.advice))
                card.Children.Add(new TextBlock { Text = "改进 · " + row.advice, Style = (Style)FindResource("Caption") });
            Rows.Children.Add(card);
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
            LogToggle.Content = show ? "返回八席统计" : "Logs · 战斗记录";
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
