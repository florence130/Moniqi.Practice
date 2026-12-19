using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private readonly DispatcherTimer newsTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        private readonly GitHubReleaseNews github = new GitHubReleaseNews();
        private CancellationTokenSource newsRequest;
        private UpdateInspection inspection;
        private UpdateInbox inbox;
        private UpdateMessage news;
        private readonly string bundledNotes;
        private DateTime checkedAt;
        private string newsError;
        private bool officialSource;
        private bool automaticDialog;
        private bool newsStopped;

        private bool InPractice => current != null && (current.busy || current.practiceJob?.restorationPending == true ||
            RoomDisplay.InRoom(current) || (current.state != "offline" && current.state != "compatibility"));
        private bool InMessageCenter => NewsOverlay.Visibility == Visibility.Visible;
        private bool CheckingNews => newsRequest != null;

        private async Task StartNews(bool inspectEnvironment)
        {
            newsTimer.Tick += async (s, e) => await CheckForNews(false);
            newsTimer.Start();
            await CheckForNews(inspectEnvironment);
        }

        private void StopNews()
        {
            newsStopped = true;
            newsTimer.Stop();
            CancelNewsCheck();
            github.Dispose();
        }

        private void CancelNewsCheck()
        {
            var request = newsRequest;
            newsRequest = null;
            request?.Cancel();
        }

        private void ClearNewsOffer()
        {
            inspection = null;
            news = null;
            newsError = null;
            checkedAt = default;
            NewsUnread.Visibility = NewsBadge.Visibility = Visibility.Collapsed;
        }

        private void NewsSourceChanged(object sender, TextChangedEventArgs e)
        {
            if (!initialized || !IsLoaded) return;
            CancelNewsCheck();
            ClearNewsOffer();
            inbox = null;
            if (!installing) InstallStatus.Text = "路径或更新源已变更，请重新检查更新。";
        }

        private async Task RecheckAfterLogin()
        {
            ReadInstalledBuild();
            if (newsTimer.IsEnabled && IsLoaded) await CheckForNews(false);
        }

        private async Task<GitHubReleaseNews.Publication> ReadPublication(CancellationToken token)
        {
            try { return await github.Read(token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is IOException ||
                ex is FormatException || ex is OverflowException)
            {
                // A slow or unavailable notes API must not suppress an otherwise usable update.
                return null;
            }
        }

        private async Task CheckForNews(bool inspectEnvironment)
        {
            if (newsStopped || !IsLoaded || installing || CheckingNews) return;
            var path = GamePath.Text.Trim();
            var source = UpdateSource.Text.Trim();
            using (var request = new CancellationTokenSource())
            {
                newsRequest = request;
                var token = request.Token;
                if (inspectEnvironment) InstallStatus.Text = "正在检查练习组件版本…";
                if (InMessageCenter) RenderNews();
                try
                {
                    var bundled = ReleaseInfo.Read();
                    officialSource = GitHubReleaseNews.IsOfficial(source, bundled);
                    var channel = officialSource ? GitHubReleaseNews.Feed :
                        string.IsNullOrWhiteSpace(source) ? bundled.updateBaseUrl ?? "local" : source;
                    if (inbox == null) inbox = new UpdateInbox(Path.Combine(EnvironmentInstaller.CachePath, "messages"), channel);
                    var publication = officialSource ? ReadPublication(token) : Task.FromResult<GitHubReleaseNews.Publication>(null);
                    UpdateInspection result = null;
                    string error = null;
                    if (File.Exists(path))
                    {
                        try
                        {
                            result = await Task.Run(() =>
                            {
                                var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,
                                    EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, bundled);
                                return installer.InspectUpdates(path, source, inspectEnvironment, token);
                            }, token);
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            error = ex.GetBaseException() is HttpRequestException || ex is OperationCanceledException
                                ? "暂时连不上更新源，请检查网络后重试。" : "版本检查未完成。请在「环境设置」核对游戏路径和更新源。";
                        }
                    }
                    else result = new UpdateInspection("请先在「环境设置」选择国服游戏目录下的 ffxiv_dx11.exe。");

                    var latest = await publication;
                    if (token.IsCancellationRequested || !IsLoaded || installing) return;
                    ReadInstalledBuild();
                    inspection = result;
                    newsError = error;
                    var candidate = UpdateMessage.From(result, latest, bundled.version, installedPluginVersion);
                    news = inbox.Record(candidate);
                    checkedAt = DateTime.Now;
                    if (inspectEnvironment) InstallStatus.Text = error ?? result.Status;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception)
                {
                    if (token.IsCancellationRequested) return;
                    inspection = null;
                    news = null;
                    newsError = "未能读取更新信息，请检查更新源或重新解压完整安装包。";
                    if (inspectEnvironment) InstallStatus.Text = newsError;
                }
                finally
                {
                    if (newsRequest == request)
                    {
                        newsRequest = null;
                        if (IsLoaded && !newsStopped)
                        {
                            if (InMessageCenter)
                            {
                                MarkNewsRead();
                                RenderNews();
                            }
                            UpdateNewsAvailability();
                        }
                    }
                }
            }
        }

        private void UpdateNewsAvailability()
        {
            if (newsStopped) return;
            var due = news?.Due(DateTime.UtcNow.Ticks) == true;
            NewsBadge.Visibility = news != null ? Visibility.Visible : Visibility.Collapsed;
            NewsBadgeLabel.Text = inspection?.Offer == null ? "新版本" : "有更新";
            NewsUnread.Visibility = due ? Visibility.Visible : Visibility.Collapsed;
            if (InMessageCenter)
            {
                if (automaticDialog && InPractice) HideNews();
                else SetNewsActions();
                return;
            }
            if (!due || installing || CheckingNews || InPractice || !IsActive || WindowState == WindowState.Minimized ||
                Keyboard.FocusedElement is TextBox || DateTime.UtcNow < retryPopupAfter) return;
            // Do not contend for the same alert on every game status tick.
            retryPopupAfter = DateTime.UtcNow.AddSeconds(10);
            if (inbox.Acknowledge(news, true, DateTime.UtcNow.Ticks)) ShowNews(true);
        }

        private DateTime retryPopupAfter;

        private void MarkNewsRead(long remindAt = 0)
        {
            if (news != null && (news.Due(DateTime.UtcNow.Ticks) || remindAt != 0))
                inbox.Acknowledge(news, false, DateTime.UtcNow.Ticks, remindAt);
        }

        private async void OpenNews(object sender, RoutedEventArgs e)
        {
            MarkNewsRead();
            ShowNews(false);
            if (DateTime.Now - checkedAt >= TimeSpan.FromMinutes(5) || newsError != null) await CheckForNews(false);
        }

        private void ShowNews(bool automatic)
        {
            automaticDialog = automatic;
            NewsOverlay.Visibility = Visibility.Visible;
            NewsUnread.Visibility = Visibility.Collapsed;
            NewsArchive.IsExpanded = false;
            NewsScroll.ScrollToTop();
            RenderNews();
            CloseNewsButton.Focus();
        }

        private void HideNews()
        {
            NewsOverlay.Visibility = Visibility.Collapsed;
            automaticDialog = false;
            NewsButton.Focus();
        }

        private void NewsKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            HideNews();
        }

        private void CloseNews(object sender, RoutedEventArgs e) => HideNews();
        private async void RefreshNews(object sender, RoutedEventArgs e) => await CheckForNews(true);

        private void SnoozeNews(object sender, RoutedEventArgs e)
        {
            MarkNewsRead(DateTime.UtcNow.AddDays(1).Ticks);
            HideNews();
        }

        private void OpenReleaseNotes(object sender, RoutedEventArgs e)
        {
            var pageUrl = GitHubReleaseNews.ReleasePage(sender is Hyperlink link ? link.Tag as string : NewsReleaseButton.Tag as string);
            if (!officialSource || pageUrl == null) return;
            try { using (Process.Start(new ProcessStartInfo(pageUrl) { UseShellExecute = true })) { } }
            catch (Exception) { NewsActivity.Text = "无法打开浏览器，请在 GitHub 仓库的 Releases 页面查看。"; }
        }

        private void RenderNews()
        {
            var desktopVersion = typeof(ConsoleWindow).Assembly.GetName().Version.ToString();
            var offered = inspection?.Offer != null;
            NewsVersions.Text = "控制台 v" + UpdateInspection.Display(desktopVersion) + "    ·    插件 " +
                (installedPluginVersion == null ? "未安装" : "v" + UpdateInspection.Display(installedPluginVersion));
            NewsTitle.Text = news != null ? "塔塔露帮手 v" + UpdateInspection.Display(news.Version)
                : CheckingNews ? "正在检查版本…" : newsError != null ? "暂时无法检查更新"
                : inspection?.NeedsSetup == true ? "检查练习环境" : "暂无新版本";
            NewsDetail.Text = newsError != null ? (news == null ? newsError : "GitHub 已发布新版本。" + newsError) : offered
                ? (inspection.Console && inspection.Plugin ? "控制台和插件都可以更新。" :
                    inspection.Console ? "有新版控制台可用。" : "有新版练习插件可用。")
                : inspection?.NeedsSetup == true ? inspection.Status
                : news != null ? "GitHub 已发布新版本，当前游戏版本的安装包尚未同步。稍后会自动再检查。"
                : CheckingNews ? "正在核对适配当前游戏版本的安装包。"
                : "保持控制台打开，有新版本时会在这里提醒你。";
            // Installed notes are display-only. They must never create an offer, a badge or a reminder.
            var notesVersion = news?.Version ?? desktopVersion;
            var notes = news == null ? bundledNotes : news.Notes;
            NewsNotesTitle.Text = (news == null ? "当前控制台 " : "") + "v" + UpdateInspection.Display(notesVersion) + " 更新笔记";
            NewsNotes.Text = string.IsNullOrWhiteSpace(notes) ? "" :
                string.Join("\n", notes.Split('\n').Select(line => "•  " + line));
            NewsNotesTitle.Visibility = NewsNotes.Visibility = string.IsNullOrWhiteSpace(notes) ? Visibility.Collapsed : Visibility.Visible;
            var tag = news == null && !string.IsNullOrWhiteSpace(notes) ? "v" + desktopVersion : news?.Tag;
            NewsReleaseButton.Tag = tag;
            NewsReleaseButton.Visibility = officialSource && GitHubReleaseNews.ReleasePage(tag) != null
                ? Visibility.Visible : Visibility.Collapsed;
            NewsActivity.Text = (officialSource ? "GitHub 正式版" : "自定义更新源") +
                (CheckingNews ? "   ·   正在检查…" : checkedAt == default ? "" : "   ·   " + checkedAt.ToString("MM-dd HH:mm") + " 检查") +
                "   ·   每 15 分钟自动检查";
            NewsRows.Children.Clear();
            if (inbox != null)
            {
                foreach (var item in inbox.History.Where(m => m.Version != notesVersion || (news == null && string.IsNullOrWhiteSpace(notes))))
                {
                    var row = new TextBlock
                    {
                        Margin = new Thickness(0, 6, 6, 4), TextWrapping = TextWrapping.Wrap, LineHeight = 20
                    };
                    row.SetResourceReference(ForegroundProperty, "InkSecondary");
                    row.Inlines.Add(new DateTime(item.FirstSeen, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd") + "     ");
                    var title = "塔塔露帮手 v" + UpdateInspection.Display(item.Version);
                    if (officialSource && GitHubReleaseNews.ReleasePage(item.Tag) != null)
                    {
                        var link = new Hyperlink(new Run(title + " ↗")) { Tag = item.Tag };
                        link.SetResourceReference(ForegroundProperty, "Gold");
                        link.Click += OpenReleaseNotes;
                        row.Inlines.Add(link);
                    }
                    else row.Inlines.Add(title);
                    if (!string.IsNullOrWhiteSpace(item.Notes)) row.Inlines.Add("\n" + item.Notes);
                    NewsRows.Children.Add(row);
                }
            }
            NewsArchive.Visibility = NewsRows.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            SetNewsActions();
        }

        private void SetNewsActions()
        {
            bool canInstall = inspection?.Offer != null;
            RefreshNewsButton.IsEnabled = !CheckingNews && !installing;
            NewsAction.Content = canInstall ? "立即更新" : inspection?.NeedsSetup == true ? "前往设置" : "知道了";
            NewsAction.IsEnabled = !installing && !CheckingNews && (!canInstall || !InPractice);
            SnoozeNewsButton.Visibility = news == null ? Visibility.Collapsed : Visibility.Visible;
            SnoozeNewsButton.IsEnabled = !CheckingNews;
            NewsHint.Text = installing ? "正在处理练习组件" : !canInstall ? "" : InPractice ? "退出练习和房间后可更新"
                : inspection.Console && inspection.Plugin ? "控制台将重启，请另行重启练习客户端"
                : inspection.Console ? "更新后将重启控制台" : "更新后请重启练习客户端";
        }

        private async void NewsActionClicked(object sender, RoutedEventArgs e)
        {
            if (installing || CheckingNews) return;
            var expected = inspection?.Offer;
            if (expected != null && InPractice) return;
            HideNews();
            if (expected == null && inspection?.NeedsSetup != true) return;
            SelectPage(2);
            PageScroll.ScrollToTop();
            if (expected != null) await RunInstallation(expected);
            else GamePath.Focus();
        }
    }
}
