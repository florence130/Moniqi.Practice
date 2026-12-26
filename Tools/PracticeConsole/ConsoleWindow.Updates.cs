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
using Moniqi.Control.Protocol;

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
            await CheckForNews(inspectEnvironment, resumeSoilUpdate: inspectEnvironment);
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
            if (!installing) InstallStatus.Text = "游戏路径已变更，请重新检查更新。";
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

        private async Task CheckForNews(bool inspectEnvironment, bool resumeSoilUpdate = false)
        {
            if (newsStopped || !IsLoaded || installing || CheckingNews) return;
            var path = GamePath.Text.Trim();
            const string source = "";
            var loginChannel = SelectedChannel;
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
                    if (loginChannel == PracticeChannel.Soil) channel += "#soil";
                    if (inbox == null) inbox = new UpdateInbox(Path.Combine(EnvironmentInstaller.DataPath, "messages"), channel);
                    var publication = officialSource ? ReadPublication(token) : Task.FromResult<GitHubReleaseNews.Publication>(null);
                    UpdateInspection result = null;
                    string error = null;
                    Exception inspectionFailure = null;
                    if (File.Exists(path))
                    {
                        try
                        {
                            result = await Task.Run(() =>
                            {
                                var installer = new EnvironmentInstaller(EnvironmentInstaller.ProfileForInspection(loginChannel),
                                    EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, bundled, loginChannel);
                                ApplyLauncherPaths(installer, loginChannel);
                                return installer.InspectUpdates(path, source, inspectEnvironment, token);
                            }, token);
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            inspectionFailure = ex;
                        }
                    }
                    else result = new UpdateInspection("请先在「环境设置」选择国服游戏目录下的 ffxiv_dx11.exe。");

                    var latest = await publication;
                    if (token.IsCancellationRequested || !IsLoaded || installing) return;
                    if (inspectionFailure != null)
                    {
                        var fault = ClassifyFailure(inspectionFailure, PracticeFault.Check);
                        error = fault.Message;
                        RememberError(fault, fault.Stamp(inspectionFailure), loginChannel);
                    }
                    if (resumeSoilUpdate && EnvironmentInstaller.HasStorageChoice && officialSource && loginChannel == PracticeChannel.Soil &&
                        result?.Plugin == true && !result.Console && !result.BundledPlugin && !InPractice)
                    {
                        SetInstalling(true);
                        var progress = new Progress<string>(text => InstallStatus.Text = "继续更新橙月 · " + text);
                        try
                        {
                            var installer = await Task.Run(() =>
                                EnvironmentInstaller.PrepareForChannel(loginChannel, bundled, progress), token);
                            ApplyLauncherPaths(installer, loginChannel);
                            if (await Task.Run(() => installer.TryResumeSoilUpdate(path, result.Offer, progress, token), token))
                                result = UpdateInspection.Ready("卫月和练习插件已更新。请重启练习客户端。");
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            error = "橙月组件更新未完成 · " + ShowFailure(PracticeFault.Update, ex, loginChannel);
                        }
                        finally { SetInstalling(false); }
                        if (token.IsCancellationRequested || !IsLoaded) return;
                    }
                    ReadInstalledBuild();
                    inspection = result;
                    newsError = error;
                    var candidate = UpdateMessage.From(result, latest, bundled.version, installedPluginVersion);
                    news = inbox.Record(candidate);
                    checkedAt = DateTime.Now;
                    if (inspectEnvironment) InstallStatus.Text = ChannelName(loginChannel) + " · " + (error ?? result.Status);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) return;
                    inspection = null;
                    news = null;
                    var fault = ClassifyFailure(ex, PracticeFault.Check);
                    RememberError(fault, fault.Stamp(ex), loginChannel);
                    newsError = fault.Message;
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
            if (!due || installing || CheckingNews || InPractice || !IsActive || ErrorOverlay.IsVisible || WindowState == WindowState.Minimized ||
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

        private void ShowFullDownload(FullDownloadRequiredException exception)
        {
            inspection = UpdateInspection.Download(exception.Release);
            officialSource = GitHubReleaseNews.IsOfficial("", ReleaseInfo.Read());
            newsError = null;
            news = UpdateMessage.From(inspection, null, typeof(ConsoleWindow).Assembly.GetName().Version.ToString(), installedPluginVersion);
            InstallStatus.Text = inspection.Status;
            ShowNews(false);
        }

        private void DownloadLatestWindows()
        {
            // Only this built-in publisher URL can be opened. Never trust a link in feed text or history.
            try { using (Process.Start(new ProcessStartInfo(GitHubReleaseNews.LatestWindows) { UseShellExecute = true })) { } }
            catch (Exception) { NewsDetail.Text = "无法打开浏览器，请手动访问 " + GitHubReleaseNews.LatestWindows; }
        }

        private bool LoadedPluginDiffers(RuntimeSnapshot snapshot)
        {
            if (snapshot == null || snapshot.practiceFramework != (SelectedChannel == PracticeChannel.Soil ? "soil" : "blue"))
                return false;
            var installed = InstalledFor(SelectedChannel);
            if (installed == null) return false;
            if (!string.IsNullOrEmpty(installed.pluginBuildId) && !string.IsNullOrEmpty(snapshot.pluginBuildId))
                return !string.Equals(installed.pluginBuildId, snapshot.pluginBuildId, StringComparison.OrdinalIgnoreCase);
            return Version.TryParse(snapshot.pluginVersion, out _) &&
                UpdateInspection.Number(snapshot.pluginVersion) != UpdateInspection.Number(installed.version);
        }

        private void RenderLoadedPlugin(RuntimeSnapshot snapshot)
        {
            var known = snapshot != null && (snapshot.practiceFramework == "soil" || snapshot.practiceFramework == "blue")
                && Version.TryParse(snapshot.pluginVersion, out _);
            var restart = known && LoadedPluginDiffers(snapshot);
            NewsLoaded.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
            var text = known ? "游戏内已加载" + (snapshot.practiceFramework == "soil" ? "橙月" : "蓝月") +
                " v" + UpdateInspection.Display(snapshot.pluginVersion) +
                (restart ? "，请重启练习客户端使新版生效。" : "") : "";
            if (NewsLoaded.Text != text)
            {
                NewsLoaded.Text = text;
                NewsLoaded.SetResourceReference(TextBlock.ForegroundProperty, restart ? "Gold" : "InkSecondary");
            }
        }

        private void RenderNews()
        {
            var desktopVersion = typeof(ConsoleWindow).Assembly.GetName().Version.ToString();
            var offered = inspection?.Offer != null;
            var bundled = inspection?.BundledPlugin == true;
            var localCheck = !string.IsNullOrEmpty(inspection?.Notice);
            NewsVersions.Text = "控制台 v" + UpdateInspection.Display(desktopVersion) + "    ·    " + ChannelName(SelectedChannel) +
                (installedPluginVersion == null ? "插件暂无安装记录" : "插件已安装 v" + UpdateInspection.Display(installedPluginVersion));
            RenderLoadedPlugin(client.View.State == "connected" ? current : null);
            NewsTitle.Text = bundled ? "可更新" + ChannelName(SelectedChannel) + "插件"
                : news != null ? "塔塔露帮手 v" + UpdateInspection.Display(news.Version)
                : CheckingNews ? "正在检查版本…" : newsError != null ? "暂时无法检查更新"
                : inspection?.NeedsSetup == true ? "检查练习环境" : localCheck ? "已检查本机版本" : "暂无新版本";
            NewsDetail.Text = inspection?.ManualDownload != null ? inspection.Status
                : newsError != null ? (news == null ? newsError : "GitHub 已发布新版本。" + newsError) : offered
                ? (bundled ? "可用随附的插件包更新至 v" + UpdateInspection.Display(inspection.Offer.version) + "。" :
                    inspection.Console && inspection.Plugin ? "控制台和插件都可以更新。" :
                    inspection.Console ? "有新版控制台可用。" : "有新版练习插件可用。") + inspection.Notice
                : inspection?.NeedsSetup == true ? inspection.Status
                : news != null ? "GitHub 已发布新版本，当前游戏版本的安装包尚未同步。稍后会自动再检查。"
                : CheckingNews ? "正在核对适配当前游戏版本的安装包。"
                : inspection?.Status ?? "保持控制台打开，有新版本时会在这里提醒你。";
            // Installed notes are display-only. They must never create an offer, a badge or a reminder.
            var notesVersion = news?.Version ?? desktopVersion;
            var notes = news == null ? bundledNotes : news.Notes;
            NewsNotesTitle.Text = (news == null ? "当前控制台 " : "") + "v" + UpdateInspection.Display(notesVersion) + " 更新笔记";
            NewsNotes.Text = string.IsNullOrWhiteSpace(notes) ? "" :
                string.Join("\n", notes.Split('\n').Select(line => "•  " + line));
            NewsNotesTitle.Visibility = NewsNotes.Visibility = string.IsNullOrWhiteSpace(notes) ? Visibility.Collapsed : Visibility.Visible;
            var tag = news == null && !string.IsNullOrWhiteSpace(notes) ? "v" + desktopVersion : news?.Tag;
            NewsReleaseButton.Tag = tag;
            NewsReleaseButton.Visibility = !bundled && officialSource && GitHubReleaseNews.ReleasePage(tag) != null
                ? Visibility.Visible : Visibility.Collapsed;
            NewsActivity.Text = (bundled ? "随包插件" : localCheck ? "本机版本核对" : officialSource ? "GitHub 正式版" : "内置更新源") +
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
            bool manual = inspection?.ManualDownload != null;
            RefreshNewsButton.IsEnabled = !CheckingNews && !installing;
            NewsAction.Content = manual ? "下载最新版 ↗" : canInstall ? "立即更新" : inspection?.NeedsSetup == true ? "前往设置" : "知道了";
            NewsAction.ToolTip = manual ? GitHubReleaseNews.LatestWindows : null;
            NewsAction.IsEnabled = !installing && !CheckingNews && (!canInstall || !InPractice);
            SnoozeNewsButton.Visibility = news == null ? Visibility.Collapsed : Visibility.Visible;
            SnoozeNewsButton.IsEnabled = !CheckingNews;
            NewsHint.Text = installing ? "正在处理练习组件" : manual ? "从 GitHub 下载完整包" : !canInstall ? "" : InPractice ? "退出练习和房间后可更新"
                : inspection.Console && inspection.Plugin ? "控制台将重启，请另行重启练习客户端"
                : inspection.Console ? "更新后将重启控制台" : "更新后请重启练习客户端";
        }

        private async void NewsActionClicked(object sender, RoutedEventArgs e)
        {
            if (installing || CheckingNews) return;
            if (inspection?.ManualDownload != null) { DownloadLatestWindows(); return; }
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
