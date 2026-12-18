using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    [Serializable]
    public sealed class HistoricalRunRecord
    {
        public string runId { get; set; } = "";
        public long recordedAtUtcTicks { get; set; }
        public string recordedAtText { get; set; } = "";
        public string duty { get; set; } = "";
        public string startPhase { get; set; } = "";
        public string phase { get; set; } = "";
        public string outcome { get; set; } = "";
        public string summary { get; set; } = "";
        public float seconds { get; set; }
        public bool logsTruncated { get; set; }
        public LastRunRow[] rows { get; set; } = new LastRunRow[0];
        public LastRunLog[] logs { get; set; } = new LastRunLog[0];

        public LastRunSnapshot ToSnapshot() => new LastRunSnapshot
        {
            runId = runId ?? "",
            duty = duty ?? "",
            startPhase = startPhase ?? "",
            phase = phase ?? "",
            outcome = outcome ?? "",
            summary = summary ?? "",
            seconds = seconds,
            logsTruncated = logsTruncated,
            rows = (rows ?? new LastRunRow[0]).Where(r => r != null).Select(r => r.Copy()).ToArray(),
            logs = (logs ?? new LastRunLog[0]).Where(l => l != null).Select(l => l.Copy()).ToArray()
        };
    }

    [Serializable]
    public sealed class HistoricalRunStore
    {
        public int version { get; set; } = 1;
        public List<HistoricalRunRecord> runs { get; set; } = new List<HistoricalRunRecord>();
    }

    public partial class ConsoleWindow
    {
        private const int MaxHistoricalRuns = 256;
        private const int HistoryItemsPerPage = 6;
        private readonly JavaScriptSerializer historyJson = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        private readonly List<HistoricalRunRecord> runHistory = new List<HistoricalRunRecord>();
        private bool runHistoryLoaded;
        private bool updatingHistoryFilters;
        private string selectedHistoryRunId;
        private int historyPage;

        private static string RunHistoryPath => Path.Combine(EnvironmentInstaller.DataPath, "run-history-v1.json");

        private void EnsureRunHistoryLoaded()
        {
            if (runHistoryLoaded) return;
            runHistoryLoaded = true;
            try
            {
                if (!File.Exists(RunHistoryPath)) return;
                var text = File.ReadAllText(RunHistoryPath);
                var store = historyJson.Deserialize<HistoricalRunStore>(text);
                if (store?.runs == null) return;
                foreach (var item in store.runs.Where(r => r != null && !string.IsNullOrWhiteSpace(r.runId)).Take(MaxHistoricalRuns))
                    runHistory.Add(item);
            }
            catch (Exception)
            {
                // Ignore malformed history file and start clean in memory.
            }
        }

        private void SaveRunHistory()
        {
            try
            {
                var dir = Path.GetDirectoryName(RunHistoryPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var temp = RunHistoryPath + ".tmp";
                var payload = historyJson.Serialize(new HistoricalRunStore { version = 1, runs = runHistory });
                File.WriteAllText(temp, payload);
                File.Copy(temp, RunHistoryPath, true);
                File.Delete(temp);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void RecordHistoricalRun(LastRunSnapshot snapshot)
        {
            if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.runId)) return;
            if (string.IsNullOrWhiteSpace(snapshot.duty) && (snapshot.rows == null || snapshot.rows.Length == 0)) return;
            EnsureRunHistoryLoaded();

            var copy = snapshot.Copy();
            var existing = runHistory.FirstOrDefault(r => string.Equals(r.runId, copy.runId, StringComparison.Ordinal));
            if (existing != null)
            {
                bool changed = false;
                if ((existing.rows == null || existing.rows.Length < (copy.rows?.Length ?? 0)) && copy.rows != null && copy.rows.Length > 0)
                {
                    existing.rows = copy.rows;
                    changed = true;
                }
                if ((existing.logs == null || existing.logs.Length == 0) && copy.logs != null && copy.logs.Length > 0)
                {
                    existing.logs = copy.logs;
                    existing.logsTruncated = copy.logsTruncated;
                    changed = true;
                }
                if (string.IsNullOrWhiteSpace(existing.summary) && !string.IsNullOrWhiteSpace(copy.summary))
                {
                    existing.summary = copy.summary;
                    changed = true;
                }
                if (changed)
                {
                    SaveRunHistory();
                    if (page == 1) RenderHistoryOverview();
                }
                return;
            }

            var nowLocal = DateTime.Now;
            var record = new HistoricalRunRecord
            {
                runId = copy.runId,
                recordedAtUtcTicks = DateTime.UtcNow.Ticks,
                recordedAtText = nowLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                duty = copy.duty ?? "",
                startPhase = copy.startPhase ?? "",
                phase = copy.phase ?? "",
                outcome = copy.outcome ?? "",
                summary = copy.summary ?? "",
                seconds = copy.seconds,
                logsTruncated = copy.logsTruncated,
                rows = copy.rows ?? new LastRunRow[0],
                logs = copy.logs ?? new LastRunLog[0]
            };
            runHistory.Insert(0, record);
            if (runHistory.Count > MaxHistoricalRuns)
                runHistory.RemoveRange(MaxHistoricalRuns, runHistory.Count - MaxHistoricalRuns);
            SaveRunHistory();

            // Automatically follow the newest pull unless the user pinned a specific historical pull on the history page.
            if (page != 1 || string.IsNullOrEmpty(selectedHistoryRunId))
            {
                selectedHistoryRunId = null;
            }
            if (page == 1)
            {
                RefreshHistoryDutyFilterOptions();
                RenderHistoryOverview();
            }
        }

        private static string OutcomeLabel(string outcome)
        {
            switch (outcome)
            {
                case "clear": return "通关";
                case "enrage": return "狂暴";
                case "failed": return "机制失败";
                case "wipe": return "团灭";
                case "stopped": return "主动结束";
                case "exited": return "已退出";
                case "unknown": return "练习失败";
                default: return "已结算";
            }
        }

        private static string OutcomeBadgeHex(string outcome)
        {
            switch (outcome)
            {
                case "clear": return "#3EA977";
                case "enrage": return "#C89838";
                case "failed":
                case "wipe":
                case "unknown": return "#C95656";
                default: return "#5E6B80";
            }
        }

        private void RefreshHistoryDutyFilterOptions()
        {
            if (HistoryDutyFilter == null) return;
            EnsureRunHistoryLoaded();
            updatingHistoryFilters = true;
            try
            {
                var currentDuty = (HistoryDutyFilter.SelectedItem as Option)?.Id ?? "all";
                var duties = runHistory.Select(r => r.duty).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().ToList();
                var opts = new List<Option> { new Option("all", "全部副本") };
                foreach (var d in duties) opts.Add(new Option(d, d));
                HistoryDutyFilter.ItemsSource = opts;
                HistoryDutyFilter.SelectedItem = opts.FirstOrDefault(o => o.Id == currentDuty) ?? opts[0];

                if (HistoryOutcomeFilter.ItemsSource == null)
                {
                    var outcomes = new[]
                    {
                        new Option("all", "全部结局"),
                        new Option("clear", "仅看通关"),
                        new Option("enrage", "仅看狂暴"),
                        new Option("fail", "团灭 / 机制失败"),
                        new Option("abort", "主动结束 / 退出")
                    };
                    HistoryOutcomeFilter.ItemsSource = outcomes;
                    HistoryOutcomeFilter.SelectedIndex = 0;
                }
            }
            finally { updatingHistoryFilters = false; }
        }

        private List<HistoricalRunRecord> FilteredRunHistory()
        {
            EnsureRunHistoryLoaded();
            var dutyFilter = (HistoryDutyFilter?.SelectedItem as Option)?.Id ?? "all";
            var outcomeFilter = (HistoryOutcomeFilter?.SelectedItem as Option)?.Id ?? "all";
            return runHistory.Where(r =>
            {
                if (dutyFilter != "all" && !string.Equals(r.duty, dutyFilter, StringComparison.Ordinal)) return false;
                if (outcomeFilter == "clear") return r.outcome == "clear";
                if (outcomeFilter == "enrage") return r.outcome == "enrage";
                if (outcomeFilter == "fail") return r.outcome == "wipe" || r.outcome == "failed" || r.outcome == "unknown";
                if (outcomeFilter == "abort") return r.outcome == "stopped" || r.outcome == "exited";
                return true;
            }).ToList();
        }

        private static string FormatRecordTimestamp(HistoricalRunRecord rec, bool shortFormat)
        {
            if (rec.recordedAtUtcTicks > 0)
            {
                try
                {
                    var local = new DateTime(rec.recordedAtUtcTicks, DateTimeKind.Utc).ToLocalTime();
                    return local.ToString(shortFormat ? "MM-dd HH:mm" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                }
                catch { }
            }
            return string.IsNullOrWhiteSpace(rec.recordedAtText) ? "历史记录" : rec.recordedAtText;
        }

        private static string FormatTotalPracticeTime(double totalSeconds)
        {
            if (totalSeconds <= 0) return "0m";
            var span = TimeSpan.FromSeconds(totalSeconds);
            if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
            if (span.TotalMinutes >= 1) return $"{span.Minutes}m {span.Seconds}s";
            return $"{Math.Max(1, span.Seconds)}s";
        }

        private void RenderHistoryOverview()
        {
            if (HistoryRows == null) return;
            EnsureRunHistoryLoaded();
            if (HistoryDutyFilter.ItemsSource == null) RefreshHistoryDutyFilterOptions();

            var filtered = FilteredRunHistory();
            int totalCount = filtered.Count;
            int clearCount = filtered.Count(r => r.outcome == "clear");
            double clearRate = totalCount > 0 ? clearCount * 100.0 / totalCount : 0.0;

            double bestPersonalDps = 0;
            int bestPersonalJob = 0;
            foreach (var rec in filtered)
            {
                if (rec.seconds <= 1f || rec.rows == null) continue;
                var me = rec.rows.FirstOrDefault(r => r != null && r.player);
                if (me == null) continue;
                double dps = me.damage / (double)rec.seconds;
                if (dps > bestPersonalDps)
                {
                    bestPersonalDps = dps;
                    bestPersonalJob = me.job;
                }
            }

            var clears = filtered.Where(r => r.outcome == "clear" && r.seconds > 1f).ToList();
            double totalPracticeSec = filtered.Where(r => r.seconds > 0 && !float.IsInfinity(r.seconds)).Sum(r => (double)r.seconds);

            HistoryKpiRuns.Text = $"{totalCount} 局";
            HistoryKpiClears.Text = totalCount > 0 ? $"{clearCount} 局 ({clearRate:0.#}%)" : "0 局";
            HistoryKpiBestDps.Text = bestPersonalDps > 0
                ? (bestPersonalJob >= 19 && bestPersonalJob <= 42 ? $"{JobName(bestPersonalJob)} {bestPersonalDps:N0}" : bestPersonalDps.ToString("N0"))
                : "—";
            HistoryKpiTimeLabel.Text = clears.Count > 0 ? "最快通关 / 累计时长" : "累计有效练习时长";
            HistoryKpiTime.Text = clears.Count > 0
                ? $"{Time(clears.Min(r => r.seconds))} · {FormatTotalPracticeTime(totalPracticeSec)}"
                : FormatTotalPracticeTime(totalPracticeSec);

            HistoryClearBtn.IsEnabled = runHistory.Count > 0;
            var activeId = ActiveDisplayedRunId();
            var newestId = lastRun?.runId ?? runHistory.FirstOrDefault()?.runId;
            HistoryLatestBtn.IsEnabled = !string.IsNullOrEmpty(newestId) && !string.Equals(activeId, newestId, StringComparison.Ordinal);

            HistoryRows.Children.Clear();
            if (filtered.Count == 0)
            {
                HistoryEmptyHint.Visibility = Visibility.Visible;
                HistoryEmptyHint.Text = runHistory.Count == 0
                    ? "暂无历史战绩记录。完成任意一场副本练习后将自动永久保存。"
                    : "当前筛选条件下没有匹配的历史场次。";
                HistoryPaging.Visibility = Visibility.Collapsed;
                return;
            }

            HistoryEmptyHint.Visibility = Visibility.Collapsed;
            int totalPages = Math.Max(1, (filtered.Count + HistoryItemsPerPage - 1) / HistoryItemsPerPage);
            historyPage = Math.Max(0, Math.Min(historyPage, totalPages - 1));

            foreach (var rec in filtered.Skip(historyPage * HistoryItemsPerPage).Take(HistoryItemsPerPage))
            {
                HistoryRows.Children.Add(BuildHistoryRowCard(rec, string.Equals(rec.runId, activeId, StringComparison.Ordinal)));
            }

            HistoryPaging.Visibility = totalPages > 1 ? Visibility.Visible : Visibility.Collapsed;
            HistoryPrevBtn.IsEnabled = historyPage > 0;
            HistoryNextBtn.IsEnabled = historyPage + 1 < totalPages;
            HistoryPageLabel.Text = $"{historyPage + 1} / {totalPages} 页（共 {filtered.Count} 局）";
        }

        private string ActiveDisplayedRunId()
        {
            if (!string.IsNullOrEmpty(selectedHistoryRunId)) return selectedHistoryRunId;
            if (!string.IsNullOrEmpty(lastRun?.runId)) return lastRun.runId;
            return runHistory.FirstOrDefault()?.runId;
        }

        private LastRunSnapshot ResolveRunToDisplay(out HistoricalRunRecord matchedRecord, out bool isHistoricalSelection)
        {
            EnsureRunHistoryLoaded();
            matchedRecord = null;
            isHistoricalSelection = false;
            if (!string.IsNullOrEmpty(selectedHistoryRunId))
            {
                matchedRecord = runHistory.FirstOrDefault(r => string.Equals(r.runId, selectedHistoryRunId, StringComparison.Ordinal));
                if (matchedRecord != null)
                {
                    isHistoricalSelection = !string.Equals(lastRun?.runId, matchedRecord.runId, StringComparison.Ordinal) || lastRun == null;
                    return matchedRecord.ToSnapshot();
                }
                selectedHistoryRunId = null;
            }
            if (lastRun != null)
            {
                matchedRecord = runHistory.FirstOrDefault(r => string.Equals(r.runId, lastRun.runId, StringComparison.Ordinal));
                return lastRun;
            }
            matchedRecord = runHistory.FirstOrDefault();
            if (matchedRecord != null)
            {
                isHistoricalSelection = true;
                return matchedRecord.ToSnapshot();
            }
            return null;
        }

        private UIElement BuildHistoryRowCard(HistoricalRunRecord rec, bool selected)
        {
            var outer = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 6),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            outer.SetResourceReference(Border.BackgroundProperty, selected ? "AccentSoft" : "CardAlt");
            outer.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "Line");

            var dock = new DockPanel();
            var rows = rec.rows ?? new LastRunRow[0];
            long raidDamage = rows.Where(r => r != null).Sum(r => r.damage);
            var me = rows.FirstOrDefault(r => r != null && r.player);
            string meDps = rec.seconds > 0 && me != null ? (me.damage / (double)rec.seconds).ToString("N0") : "—";
            string raidDps = rec.seconds > 0 && raidDamage > 0 ? (raidDamage / (double)rec.seconds).ToString("N0") : "—";

            var rightMetrics = new TextBlock
            {
                Text = $"{Time(rec.seconds)}  ·  个人 {meDps}/s  ·  团队 {raidDps}/s",
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
                TextWrapping = TextWrapping.NoWrap
            };
            rightMetrics.SetResourceReference(TextBlock.ForegroundProperty, selected ? "Gold" : "InkSecondary");
            DockPanel.SetDock(rightMetrics, Dock.Right);
            dock.Children.Add(rightMetrics);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var timeBlock = new TextBlock
            {
                Text = FormatRecordTimestamp(rec, shortFormat: true),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            timeBlock.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            left.Children.Add(timeBlock);

            var outcomeBadge = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(OutcomeBadgeHex(rec.outcome))),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = OutcomeLabel(rec.outcome),
                    Foreground = Brushes.White,
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.NoWrap
                }
            };
            left.Children.Add(outcomeBadge);

            string phaseSpan = !string.IsNullOrWhiteSpace(rec.startPhase) && !string.IsNullOrWhiteSpace(rec.phase) &&
                               !string.Equals(rec.startPhase, rec.phase, StringComparison.Ordinal)
                ? $"{rec.startPhase} → {rec.phase}"
                : (!string.IsNullOrWhiteSpace(rec.phase) ? rec.phase : rec.startPhase);
            string dutyPhase = string.Join(" · ", new[] { rec.duty, phaseSpan }.Where(s => !string.IsNullOrWhiteSpace(s)));
            left.Children.Add(new TextBlock
            {
                Text = dutyPhase,
                FontSize = 12.5,
                FontWeight = selected ? FontWeights.Bold : FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            if (me != null && me.job >= 19 && me.job <= 42)
            {
                var jobIcon = new Image
                {
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Source = new BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/JobIcons/" + me.job + ".png"))
                };
                RenderOptions.SetBitmapScalingMode(jobIcon, BitmapScalingMode.HighQuality);
                left.Children.Add(jobIcon);

                var jobLabel = new TextBlock
                {
                    Text = (me.role >= 0 && me.role < Seats.Length ? Seats[me.role] + " " : "") + JobName(me.job),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                jobLabel.SetResourceReference(TextBlock.ForegroundProperty, "InkSecondary");
                left.Children.Add(jobLabel);
            }

            dock.Children.Add(left);
            outer.Child = dock;
            outer.MouseLeftButtonUp += (_, __) => SelectHistoricalRun(rec.runId);
            return outer;
        }

        private void SelectHistoricalRun(string runId)
        {
            selectedHistoryRunId = runId;
            displayedRun = null;
            RenderLastRun();
        }

        private void HistoryFilterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized || updatingHistoryFilters) return;
            historyPage = 0;
            RenderHistoryOverview();
        }

        private void HistoryLatestClicked(object sender, RoutedEventArgs e)
        {
            selectedHistoryRunId = null;
            historyPage = 0;
            displayedRun = null;
            RenderLastRun();
        }

        private void HistoryClearClicked(object sender, RoutedEventArgs e)
        {
            EnsureRunHistoryLoaded();
            if (runHistory.Count == 0) return;
            if (MessageBox.Show(this, $"确定要清空本地保存的全部 {runHistory.Count} 条历史战绩记录吗？", "清空战绩历史",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            runHistory.Clear();
            selectedHistoryRunId = null;
            historyPage = 0;
            displayedRun = null;
            try { if (File.Exists(RunHistoryPath)) File.Delete(RunHistoryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            RefreshHistoryDutyFilterOptions();
            RenderLastRun();
        }

        private void ChangeHistoryPage(object sender, RoutedEventArgs e)
        {
            historyPage += ReferenceEquals(sender, HistoryNextBtn) ? 1 : -1;
            RenderHistoryOverview();
        }
    }
}
