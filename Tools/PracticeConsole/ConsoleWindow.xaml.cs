using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                EnvironmentInstaller.CleanupReplacedConsoleFiles(AppDomain.CurrentDomain.BaseDirectory);
                var temp = Directory.CreateDirectory(Path.Combine(EnvironmentInstaller.CachePath, "temp")).FullName;
                Environment.SetEnvironmentVariable("TEMP", temp);
                Environment.SetEnvironmentVariable("TMP", temp);
            }
            catch (Exception error)
            {
                ShowFatal(PracticeFault.Startup, error);
                return;
            }
            var login = args.Length == 1 ? args[0] : null;
            try { new Application().Run(new ConsoleWindow(login == EnvironmentInstaller.LoginArgument, login == EnvironmentInstaller.SoilLoginArgument)); }
            catch (Exception error) { ShowFatal(PracticeFault.Desktop, error); }
        }

        private static void ShowFatal(PracticeFault fault, Exception error)
        {
            var report = fault.Report(fault.Stamp(error), typeof(Program).Assembly.GetName().Version.ToString(), null, null, null);
            MessageBox.Show(report + "\n\n按 Ctrl+C 可复制此报告。", "塔塔露帮手", MessageBoxButton.OK, MessageBoxImage.Error);
            Environment.ExitCode = 1;
        }
    }

    public sealed class Preferences
    {
        public bool actTimeline { get; set; } = true;
        public bool actMeter { get; set; } = true;
        public bool cactbotVoice { get; set; }
        public string cactbotAddress { get; set; }
        public int theme { get; set; }
        public string alias { get; set; } = "冒险者";
        public string game { get; set; } = "";
        public string updateSource { get; set; } = "";
        public string url { get; set; } = "";
        public string soilUrl { get; set; } = "";
        public string launcher { get; set; } = "";
        public bool soilLogin { get; set; }
        public int seedMode { get; set; }
        public int fixedSeed { get; set; } = 2026;
        public DragonsongTarget[] dragonsongTargets { get; set; }
        public string actPageId { get; set; }
        public string actStyle { get; set; } = "";
        public bool edenAutoEnabled { get; set; }
    }

    public partial class ConsoleWindow : Window
    {
        private readonly Random practiceSeeds = new Random();
        private readonly PracticeSeedSelection seedSelection = new PracticeSeedSelection();

        private sealed class Option
        {
            public string Id { get; }
            public string Label { get; }
            public int JobId { get; }
            public string Group { get; }
            public string Icon => JobId >= 19 && JobId <= 42 ? "/MoniqiConsole;component/JobIcons/" + JobId + ".png" : null;
            public Visibility IconVisibility => Icon == null ? Visibility.Collapsed : Visibility.Visible;
            public Option(string id, string label, int jobId = 0, string group = null) { Id = id; Label = label; JobId = jobId; Group = group; }
            public override string ToString() => Label;
        }

        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = ControlContract.MaxFrameBytes };
        private ControlClient client;
        private GameConnection.Instance boundGame;
        private System.Threading.Mutex gameClaim;
        private bool changingGames, scopedPipe, syncingOptions;
        private DateTime nextScan;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        private readonly Preferences settings;
        private readonly string settingsPath = Path.Combine(EnvironmentInstaller.DataPath, "settings.json");
        private static readonly string[] MeterPresets = PracticeOverlayFiles.MeterPresets;
        private readonly ActOverlays overlays = new ActOverlays();
        private LastRunSnapshot lastRun;
        private string lastRuntime;
        private string VoiceEndpoint => string.IsNullOrWhiteSpace(VoiceAddress.Text) ? OverlayConnection.DefaultAddress : VoiceAddress.Text.Trim();
        private int page;
        private DateTime nextConnect;
        private string gameConnectionError, practiceLoadFailure, lastBannerKey;
        private int connectedGamePid;
        private bool checkingGame;
        private ReleaseInfo installedBlue, installedSoil;
        private PracticeChannel SelectedChannel => UpdateChannel.SelectedIndex == 1 ? PracticeChannel.Soil : PracticeChannel.Blue;
        private static string ChannelName(PracticeChannel channel) => channel == PracticeChannel.Soil ? "橙月" : "蓝月";
        private ReleaseInfo InstalledFor(PracticeChannel channel) => channel == PracticeChannel.Soil ? installedSoil : installedBlue;
        private string installedPluginVersion => InstalledFor(SelectedChannel)?.version;
        private PracticeChannel ConnectedChannel => current?.practiceFramework == "soil" ? PracticeChannel.Soil :
            current?.practiceFramework == "blue" ? PracticeChannel.Blue : SelectedChannel;

        private void ReadInstalledBuild()
        {
            ReleaseInfo Read(PracticeChannel channel)
            {
                try { return EnvironmentInstaller.ReadChannelRelease(EnvironmentInstaller.ProfileFor(channel), channel); }
                catch (Exception) { return null; }
            }
            installedBlue = Read(PracticeChannel.Blue);
            installedSoil = Read(PracticeChannel.Soil);
        }

        private void UpdateChannelChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized || !IsLoaded) return;
            CancelNewsCheck();
            ClearNewsOffer();
            inbox = null;
            // An override points at one specific plugin archive. Keep the old blue preference intact.
            if (settings.soilLogin) settings.soilUrl = PluginUrl.Text;
            else settings.url = PluginUrl.Text;
            PluginUrl.Text = SelectedChannel == PracticeChannel.Soil ? settings.soilUrl : settings.url;
            practiceLoadFailure = null;
            ReadInstalledBuild();
            Save();
            if (!installing) InstallStatus.Text = "已选择" + ChannelName(SelectedChannel) + "环境，可检查更新或直接登录。";
        }

        private void SetInstalling(bool busy)
        {
            installing = busy;
            LoginChoices.IsEnabled = UpdateChannel.IsEnabled = Install.IsEnabled = LocalLogin.IsEnabled = !busy;
        }

        private RuntimeSnapshot current;
        private bool initialized, installing;
        private string noticeId, appearanceRuntime, appliedAlias;
        private bool appliedOutfit;
        private static readonly string[] Seats = { "MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4" };
        private static readonly string[] Jobs = { "骑士", "武僧", "战士", "龙骑士", "吟游诗人", "白魔法师", "黑魔法师", "", "召唤师", "学者", "", "忍者", "机工士", "暗黑骑士", "占星术士", "武士", "赤魔法师", "", "绝枪战士", "舞者", "钐镰客", "贤者", "蝰蛇剑士", "绘灵法师" };
        private static string JobName(int id) => id >= 19 && id <= 42 ? Jobs[id - 19] : "队员";

        private static readonly string[] PageTitles = { "副本练习", "战绩历史", "环境设置", "联机房间" };
        private static readonly string[] PageIcons =
        {
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_cockpit.png",
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_meter.png",
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_setup.png",
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_rooms.png",
        };

        public ConsoleWindow(bool launchPractice = false, bool launchSoil = false)
        {
            InitializeComponent();
            ReadInstalledBuild();
            var releaseVer = UpdateInspection.Display(typeof(ConsoleWindow).Assembly.GetName().Version.ToString());
            Title = "塔塔露帮手 · v" + releaseVer;
            if (VersionBadgeText != null)
            {
                try { bundledNotes = GitHubReleaseNews.Preview(ReleaseInfo.Read().updateNotes); }
                catch { }
                VersionBadgeText.Text = "v" + releaseVer + " · 绝境战练习台";
            }
            try { settings = json.Deserialize<Preferences>(File.ReadAllText(settingsPath)) ?? new Preferences(); }
            catch { settings = new Preferences(); }
            InitializeDragonsongTargets();

            PracticeOverlayFiles.Install();
            overlays.Status += message => OverlayStatus.Text = message;
            VoiceAddress.Text = string.IsNullOrWhiteSpace(settings.cactbotAddress) ? OverlayConnection.DefaultAddress : settings.cactbotAddress;
            ActTimeline.IsChecked = settings.actTimeline;
            ActMeter.IsChecked = settings.actMeter;
            ActStyle.ItemsSource = MeterPresets;
            settings.actStyle = NormalizeMeterStyle(settings.actStyle);
            try { PracticeOverlayFiles.MeterUrlFor(settings.actStyle); }
            catch (ArgumentException) { settings.actStyle = "bars"; CopyStatus.Text = "已保存的地址无效，已恢复本地条形。"; }
            if (!Guid.TryParseExact(settings.actPageId, "N", out _)) settings.actPageId = Guid.NewGuid().ToString("N");
            ActStyle.Text = settings.actStyle;
            SpeakLive.IsChecked = requestRaidboss = settings.cactbotVoice;
            client = new ControlClient(Encode, s => json.Deserialize<ControlResponse>(s), sharePipeBetweenPolls: true);

            syncingOptions = true;
            try
            {
                Alias.Text = settings.alias;
                UpdateChannel.SelectedIndex = settings.soilLogin ? 1 : 0;
                GamePath.Text = settings.game;
                PluginUrl.Text = settings.soilLogin ? settings.soilUrl : settings.url;
                UpdateSource.Text = settings.updateSource;
                FixedSeedCheck.IsChecked = settings.seedMode == 1;
                SeedInput.Text = (settings.fixedSeed > 0 ? settings.fixedSeed : 2026).ToString(CultureInfo.InvariantCulture);
                SeedInput.Opacity = FixedSeedCheck.IsChecked == true ? 1.0 : 0.78;
            }
            finally { syncingOptions = false; }

            if (string.IsNullOrEmpty(GamePath.Text))
            {
                GamePath.Text = EnvironmentInstaller.DetectGameExecutable();
            }

            initialized = true;
            Theme.SelectedIndex = Math.Max(0, Math.Min(3, settings.theme));
            ApplyThemePalette(Theme.SelectedIndex);
            SelectPage(0);
            UpdateDutyBanner();

            timer.Tick += (s, e) => Refresh();
            Loaded += async (s, e) =>
            {
                timer.Start();
                Refresh();
                if (launchPractice || launchSoil) await OpenPracticeLogin(launchSoil ? PracticeChannel.Soil : PracticeChannel.Blue);
                if (IsLoaded) await StartNews(!launchPractice && !launchSoil);
            };
            Closing += (s, e) =>
            {
                if (installing)
                {
                    e.Cancel = true;
                    InstallStatus.Text = "组件安装中，完成后即可关闭。";
                    SelectPage(2);
                }
            };
            Closed += (s, e) =>
            {
                timer.Stop();
                StopNews();
                client.Dispose();
                gameClaim?.Dispose();
                overlays.StopPreview();
                ObserveAct(null);
                Save();
            };
        }

        private volatile bool requestRaidboss;

        private string Encode(ControlRequest request)
        {
            if (request.operation == "hello") request.queryCommandId = ControlContract.DesktopRoomsFeature;
            if (request.operation == "status")
            {
                request.queryCommandId = requestRaidboss && current?.capabilities?.Contains(ControlContract.RaidbossFeature) == true
                    ? ControlContract.RaidbossFeature
                    : current?.capabilities?.Contains(ControlContract.CueFeature) == true
                        ? ControlContract.CueFeature
                        : ControlContract.TeachingFeature;
                if (current?.capabilities?.Contains("command.setPartySetup") == true)
                    request.queryCommandId += "+" + ControlContract.FormationFeature;
                if (current?.capabilities?.Contains("command.setCasterMobileCast") == true)
                    request.queryCommandId += "+" + ControlContract.CasterMobileCastFeature;
                if (current?.capabilities?.Contains("command.setPracticeOptions") == true)
                    request.queryCommandId += "+" + ControlContract.PracticeOptionsFeature;
                if (current?.capabilities?.Contains(ControlContract.LimitBreakControlFeature) == true)
                    request.queryCommandId += "+" + ControlContract.LimitBreakControlFeature;
                if (current?.capabilities?.Contains(ControlContract.BriefingFeature) == true)
                    request.queryCommandId += "+" + ControlContract.BriefingFeature;
                if (current?.capabilities?.Contains(ControlContract.LastRunFeature) == true)
                {
                    request.queryCommandId += "+" + ControlContract.LastRunFeature;
                    request.queryCommandId += ControlContract.KnownRunToken(current?.lastRun);
                }
                request.queryCommandId += "+" + ControlContract.DiagnosticsFeature;
            }
            var writer = new JavaScriptSerializer();
            var text = writer.Serialize(request);
            if (request.command == null) return text;
            // Older v2 plugins reject unknown command fields even when null.
            var body = (Dictionary<string, object>)writer.DeserializeObject(text);
            var fields = (Dictionary<string, object>)body["command"];
            if (request.command.action != "setPartySetup") { fields.Remove("partyJobs"); fields.Remove("dancePartnerSeat"); }
            if (request.command.action != "setPresentation" && !UsesRoomAlias(request.command.action)) fields.Remove("playerAlias");
            if (request.command.action != "setPracticeOptions") fields.Remove("practiceOptions");
            if (request.command.action != "setLimitBreak") fields.Remove("limitBreakControl");
            if (request.command.strategy == null) fields.Remove("strategy");
            if (request.command.dragonsongTargets == null) fields.Remove("dragonsongTargets");
            if (request.command.roomOptions == null) fields.Remove("roomOptions");
            else if (request.command.roomOptions.portMapping == null)
                ((Dictionary<string, object>)fields["roomOptions"]).Remove("portMapping");
            return writer.Serialize(body);
        }

        private bool Save()
        {
            settings.cactbotVoice = SpeakLive.IsChecked == true;
            settings.cactbotAddress = VoiceEndpoint;
            settings.actTimeline = ActTimeline.IsChecked == true;
            settings.actMeter = ActMeter.IsChecked == true;
            settings.theme = Theme.SelectedIndex;
            settings.alias = Alias.Text.Trim();
            settings.game = GamePath.Text;
            if (SelectedChannel == PracticeChannel.Soil) settings.soilUrl = PluginUrl.Text;
            else settings.url = PluginUrl.Text;
            settings.updateSource = UpdateSource.Text.Trim();
            settings.soilLogin = SelectedChannel == PracticeChannel.Soil;
            settings.seedMode = FixedSeedCheck.IsChecked == true ? 1 : 0;
            if (int.TryParse(SeedInput.Text.Trim(), out var parsedSeed) && parsedSeed > 0)
                settings.fixedSeed = parsedSeed;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                File.WriteAllText(settingsPath, json.Serialize(settings));
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private void Navigate(object sender, RoutedEventArgs e) => SelectPage(int.Parse((string)((Button)sender).Tag));

        private static FrameworkElement BuildNavContent(string iconUri, string title, bool active)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var img = new Image
            {
                Width = 19,
                Height = 19,
                Margin = new Thickness(0, 0, 8, 0),
                Opacity = active ? 1.0 : 0.80,
                Source = new BitmapImage(new Uri(iconUri))
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            stack.Children.Add(img);
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });
            return stack;
        }

        private void SelectPage(int index)
        {
            if (page != index) PageScroll.ScrollToTop();
            page = index;
            var panels = new FrameworkElement[] { Practice, MeterPage, SetupPage, RoomsPage };
            var tabs = new[] { PracticeTab, MeterTab, SetupTab, RoomsTab };
            for (int i = 0; i < panels.Length; i++)
            {
                bool active = i == index;
                panels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                tabs[i].Content = BuildNavContent(PageIcons[i], PageTitles[i], active);
                if (active)
                {
                    tabs[i].SetResourceReference(BackgroundProperty, "AccentSoft");
                    tabs[i].SetResourceReference(BorderBrushProperty, "Accent");
                    tabs[i].SetResourceReference(ForegroundProperty, "Ink");
                }
                else
                {
                    tabs[i].Background = Brushes.Transparent;
                    tabs[i].BorderBrush = Brushes.Transparent;
                    tabs[i].SetResourceReference(ForegroundProperty, "InkSecondary");
                }
            }
            TitleText.Text = PageTitles[index];
            TitleIcon.Source = new BitmapImage(new Uri(PageIcons[index]));
            if (page == 1)
            {
                RenderLastRun();
            }
        }

        private void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void MaximizeRestoreWindow(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void CloseWindow(object sender, RoutedEventArgs e) => Close();

        private void WindowStateChanged(object sender, EventArgs e)
        {
            if (RootBorder == null || MaxRestorePath == null) return;
            bool max = WindowState == WindowState.Maximized;
            RootBorder.Padding = max ? new Thickness(7) : new Thickness(0);
            RootBorder.BorderThickness = max ? new Thickness(0) : new Thickness(1);
            MaxRestorePath.Data = Geometry.Parse(max
                ? "M 2.5,0.5 H 9.5 V 7.5 H 7.5 M 0.5,2.5 H 7.5 V 9.5 H 0.5 Z"
                : "M 0.5,0.5 H 9.5 V 9.5 H 0.5 Z");
        }

        private void ApplyThemePalette(int themeIndex)
        {
            var palettes = new[]
            {
                // 0: 暗金 (Obsidian Slate & Champagne Gold)
                new[]
                {
                    "#0F1218", "#171B24", "#242B3A", "#12161E", "#141821", "#1B202C", "#212736", "#151923",
                    "#252C3D", "#2D3549", "#2A3244", "#3D4861", "#F3F5F9", "#D5DCE8", "#8E99AE",
                    "#D6AB58", "#E6BF72", "#EACF92", "#24D6AB58", "#14171F", "#E8C478",
                    "#1FE05D68", "#59E05D68", "#F28B94", "#343D52", "#448E99AE"
                },
                // 1: 星夜 (Astral Midnight & Crystal Blue)
                new[]
                {
                    "#0C111C", "#131B2B", "#202D45", "#0F1624", "#111827", "#182235", "#1E2A40", "#121A2A",
                    "#23304A", "#2B3B5A", "#273652", "#3A5078", "#F0F5FD", "#D2E0F5", "#889EC0",
                    "#4C9AFF", "#6EB0FF", "#8CC2FF", "#244C9AFF", "#09111E", "#75B6FF",
                    "#1FE05D68", "#59E05D68", "#F48FB1", "#30415F", "#44889EC0"
                },
                // 2: 墨玉 (Graphite & Celadon Jade)
                new[]
                {
                    "#0E1314", "#151D1F", "#222F33", "#111719", "#131A1C", "#1A2326", "#202B2F", "#141C1E",
                    "#253237", "#2D3D43", "#29373C", "#3B4F56", "#EFF6F5", "#D1E2E0", "#89A1A4",
                    "#3DB89A", "#57CCAF", "#7EE0C7", "#243DB89A", "#081713", "#62D4B7",
                    "#1FE05D68", "#59E05D68", "#F28B94", "#314247", "#4489A1A4"
                },
                // 3: 浅色 (Porcelain Ivory & Royal Bronze)
                new[]
                {
                    "#EAECEF", "#FFFFFF", "#D8DCE5", "#F0F2F6", "#F5F6F9", "#FFFFFF", "#F7F8FB", "#F3F5F8",
                    "#EBEEF3", "#E1E5ED", "#DCE0E9", "#BFC6D6", "#181D27", "#343D4F", "#667085",
                    "#B88022", "#CA9232", "#A47019", "#1EB88022", "#FFFFFF", "#9C6A14",
                    "#16D93848", "#52D93848", "#C92A3A", "#C7CEDB", "#55667085"
                }
            };
            var keys = new[]
            {
                "RailBg", "RailCard", "RailLine", "HeaderBg", "Canvas", "Card", "CardAlt", "InputBg",
                "Soft", "HoverBg", "Line", "LineStrong", "Ink", "InkSecondary", "Muted",
                "Accent", "AccentHi", "AccentBorder", "AccentSoft", "OnAccent", "Gold",
                "DangerSoft", "DangerLine", "DangerInk", "SwitchOff", "ScrollThumb"
            };
            var colors = palettes[Math.Max(0, Math.Min(palettes.Length - 1, themeIndex))];
            for (int i = 0; i < keys.Length; i++)
                Application.Current.Resources[keys[i]] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
        }

        private void ThemeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized) return;
            ApplyThemePalette(Theme.SelectedIndex);
            foreach (var b in new[] { Autoplay, CasterMobileCast, God, Teaching, Briefing, RoomBriefing })
                if (b != null) b.DataContext = null;
            formationKey = null;
            displayedRun = null;
            SelectPage(page);
            if (IsLoaded) Render(client.View);
            Save();
        }

        private void WindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (CockpitLeftColumn == null || CockpitRight == null) return;
            bool stack = e.NewSize.Width < 900;
            CockpitLeftColumn.Width = new GridLength(stack ? 1 : 1.12, GridUnitType.Star);
            CockpitGapColumn.Width = new GridLength(stack ? 0 : 13);
            CockpitRightColumn.Width = stack ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(CockpitRight, stack ? 0 : 2);
            Grid.SetRow(CockpitRight, stack ? 1 : 0);
        }

        private static string Id(ComboBox box) => (box.SelectedItem as Option)?.Id;

        private static void Options(ComboBox box, IEnumerable<Option> options, string preferred = null, bool follow = false)
        {
            var items = options.ToArray();
            var old = box.ItemsSource as Option[];
            bool unchanged = old != null && old.Length == items.Length && old.Zip(items, (a, b) => a.Id == b.Id && a.Label == b.Label && a.Group == b.Group).All(s => s);
            if (unchanged && (!follow || string.IsNullOrEmpty(preferred) || Id(box) == preferred)) return;
            var previous = Id(box);
            if (unchanged) items = old;
            else
            {
                if (items.Length > 1 && items.Any(i => i.Group != items[0].Group))
                    CollectionViewSource.GetDefaultView(items).GroupDescriptions.Add(new PropertyGroupDescription(nameof(Option.Group)));
                box.ItemsSource = items;
            }
            box.SelectedItem = (follow ? items.FirstOrDefault(i => i.Id == preferred) : null)
                ?? items.FirstOrDefault(i => i.Id == previous)
                ?? items.FirstOrDefault(i => i.Id == preferred)
                ?? items.FirstOrDefault();
        }

        private static string CleanDutyLabel(DutyInfo duty)
        {
            if (duty.id == "dragonsong") return "龙诗绝境战";
            if (duty.id == "fru") return "伊甸绝境战";
            if (duty.id == "uwu") return "神兵绝境战";
            return duty.name;
        }

        private void UpdateDutyBanner()
        {
            if (DutyBannerBrush == null) return;
            var dutyId = Id(Duty) ?? current?.dutyId ?? "";
            string key = string.IsNullOrEmpty(dutyId) ? "workshop" : dutyId;
            if (key != lastBannerKey)
            {
                lastBannerKey = key;
                string bannerFile = key == "dragonsong" ? "banner_dsr.png"
                    : key == "fru" ? "banner_fru.png"
                    : key == "uwu" ? "banner_uwu.png"
                    : key == "training" ? "banner_training.png"
                    : "banner_workshop.png";
                DutyBannerBrush.ImageSource = new BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/UiIcons/" + bannerFile));
            }

            if (key == "dragonsong")
            {
                if (DutyBannerCategory != null) DutyBannerCategory.Text = "ULTIMATE RAID · 绝龙诗 DSR";
                DutyBannerTitle.Text = "幻想龙诗绝境战";
                DutySyncBadge.Text = "Lv.90 · i605 满嵌食物同步";
            }
            else if (key == "fru")
            {
                if (DutyBannerCategory != null) DutyBannerCategory.Text = "ULTIMATE RAID · 绝伊甸 FRU";
                DutyBannerTitle.Text = "光暗未来绝境战 (绝伊甸)";
                DutySyncBadge.Text = "Lv.100 · i735 满嵌食物 · 4级宝药";
            }
            else if (key == "uwu")
            {
                if (DutyBannerCategory != null) DutyBannerCategory.Text = "ULTIMATE RAID · 绝神兵 UWU";
                DutyBannerTitle.Text = "究极神兵绝境战";
                DutySyncBadge.Text = "Lv.70 · i375 满嵌食物同步";
            }
            else if (key == "training")
            {
                if (DutyBannerCategory != null) DutyBannerCategory.Text = "TRAINING GROUND · 木人演练";
                DutyBannerTitle.Text = "木人练习场";
                DutySyncBadge.Text = "90 级 · 装等 605 / 100 级 · 装等 735";
            }
            else
            {
                if (DutyBannerCategory != null) DutyBannerCategory.Text = "TATARU'S RAID HELPER";
                DutyBannerTitle.Text = "塔塔露帮手";
                DutySyncBadge.Text = "进入旅馆房间后即可开始练习";
            }
        }

        private void DutyChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDutyBanner();
            UpdatePhases();
        }

        private readonly PracticeEntrySelection entrySelection = new();
        private bool updatingPhases;

        private bool EntryAvailable(string dutyId, string phaseId) =>
            PracticeEntry.Available(current?.duties?.FirstOrDefault(d => d.id == dutyId)).Any(p => p.Id == phaseId);

        private void UpdatePhases(bool followRuntime = false)
        {
            if (Phase == null || updatingPhases) return;
            bool isFru = Id(Duty) == "fru";
            if (EdenJobHint != null) EdenJobHint.Visibility = isFru ? Visibility.Visible : Visibility.Collapsed;
            if (EdenFullRow != null) EdenFullRow.Visibility = isFru && current?.capabilities?.Contains("command.setPracticeOptions") == true ? Visibility.Visible : Visibility.Collapsed;

            var duty = current?.duties?.FirstOrDefault(d => d.id == Id(Duty));
            var entries = PracticeEntry.Available(duty);
            var selected = followRuntime && duty?.id == current?.dutyId ? PracticeEntry.Selected(entries, current?.phaseId) : null;
            updatingPhases = true;
            try
            {
                Options(Phase, entries.Select(p => new Option(p.Id, p.Label, group: p.Group)), selected?.Id, followRuntime);
                Phase.IsEnabled = Phase.Items.Count > 0;
            }
            finally { updatingPhases = false; }
            UpdateStrategy();
        }

        private void PhaseChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!updatingPhases) UpdateStrategy();
        }

        private void UpdateStrategy()
        {
            UpdateLocalTargetEditor();
            var selected = current?.duties?.FirstOrDefault(d => d.id == Id(Duty))?.phases?.FirstOrDefault(p => p.id == Id(Phase));
            var help = selected == null ? Id(Duty) == "fru" ? "勾选「连续练习」后可选择起点。" : null
                : string.Join("\n", new[] { Phase.SelectedItem?.ToString(),
                string.IsNullOrWhiteSpace(selected.strategy) ? null : "打法  " + selected.strategy,
                selected.validation }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if ((Phase.ToolTip as TextBlock)?.Text != help)
                Phase.ToolTip = help == null ? null : new TextBlock { Text = help, MaxWidth = 328, TextWrapping = TextWrapping.Wrap };
        }

        private void SeedModeChanged(object sender, RoutedEventArgs e)
        {
            if (SeedInput == null || syncingOptions) return;
            SeedInput.Opacity = FixedSeedCheck.IsChecked == true ? 1.0 : 0.78;
            seedSelection.Edit(false);
            RenderSeed();
            Save();
            if (FixedSeedCheck.IsChecked != true) UpdateRetrySeed(0);
            else if (int.TryParse(SeedInput.Text, out int value) && value > 0) UpdateRetrySeed(value);
        }

        private ControlCommand pendingRetrySeed;

        private void UpdateRetrySeed(int seed)
        {
            if (current?.capabilities?.Contains("command.setRetrySeed") != true) return;
            pendingRetrySeed = new ControlCommand { action = "setRetrySeed", dutyId = current.dutyId,
                runtimeId = current.runtimeId, seed = seed };
            FlushRetrySeed(client.View);
        }

        private void FlushRetrySeed(ControlClientView view)
        {
            if (pendingRetrySeed == null) return;
            if (view.State != "connected" || current?.runtimeId != pendingRetrySeed.runtimeId ||
                current?.dutyId != pendingRetrySeed.dutyId) pendingRetrySeed = null;
            else if (!view.CommandPending && !current.busy)
            {
                if (view.Can("setRetrySeed")) client.Submit(pendingRetrySeed);
                pendingRetrySeed = null;
            }
        }

        private void SeedInputChanged(object sender, TextChangedEventArgs e)
        {
            if (!initialized || syncingOptions) return;
            seedSelection.Edit(true);
            RenderSeed();
        }

        private void RenderSeed()
        {
            int live = current?.practiceOptions?.lastSeed ?? 0;
            var selection = seedSelection.Resolve(live, FixedSeedCheck.IsChecked == true, SeedInput.Text);
            LockLastSeedBtn.Content = selection.Pending ? "锁定新值" : "锁定本轮";
            LockLastSeedBtn.IsEnabled = selection.Value > 0 && !seedSelection.Waiting;
            LiveSeedText.Text = selection.Pending
                ? selection.Value > 0 ? "待用种子 " + selection.Value : "请输入正整数种子"
                : live > 0 ? "本轮种子 " + live + (FixedSeedCheck.IsChecked == true ? " · 已固定" : " · 随机")
                : "随机点名模式";
        }

        private int NextFreshSeed()
        {
            int last = current?.practiceOptions?.lastSeed ?? 0;
            int.TryParse(SeedInput?.Text?.Trim() ?? "", out var typed);
            int candidate;
            int guard = 0;
            do
            {
                candidate = practiceSeeds.Next(100000, 99999999);
            }
            while ((candidate == last || candidate == typed) && ++guard < 16);
            return candidate;
        }

        private void SetFixedSeed(int next)
        {
            syncingOptions = true;
            try
            {
                SeedInput.Text = next.ToString(CultureInfo.InvariantCulture);
                FixedSeedCheck.IsChecked = true;
                SeedInput.Opacity = 1.0;
            }
            finally { syncingOptions = false; }
            seedSelection.Edit(false);
            RenderSeed();
            Save();
        }

        private void RollSeedClicked(object sender, RoutedEventArgs e)
        {
            int next = NextFreshSeed();
            SetFixedSeed(next);
            UpdateRetrySeed(next);
            Notice.Text = "已固定新种子 " + next + "，下次开始或重开时生效。";
        }

        private void SeedInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            if (!int.TryParse(SeedInput.Text.Trim(), out var typed) || typed <= 0)
            {
                Notice.Text = "请输入大于 0 的正整数种子。";
                return;
            }
            e.Handled = true;
            SetFixedSeed(typed);
            if (current != null && (current.state == "running" || current.state == "paused" || current.state == "ready"))
                SubmitStageWithSeed(typed, "已按指定种子 " + typed + " 重开当前阶段。");
            else
                Notice.Text = "已设定固定种子 " + typed + "。";
        }

        private void LockLastSeedClicked(object sender, RoutedEventArgs e)
        {
            var selection = seedSelection.Resolve(current?.practiceOptions?.lastSeed ?? 0, FixedSeedCheck.IsChecked == true, SeedInput.Text);
            if (selection.Value <= 0 || seedSelection.Waiting) return;
            SetFixedSeed(selection.Value);
            UpdateRetrySeed(selection.Value);
            Notice.Text = selection.Pending ? "已固定新种子 " + selection.Value + "，下次开始或重开时生效。"
                : "已锁定本轮种子 " + selection.Value + "。";
        }

        private string ResolveResumeConcretePhaseId(string dutyId, string phaseId)
            => PracticeEntry.WithCustomSeed(current?.duties?.FirstOrDefault(d => d.id == dutyId), phaseId);

        private string ResolveLiveInRunStageId(string dutyId)
        {
            var activePhaseId = current?.phaseId ?? "";
            var meterPhase = current?.damageMeter?.phase ?? "";
            if (PracticeEntry.ForStage(dutyId, meterPhase) is { } entry && EntryAvailable(dutyId, entry.Id)) return entry.Id;
            return !string.IsNullOrEmpty(activePhaseId) ? activePhaseId : (Id(Phase) ?? "");
        }

        private void SubmitStageWithSeed(int seed, string pendingNotice, bool reroll = false)
        {
            var view = client.View;
            var dutyId = Id(Duty) ?? current?.dutyId ?? "";
            bool active = current?.dutyId == dutyId && !string.IsNullOrEmpty(dutyId);
            if (!active)
            {
                Notice.Text = "请先进入对应副本练习场地。";
                return;
            }
            bool running = current?.state == "running" || current?.state == "paused";
            bool ready = current?.state == "ready";
            ControlCommand cmd = null;
            if (running)
            {
                string liveStage = ResolveLiveInRunStageId(dutyId);
                var dutyInfo = current?.duties?.FirstOrDefault(d => d.id == dutyId);
                var phaseObj = dutyInfo?.phases?.FirstOrDefault(p => p.id == liveStage && p.available);
                if (phaseObj != null && liveStage != current?.phaseId && view.Can("jump"))
                {
                    cmd = new ControlCommand
                    {
                        action = "jump",
                        dutyId = dutyId,
                        phaseId = liveStage,
                        strategy = phaseObj.strategy,
                        seed = seed
                    };
                }
                else if (view.Can("restart"))
                {
                    cmd = new ControlCommand
                    {
                        action = "restart",
                        dutyId = dutyId,
                        phaseId = current?.phaseId ?? Id(Phase) ?? "",
                        seed = seed
                    };
                }
            }
            else if (ready && view.Can("start"))
            {
                string targetPhase = ResolveResumeConcretePhaseId(dutyId, Id(Phase) ?? "");
                if (!EntryAvailable(dutyId, targetPhase)) { UpdatePhases(); return; }
                var strategy = current?.duties?.FirstOrDefault(d => d.id == dutyId)?.phases?.FirstOrDefault(p => p.id == targetPhase)?.strategy;
                cmd = new ControlCommand
                {
                    action = "start",
                    dutyId = dutyId,
                    phaseId = targetPhase,
                    strategy = strategy,
                    seed = seed
                };
            }

            if (cmd == null)
            {
                Notice.Text = "当前场地状态暂不支持重开阶段。";
                return;
            }
            if (!PrepareDragonsongTargets(cmd)) return;
            var request = client.Submit(cmd);
            if (request == null)
                Notice.Text = "状态变化中，请稍后重试。";
            else
            {
                if (reroll) seedSelection.Submitted(request, seed, FixedSeedCheck.IsChecked == true);
                Notice.Text = pendingNotice;
            }
            Refresh();
        }

        private void RerollRestartClicked(object sender, RoutedEventArgs e)
        {
            int next = NextFreshSeed();
            SubmitStageWithSeed(next, "正在换点名并重开当前阶段。", reroll: true);
        }

        private static bool SameGame(GameConnection.Instance a, GameConnection.Instance b) =>
            a != null && b != null && a.Id == b.Id && a.Started == b.Started;

        private void ScanGames()
        {
            var games = GameConnection.Find(GamePath.Text.Trim());
            changingGames = true;
            try
            {
                if (boundGame != null && !games.Any(game => SameGame(game, boundGame))) Bind(null);
                if (boundGame == null)
                    foreach (var game in games.OrderByDescending(g => GameConnection.HasScopedPipe(g.Id)))
                        if (Bind(game)) break;
                var previous = GameInstance.ItemsSource as GameConnection.Instance[];
                if (previous == null || previous.Length != games.Length || !previous.Zip(games, SameGame).All(same => same))
                    GameInstance.ItemsSource = games;
                GameInstance.SelectedItem = ((GameConnection.Instance[])GameInstance.ItemsSource).FirstOrDefault(game => SameGame(game, boundGame));
            }
            finally { changingGames = false; }
        }

        private bool Bind(GameConnection.Instance game)
        {
            System.Threading.Mutex claim = null;
            if (game != null)
            {
                claim = new System.Threading.Mutex(false, $@"Local\Moniqi.Console.{game.Id}.{game.Started.ToUniversalTime().Ticks}", out var available);
                if (!available) { claim.Dispose(); return false; }
            }
            client.Dispose();
            gameClaim?.Dispose();
            gameClaim = claim;
            ObserveAct(null);
            lastRuntime = null;
            lastRun = displayedRun = null;
            boundGame = game;
            connectedGamePid = 0;
            gameConnectionError = practiceLoadFailure = null;
            seenRoomFault = seenRuntimeProblem = seenLoadProblem = null;
            scopedPipe = game != null && GameConnection.HasScopedPipe(game.Id);
            ResetClient();
            return true;
        }

        private void ResetClient()
        {
            seedSelection.CancelRequest();
            pendingRetrySeed = null;
            var game = boundGame;
            client = new ControlClient(Encode, s => json.Deserialize<ControlResponse>(s),
                scopedPipe ? ControlContract.ProcessPipe(game.Id) : ControlContract.PipeName,
                sharePipeBetweenPolls: !scopedPipe, verifyServer: pipe => game != null && GameConnection.OwnsPipe(pipe, game));
            nextConnect = DateTime.MinValue;
        }

        private void GameSelected(object sender, SelectionChangedEventArgs args)
        {
            if (changingGames || !(GameInstance.SelectedItem is GameConnection.Instance game) || SameGame(game, boundGame)) return;
            if (!Bind(game)) { ScanGames(); Notice.Text = "该游戏客户端已由另一个窗口连接。"; return; }
            Refresh();
        }

        private void Reconnect(object sender, RoutedEventArgs e) { nextScan = nextConnect = DateTime.MinValue; Refresh(); }

        private void Refresh()
        {
            if (DateTime.UtcNow >= nextScan) { nextScan = DateTime.UtcNow.AddSeconds(2); ScanGames(); }
            if (boundGame != null && !scopedPipe && GameConnection.HasScopedPipe(boundGame.Id))
            { client.Dispose(); scopedPipe = true; ResetClient(); }
            var view = client.View;
            if (boundGame != null && view.State != "connected" && DateTime.UtcNow >= nextConnect)
            {
                nextConnect = DateTime.UtcNow.AddSeconds(8);
                if (!checkingGame) RefreshGameConnection();
                if (view.State == "disconnected" || view.State == "error") client.Connect();
            }
            Render(view);
            UpdateNewsAvailability();
        }

        private async void RefreshGameConnection()
        {
            checkingGame = true;
            var game = boundGame;
            try
            {
                var pid = await Task.Run(() => GameConnection.Check(game));
                var channel = ConnectedChannel;
                var failure = await Task.Run(() => PracticeLoadDiagnostic.Read(EnvironmentInstaller.ProfileFor(channel)));
                if (SameGame(game, boundGame))
                {
                    connectedGamePid = pid;
                    practiceLoadFailure = channel == ConnectedChannel && failure != null ? PracticeFault.Load.WithDetail(ChannelName(channel) + " · " + failure) : null;
                    gameConnectionError = null;
                }
            }
            catch (Exception ex)
            {
                connectedGamePid = 0;
                if (SameGame(game, boundGame)) gameConnectionError = ShowFailure(PracticeFault.Inspect, ex);
            }
            finally { checkingGame = false; }
            if (IsLoaded) Render(client.View);
        }

        internal void Render(ControlClientView view)
        {
            current = view.Snapshot;
            ObserveErrors(view);
            var connectedSnapshot = view.State == "connected" ? current : null;
            ObserveAct(connectedSnapshot);
            if (connectedSnapshot != null)
            {
                if (lastRuntime != current.runtimeId) lastRun = displayedRun = null;
                lastRuntime = current.runtimeId;
                if (current.lastRun != null)
                {
                    RecordHistoricalRun(current.lastRun);
                    if (current.lastRun.rows?.Length == Seats.Length || lastRun == null ||
                        (lastRun.runId == current.lastRun.runId && (lastRun.logs?.Length ?? 0) < (current.lastRun.logs?.Length ?? 0)))
                    {
                        lastRun = current.lastRun;
                        RememberLogRun(lastRun);
                    }
                }
            }

            bool compatibilityOnly = view.State == "connected" && current?.state == "compatibility";
            bool starting = view.State == "connected" && current?.state == "starting";
            bool loggedOut = view.State == "connected" && current?.state == "offline" && !current.loggedIn;
            Connection.Content = current?.state == "unavailable" ? "● 状态异常" : starting ? "● 初始化中"
                : compatibilityOnly ? "● 待适配"
                : loggedOut ? "● 角色未登录"
                : view.State == "connected" ? "● 已连接"
                : connectedGamePid != 0 ? "● 只读"
                : view.State == "connecting" ? "◌ 连接中"
                : "○ 未连接";

            TataruOnlineDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                view.State == "connected" && current?.state != "unavailable" && !compatibilityOnly && !loggedOut ? "#52D88A"
                : view.State == "connecting" || connectedGamePid != 0 ? "#E8BE66"
                : "#7D8696"));

            var installedPluginBuild = InstalledFor(ConnectedChannel)?.pluginBuildId;
            if (current != null && view.State == "connected" && !string.IsNullOrEmpty(installedPluginBuild))
            {
                bool matches = string.Equals(current.pluginBuildId, installedPluginBuild, StringComparison.OrdinalIgnoreCase);
                if (!matches && !string.IsNullOrEmpty(current.pluginBuildId)) Connection.Content += " · 待重载";
                var framework = current.practiceFramework == "soil" || current.practiceFramework == "blue" ? ChannelName(ConnectedChannel) + " · " : "";
                Connection.ToolTip = framework + (matches ? "已加载当前安装的练习插件。" : "可在卫月中重载「塔塔露帮手」插件。");
            }
            else Connection.ToolTip = view.State == "error" ? view.Message : null;

            if (view.State == "connected" && !settings.edenAutoEnabled && view.Can("setPracticeOptions") && current?.practiceOptions != null)
            {
                settings.edenAutoEnabled = true;
                Save();
                if (!current.practiceOptions.edenFullPractice)
                {
                    var unlockDraft = current.practiceOptions.Copy();
                    unlockDraft.edenFullPractice = true;
                    client.Submit(new ControlCommand { action = "setPracticeOptions", practiceOptions = unlockDraft });
                }
            }

            var followRuntime = entrySelection.Observe(connectedSnapshot);
            Options(Duty, (current?.duties ?? new DutyInfo[0]).Where(x => x.available && x.id != "uwu").Select(x => new Option(x.id, CleanDutyLabel(x))), current?.dutyId, followRuntime);
            UpdateDutyBanner();
            UpdatePhases(followRuntime);

            var jobs = current?.practiceJob?.supportedJobs ?? new PracticeJobOption[0];
            var edenCombat = Id(Duty) == "fru" && Id(Phase)?.StartsWith("FruEncounterScenario", StringComparison.Ordinal) == true;
            RenderFormation(view, edenCombat);
            Options(Job, jobs.Where(j => j.available && (!edenCombat || j.level == 100))
                .Select(j => new Option(j.jobId + "/" + j.level, j.name, j.jobId)),
                current?.practiceJob?.effectiveJob + "/" + current?.practiceJob?.effectiveLevel);

            bool preparingSummoner = !RoomDisplay.InRoom(current) && (current?.state == "offline" || current?.state == "ready") &&
                (Id(Duty) == "dragonsong" || Id(Duty) == "fru" || Id(Duty) == "training") &&
                (Id(Job)?.StartsWith("27/", StringComparison.Ordinal) == true || current?.practiceJob?.effectiveJob == 27);
            SummonerEntryHint.Visibility = preparingSummoner ? Visibility.Visible : Visibility.Collapsed;
            if (preparingSummoner)
                SummonerEntryHint.Text = "召唤师进场或场内施放「宝石兽召唤」后自动同步巴哈/三神循环。";

            bool fixedDps = current?.capabilities?.Contains("party.fixedDpsSeats") == true;
            Options(Role, new[] { new Option("-1", "自动分配") }.Concat(Seats.Select((s, i) => new Option(i.ToString(), s)).Skip(fixedDps ? 4 : 0)), current?.playerRoleOverride.ToString());

            bool active = current?.dutyId == Id(Duty) && !string.IsNullOrEmpty(Id(Duty));
            bool ready = current?.state == "ready";
            bool running = current?.state == "running" || current?.state == "paused";
            bool inInn = current?.state == "offline";
            Enter.IsEnabled = view.Can("enter") && inInn && Id(Duty) != null;
            Start.IsEnabled = view.Can("start") && active && ready && Id(Phase) != null;
            Jump.IsEnabled = view.Can("jump") && active && (ready || running) && Id(Phase) != null;
            Restart.IsEnabled = view.Can("restart") && active && running;
            RerollRestart.IsEnabled = active && ((running && (view.Can("restart") || view.Can("jump"))) || (ready && view.Can("start") && Id(Phase) != null));
            bool waitingForPull = current?.capabilities?.Contains(ControlContract.WaitingForPull) == true;
            bool countingDown = current?.capabilities?.Contains(ControlContract.CountingDown) == true;
            ResetRun.IsEnabled = view.Can("reset") && active && (running || waitingForPull || countingDown);
            Leave.IsEnabled = view.Can("leave") && current != null && !inInn;

            var primaryStyle = (Style)FindResource("PrimaryButton");
            var normalStyle = (Style)FindResource(typeof(Button));
            Enter.Style = inInn ? primaryStyle : normalStyle;
            Start.Style = !inInn ? primaryStyle : normalStyle;

            SetJob.IsEnabled = (view.Can("setPracticeJob") || view.Can("equipPracticeGearset")) && Id(Job) != null;
            SetJob.Content = inInn ? "装备 100 级套装" : "切换职业";
            SetRole.IsEnabled = view.Can("setPlayerRole");
            ApplyLook.IsEnabled = view.Can("setPresentation");

            RenderRoom(view);
            RenderTacticalSwitchesAndOptions(view);
            RenderCombatStatsPanel();
            UpdateHud(waitingForPull, countingDown);

            if (current != null && (current.room == null || current.room.state == "idle") && !string.IsNullOrEmpty(current.playerAlias))
            {
                bool first = appearanceRuntime != current.runtimeId;
                if (first || appliedAlias != current.playerAlias)
                {
                    if (!Alias.IsKeyboardFocusWithin && (!first || string.IsNullOrEmpty(settings.alias) || settings.alias == "冒险者"))
                        Alias.Text = current.playerAlias;
                    appliedAlias = current.playerAlias;
                }
                if (first || appliedOutfit != current.jobOutfit)
                {
                    Outfit.IsChecked = current.jobOutfit;
                    appliedOutfit = current.jobOutfit;
                }
                appearanceRuntime = current.runtimeId;
            }
            if (current == null) appearanceRuntime = null;

            var state = current?.state;
            bool edenUnchecked = Id(Duty) == "fru" && current?.practiceOptions != null && !current.practiceOptions.edenFullPractice;
            RunState.ToolTip = current == null ? "首次使用时，请在「环境设置」安装插件，登录后进入旅馆房间。"
                : countingDown ? "可在游戏内取消倒计时，返回当次开场。"
                : waitingForPull ? "等队伍就位后，在游戏内点击「开始倒计时」。"
                : state == "ready" ? "确认职业和站位后，点击「开始练习」。"
                : state == "paused" ? "可重开本轮或返回准备。" : null;
            RunState.Text = current == null
                ? (gameConnectionError ?? "未连接游戏 · 请检查环境设置")
                : loggedOut ? "请登录角色并进入旅馆"
                : !string.IsNullOrWhiteSpace(current.blockReason)
                    ? current.blockReason
                    : countingDown ? "开战倒计时"
                    : waitingForPull ? current.room?.state == "running" && !current.room.host
                        ? "已就位 · 等待房主倒计时" : "已就位 · 请在游戏内开始倒计时"
                    : edenUnchecked ? "勾选「连续练习」后选择阶段"
                    : state == "offline" ? view.Can("enter") ? "旅馆已就绪" : "等待场地就绪"
                    : state == "ready" ? "场地已就绪"
                    : state == "running" ? string.Join(" · ", new[] { "练习中", PracticeEntry.ForStage(current.dutyId, current.damageMeter?.phase)?.Label ?? current.damageMeter?.phase, Time(current.elapsed) }.Where(s => !string.IsNullOrWhiteSpace(s)))
                    : state == "paused" ? "已暂停"
                    : "场地切换中…";

            LookState.Text = current == null || RoomDisplay.InRoom(current) ? ""
                : !view.Can("setPresentation") && ready && string.IsNullOrEmpty(current.outfitStatus) ? "当前插件版本未启用外观设置。"
                : string.Join(" · ", new[] { current.playerAlias, current.outfitStatus }.Where(s => !string.IsNullOrEmpty(s)));

            var receipt = view.Receipts?.LastOrDefault();
            if (receipt != null && noticeId != receipt.commandId + receipt.status)
            {
                noticeId = receipt.commandId + receipt.status;
                if (receipt.status == "failed" || receipt.status == "rejected" || receipt.status == "unknown")
                {
                    var tag = PracticeFault.Prefix(receipt.message);
                    var fault = receipt.status == "unknown" ? PracticeFault.Unconfirmed :
                        tag ?? (receipt.status == "rejected" ? PracticeFault.Rejected : PracticeFault.ForCommand(receipt.action));
                    if (current?.diagnostic?.code != fault.Code) RememberError(fault);
                    Notice.Text = receipt.status == "unknown" ? fault.Message : tag != null ? receipt.message : fault.WithDetail(receipt.message);
                }
                else Notice.Text = receipt.status == "completed"
                    ? (string.IsNullOrWhiteSpace(receipt.message) ? "已完成。" : receipt.message) : "处理中…";
            }
            else if (compatibilityOnly || state == "unavailable") Notice.Text = PracticeLoadDiagnostic.Explain(current.blockReason);
            else if (starting) Notice.Text = "已连接塔塔露帮手 " + current.pluginVersion;
            else if (current == null && practiceLoadFailure != null) Notice.Text = practiceLoadFailure;
            else if (view.State == "error") Notice.Text = view.Message;
            else if (receipt == null)
                Notice.Text = current == null
                    ? (connectedGamePid != 0 ? "已识别游戏进程，等待插件响应。" : "等待游戏与练习插件连接。")
                    : RoomDisplay.InRoom(current) ? RoomRoleSummary.Text : JobName(current.practiceJob?.effectiveJob ?? 0) + " · " + (IsRoomSeat(current.playerRoleOverride) ? Seats[current.playerRoleOverride] : "自动站位");

            if (page == 1)
            {
                RenderLastRun();
            }
        }

        private void RenderTacticalSwitchesAndOptions(ControlClientView view)
        {
            bool canOpts = view.Can("setPracticeOptions");
            var opts = current?.practiceOptions;

            bool roomAi = RoomDisplay.InRoom(current);
            StyleIconToggle(Autoplay, roomAi ? CanUseRoomAi(view) : view.Can("setPlayerAi"), current?.playerAiEnabled == true,
                "ic_ai.png", roomAi ? "我的 AI 托管" : "AI 托管");
            Autoplay.ToolTip = roomAi ? RoomAiHint.Text : "由 AI 接管主控角色走位与输出";
            bool casterMobile = current?.casterMobileCast != false;
            StyleIconToggle(CasterMobileCast, view.Can("setCasterMobileCast"), casterMobile, "ic_mobilecast.png", "移动施法");
            StyleIconToggle(God, view.Can("setInvincible"), current?.invincible == true, "ic_invincible.png", "无敌模式");
            StyleIconToggle(Teaching, view.Can("setTeaching"), current?.teachingEnabled == true, "ic_guide.png", "场地指引");
            var canBrief = view.Can("setBriefing");
            var briefEnabled = current?.briefingEnabled == true;
            StyleIconToggle(Briefing, canBrief, briefEnabled, "ic_guide.png", "机制简述");
            StyleIconToggle(RoomBriefing, canBrief, briefEnabled, "ic_guide.png", "个人机制简述");

            bool canSpeed = view.Can("setSpeed");
            SpeedSlider.IsEnabled = canSpeed;
            HudSpeedButton.IsEnabled = canSpeed;
            float liveSpeed = current?.speed > 0 ? current.speed : 1.0f;
            HudSpeedText.Text = liveSpeed.ToString("0.00", CultureInfo.InvariantCulture) + "x";
            HudSpeedButton.SetResourceReference(BorderBrushProperty, Math.Abs(liveSpeed - 1.0f) > 0.02f ? "Gold" : "Line");

            RenderLimitBreakControls(view);

            SafeModeCheck.IsEnabled = canOpts;
            OpenOnInnCheck.IsEnabled = canOpts;
            EventLoggingCheck.IsEnabled = canOpts;
            EdenFullCheck.IsEnabled = canOpts;

            if (seedSelection.Waiting)
            {
                var reply = view.Receipts?.LastOrDefault(r => r.commandId == seedSelection.Request);
                if (seedSelection.Observe(reply?.status, opts?.lastSeed ?? 0, view.StatusResponses) is int seed) SetFixedSeed(seed);
            }
            FlushRetrySeed(view);
            RenderSeed();

            AdvancedOptionsHint.Text = canOpts ? "修改后即时生效" : current != null ? "重载插件后可用" : "连接游戏后可用";

            syncingOptions = true;
            try
            {
                if (!SpeedSlider.IsMouseCaptureWithin)
                {
                    SpeedSlider.Value = Math.Max(0.20, Math.Min(3.00, Math.Round(liveSpeed * 20.0) / 20.0));
                    UpdateSpeedLabel(SpeedSlider.Value);
                }
                if (opts != null)
                {
                    SafeModeCheck.IsChecked = opts.safeMode;
                    OpenOnInnCheck.IsChecked = opts.openOnInn;
                    EventLoggingCheck.IsChecked = opts.eventLogging;
                    EdenFullCheck.IsChecked = opts.edenFullPractice;
                }
            }
            finally { syncingOptions = false; }
        }

        private void StyleIconToggle(Button button, bool canUse, bool active, string iconFile, string title)
        {
            if (button == null) return;
            button.IsEnabled = canUse;
            button.SetResourceReference(BackgroundProperty, active ? "AccentSoft" : "CardAlt");
            button.SetResourceReference(BorderBrushProperty, active ? "Accent" : "Line");
            string sig = iconFile + "|" + title + "|" + active;
            if (Equals(button.DataContext, sig)) return;
            button.DataContext = sig;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Image
            {
                Width = 19,
                Height = 19,
                Margin = new Thickness(0, 0, 9, 0),
                Opacity = active ? 1.0 : 0.82,
                VerticalAlignment = VerticalAlignment.Center,
                Source = new BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/UiIcons/" + iconFile))
            };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            grid.Children.Add(icon);

            var label = new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);

            var pill = new Border
            {
                Width = 34,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(2),
                VerticalAlignment = VerticalAlignment.Center
            };
            pill.SetResourceReference(Border.BackgroundProperty, active ? "Accent" : "SwitchOff");
            pill.Child = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                HorizontalAlignment = active ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = Brushes.White
            };
            Grid.SetColumn(pill, 2);
            grid.Children.Add(pill);

            button.Content = grid;
        }

        private void UpdateSpeedLabel(double val)
        {
            if (SpeedValueText == null) return;
            SpeedValueText.Text = val.ToString("0.00", CultureInfo.InvariantCulture) + "x";
            var presets = new[]
            {
                new KeyValuePair<Button, double>(SpeedPreset05, 0.5),
                new KeyValuePair<Button, double>(SpeedPreset075, 0.75),
                new KeyValuePair<Button, double>(SpeedPreset10, 1.0),
                new KeyValuePair<Button, double>(SpeedPreset15, 1.5),
                new KeyValuePair<Button, double>(SpeedPreset20, 2.0)
            };
            foreach (var p in presets)
            {
                if (p.Key == null) continue;
                bool match = Math.Abs(val - p.Value) < 0.015;
                p.Key.SetResourceReference(BackgroundProperty, match ? "AccentSoft" : "CardAlt");
                p.Key.SetResourceReference(BorderBrushProperty, match ? "Accent" : "Line");
                p.Key.SetResourceReference(ForegroundProperty, match ? "Gold" : "Ink");
            }
        }

        private void SubmitSpeed(double speed)
        {
            if (!client.View.Can("setSpeed")) return;
            float clamped = (float)Math.Max(0.2, Math.Min(3.0, Math.Round(speed * 20.0) / 20.0));
            client.Submit(new ControlCommand { action = "setSpeed", speed = clamped });
            Refresh();
        }

        private void SpeedPresetClicked(object sender, RoutedEventArgs e)
        {
            if (!double.TryParse((string)((Button)sender).Tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var val)) return;
            syncingOptions = true;
            try { SpeedSlider.Value = val; UpdateSpeedLabel(val); }
            finally { syncingOptions = false; }
            SubmitSpeed(val);
        }

        private void ResetSpeedClicked(object sender, RoutedEventArgs e)
        {
            syncingOptions = true;
            try { SpeedSlider.Value = 1.0; UpdateSpeedLabel(1.0); }
            finally { syncingOptions = false; }
            SubmitSpeed(1.0);
        }

        private void SpeedSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!initialized) return;
            UpdateSpeedLabel(e.NewValue);
        }

        private void SpeedSliderCommitted(object sender, EventArgs e)
        {
            if (!initialized || syncingOptions) return;
            SubmitSpeed(SpeedSlider.Value);
        }

        private void RenderLimitBreakControls(ControlClientView view)
        {
            if (LbSet0Btn == null) return;
            var lb = current?.limitBreak;
            bool canLb = view.Can("setLimitBreak") && lb?.canAdjust != false;
            LbSet0Btn.IsEnabled = LbSet1Btn.IsEnabled = LbSet2Btn.IsEnabled = LbSet3Btn.IsEnabled = canLb;
            LbLockBtn.IsEnabled = LbNoBotBtn.IsEnabled = canLb;
            int filled = lb?.filledBars ?? 0;
            int maxBars = Math.Max(1, lb?.barCount ?? 3);
            bool locked = lb?.locked == true;
            bool reserved = lb?.reserveForPlayer == true;
            var tags = new List<string> { $"{filled}/{maxBars} 格" };
            if (locked) tags.Add("已锁");
            if (reserved) tags.Add("禁AI");
            LbValueText.Text = string.Join(" · ", tags);

            var pills = new[] { LbSet0Btn, LbSet1Btn, LbSet2Btn, LbSet3Btn };
            for (int i = 0; i < pills.Length; i++)
            {
                bool selected = lb != null && filled == i && (i == 0 ? lb.currentUnits == 0 : lb.currentUnits >= i * Math.Max(1, lb.barUnits));
                pills[i].SetResourceReference(BackgroundProperty, selected ? "AccentSoft" : "CardAlt");
                pills[i].SetResourceReference(BorderBrushProperty, selected ? "Accent" : "Line");
            }
            LbLockBtn.SetResourceReference(BackgroundProperty, locked ? "AccentSoft" : "CardAlt");
            LbLockBtn.SetResourceReference(BorderBrushProperty, locked ? "Gold" : "Line");
            LbNoBotBtn.SetResourceReference(BackgroundProperty, reserved ? "AccentSoft" : "CardAlt");
            LbNoBotBtn.SetResourceReference(BorderBrushProperty, reserved ? "Gold" : "Line");
        }

        private void SubmitLimitBreak(LimitBreakControlOptions options)
        {
            if (!client.View.Can("setLimitBreak"))
            {
                Notice.Text = "进入练习场地后可手动调整极限技（联机仅房主可调）。";
                return;
            }
            if (client.Submit(new ControlCommand { action = "setLimitBreak", limitBreakControl = options }) == null)
                Notice.Text = "极限技命令未就绪，请稍后重试。";
            Refresh();
        }

        private void LimitBreakPresetClicked(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            if (sender is Button btn && float.TryParse(btn.Tag as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var bars))
                SubmitLimitBreak(new LimitBreakControlOptions { bars = bars });
        }

        private void LimitBreakLockClicked(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            SubmitLimitBreak(new LimitBreakControlOptions { locked = current?.limitBreak?.locked != true });
        }

        private void LimitBreakReserveClicked(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            SubmitLimitBreak(new LimitBreakControlOptions { reserveForPlayer = current?.limitBreak?.reserveForPlayer != true });
        }

        private PracticeOptionsSnapshot BuildDraftPracticeOptions()
        {
            var baseOpts = current?.practiceOptions?.Copy() ?? new PracticeOptionsSnapshot { slidecastWindow = 0.5f, tankMitigation = true };
            baseOpts.safeMode = SafeModeCheck.IsChecked == true;
            baseOpts.openOnInn = OpenOnInnCheck.IsChecked == true;
            baseOpts.eventLogging = EventLoggingCheck.IsChecked == true;
            baseOpts.edenFullPractice = EdenFullCheck.IsChecked == true;
            return baseOpts;
        }

        private void SubmitPracticeOptions(PracticeOptionsSnapshot draft)
        {
            if (!client.View.Can("setPracticeOptions"))
            {
                Notice.Text = "请先连接并重载最新版练习插件。";
                return;
            }
            if (client.Submit(new ControlCommand { action = "setPracticeOptions", practiceOptions = draft }) == null)
                Notice.Text = "参数提交未就绪，请稍后重试。";
            Refresh();
        }

        private void PracticeOptionClicked(object sender, RoutedEventArgs e)
        {
            if (!initialized || syncingOptions) return;
            SubmitPracticeOptions(BuildDraftPracticeOptions());
        }

        private void RenderCombatStatsPanel()
        {
            var c = current?.combat;
            var playerActor = RoomDisplay.SelfActor(current);
            if (current == null || c == null || (c.level <= 0 && c.mainStat <= 0))
            {
                ProfileScopeText.Text = current?.dutyId == "fru" ? "Lv.100 · i735 满嵌食物同步"
                    : current?.dutyId == "uwu" ? "Lv.70 · i375 满嵌食物同步"
                    : "进场后显示副本同步属性";
                StatLevelWd.Text = current?.practiceJob?.effectiveLevel > 0 ? "Lv." + current.practiceJob.effectiveLevel : "—";
                StatMain.Text = "—";
                StatHp.Text = playerActor?.maxHp > 0 ? playerActor.maxHp.ToString("N0") : "—";
                StatCrit.Text = "—";
                StatDh.Text = "—";
                StatDet.Text = "—";
                StatSpeed.Text = "—";
                StatTenacity.Text = "—";
                return;
            }
            ProfileScopeText.Text = string.IsNullOrWhiteSpace(c.profileScope) ? "副本同步属性" : c.profileScope;
            StatLevelWd.Text = $"Lv{c.level}·WD{c.weaponDamage}";
            StatMain.Text = c.mainStat > 0 ? c.mainStat.ToString("N0") : "—";
            StatHp.Text = playerActor?.maxHp > 0 ? playerActor.maxHp.ToString("N0") : "已同步";
            StatCrit.Text = c.criticalHit > 0 ? c.criticalHit.ToString("N0") : "—";
            StatDh.Text = c.directHit > 0 ? c.directHit.ToString("N0") : "—";
            StatDet.Text = c.determination > 0 ? c.determination.ToString("N0") : "—";
            StatSpeed.Text = $"{c.skillSpeed}/{c.spellSpeed}";
            StatTenacity.Text = c.tenacity > 0 ? c.tenacity.ToString("N0") : "—";
        }

        private void Command(object sender, RoutedEventArgs e)
        {
            var action = (string)((Button)sender).Tag;
            var command = new ControlCommand { action = action, dutyId = Id(Duty) ?? "", phaseId = Id(Phase) ?? "" };
            if (action == "start" || action == "jump")
            {
                if (FixedSeedCheck.IsChecked == true && command.phaseId.EndsWith(".ResumePractice", StringComparison.Ordinal))
                    command.phaseId = ResolveResumeConcretePhaseId(command.dutyId, command.phaseId);
                if (!EntryAvailable(command.dutyId, command.phaseId)) { UpdatePhases(); return; }
                command.strategy = current?.duties?.FirstOrDefault(d => d.id == command.dutyId)?.phases?.FirstOrDefault(p => p.id == command.phaseId)?.strategy;
            }
            if (action == "setTeaching") command.enabled = current?.teachingEnabled != true;
            if (action == "setBriefing") command.enabled = current?.briefingEnabled != true;
            if (action == "start" || action == "jump" || action == "restart")
            {
                if (FixedSeedCheck.IsChecked != true) command.seed = NextFreshSeed();
                else if (int.TryParse(SeedInput.Text.Trim(), out var seed) && seed > 0)
                {
                    command.seed = seed;
                    SetFixedSeed(seed);
                }
                else { Notice.Text = "请输入大于 0 的正整数种子。"; return; }
            }
            if (action == "setPracticeJob")
            {
                var j = Id(Job)?.Split('/');
                if (j == null) return;
                command.playerJob = int.Parse(j[0]);
                command.playerLevel = int.Parse(j[1]);
                if (current?.state == "offline") command.action = "equipPracticeGearset";
            }
            if (action == "setPlayerRole") command.role = int.Parse(Id(Role));
            if (action == "setPresentation") { command.playerAlias = Alias.Text; command.enabled = Outfit.IsChecked == true; Save(); }
            if (action == "setInvincible") command.enabled = current?.invincible != true;
            if (action == "setPlayerAi")
            {
                if (TrySubmitPlayerAi(false)) Refresh();
                return;
            }
            if (action == "setCasterMobileCast") command.enabled = current?.casterMobileCast == false;
            if (!PrepareDragonsongTargets(command)) return;
            if (client.Submit(command) == null) Notice.Text = "状态变化中，请稍后重试。";
            Refresh();
        }

        private bool updatingRoomScenario;
        private void RoomScenarioChanged(object sender, SelectionChangedEventArgs e)
        {
            var id = Id(RoomScenario);
            if (updatingRoomScenario || !RoomScenario.IsEnabled || current?.room?.host != true || string.IsNullOrEmpty(id) ||
                id == current.room.selectedScenario || !(current.capabilities ?? new string[0]).Contains("command.roomSelect")) return;
            if (client.Submit(new ControlCommand { action = "roomSelect", roomOptions = new RoomOptions { scenario = id } }) == null)
                Notice.Text = "房间状态变化中，请稍后重试。";
            Refresh();
        }

        private static bool UsesRoomAlias(string action) => action == "createRoom" || action == "joinRoom" || action == "roomAlias";
        private bool SupportsRoomAlias => current?.capabilities?.Contains(ControlContract.RoomAliasFeature) == true;
        private static bool OpenLobby(RoomSnapshot room) => room?.state == "lobby" && !room.lobbyLocked;
        private static bool IsRoomSeat(int seat) => seat >= 0 && seat < Seats.Length;
        private static bool RoomBattle(RuntimeSnapshot snapshot) => snapshot?.room?.state == "running" &&
            (snapshot.state == "running" || snapshot.state == "paused");

        private static bool CanUseRoomAi(ControlClientView view)
        {
            var snapshot = view.Snapshot;
            var room = snapshot?.room;
            if (!view.Can("setPlayerAi") || room == null || snapshot.playerAiStatus == "同步中") return false;
            if (OpenLobby(room)) return !string.IsNullOrEmpty(room.selectedScenario) &&
                snapshot.capabilities.Contains(ControlContract.RoomSelectionFeature);
            // The lobby stays locked throughout combat. Only the personal command can be available.
            if (!RoomBattle(snapshot) || !IsRoomSeat(room.mySeat)) return false;
            var self = RoomDisplay.Member(room, room.mySeat);
            return room.roster == null || room.roster.Length == 0 || (self?.self == true && !self.disconnected);
        }

        private bool TrySubmitPlayerAi(bool roomOnly)
        {
            var view = client.View;
            var latest = view.Snapshot;
            var inRoom = RoomDisplay.InRoom(latest);
            // Bind the click to the displayed state. Never invert a newer confirmation or cross into local play.
            if (current == null || latest == null || latest.runtimeId != current.runtimeId || latest.generation != current.generation ||
                latest.state != current.state || latest.playerAiEnabled != current.playerAiEnabled ||
                latest.room?.state != current.room?.state || latest.room?.mySeat != current.room?.mySeat ||
                latest.room?.host != current.room?.host || latest.room?.selectedScenario != current.room?.selectedScenario ||
                (inRoom ? latest.runtimeId != roomRuntime || !CanUseRoomAi(view) : roomOnly || !view.Can("setPlayerAi")))
            {
                Notice.Text = "托管状态已变化，请确认后再切换。";
                return false;
            }
            if (client.Submit(new ControlCommand { action = "setPlayerAi", enabled = !latest.playerAiEnabled }) != null) return true;
            Notice.Text = "状态变化中，请稍后重试。";
            return false;
        }

        private void RenderRoomCombat(ControlClientView view, bool sync)
        {
            var room = current?.room;
            bool battle = room?.state == "running";
            bool mechanics = room?.selectedScenario == "dragonsong.full";
            bool enabled = CanUseRoomAi(view);
            RoomAiActions.Visibility = battle || (room?.state == "lobby" && sync && !string.IsNullOrEmpty(room.selectedScenario))
                ? Visibility.Visible : Visibility.Collapsed;
            RoomAutoplay.IsEnabled = enabled;
            RoomAutoplay.Content = !RoomDisplay.InRoom(current) ? "" : battle && enabled
                ? current.playerAiEnabled ? "恢复手动" : "AI 接管"
                : "我的 AI 托管 · " + current.playerAiStatus;
            RoomAiHint.Text = current?.playerAiStatus == "同步中" ? "正在同步本人的托管状态…"
                : battle && !enabled ? "当前暂不能切换个人托管"
                : room?.state == "lobby" && room.lobbyLocked ? "正在确认开战，暂不能调整"
                : (mechanics ? "纯机制练习仅托管本人走位" : "仅托管本人的走位和输出") +
                    (battle ? (current.playerAiEnabled ? " · 当前 AI 接管" : " · 当前手动") : "");

            var meter = RoomBattle(current) ? current.damageMeter : null;
            var rows = meter?.rows?.Where(r => r != null && r.role >= 0 && r.role <= Seats.Length).OrderBy(r => r.role).ToArray();
            if (rows == null || rows.Length == 0)
            {
                RoomMeter.Visibility = Visibility.Collapsed;
                RoomMeter.Header = RoomMeterRows.Text = "";
                return;
            }
            string Dps(long damage) => meter.seconds > 0 ? (damage / (double)meter.seconds).ToString("N0") + "/s" : "—";
            var total = rows.Sum(r => r.damage);
            RoomMeter.Header = $"全队伤害 · {Time(meter.seconds)} · {total:N0} · {Dps(total)}";
            RoomMeterRows.Text = string.Join(Environment.NewLine, rows.Select(row =>
            {
                string label = "LB";
                if (IsRoomSeat(row.role))
                {
                    var alias = RoomDisplay.Alias(RoomDisplay.Member(room, row.role), "");
                    label = (Seats[row.role] + "  " + alias).TrimEnd() + (row.role == room.mySeat ? "（本人）" : "") + " · " + JobName(row.job);
                }
                return $"{label} · {row.damage:N0} · {Dps(row.damage)}";
            }));
            RoomMeter.Visibility = Visibility.Visible;
        }

        private static string RoomMemberLine(RoomMemberSnapshot member)
        {
            var seat = IsRoomSeat(member.seat) ? Seats[member.seat] : "未就座";
            var tags = member.host ? (member.self ? "（房主、本人）" : "（房主）") : member.self ? "（本人）" : "";
            var job = JobName(member.job);
            if (string.IsNullOrEmpty(job) || job == "队员") job = "职业待确认";
            return $"{seat}  {RoomDisplay.Alias(member)}{tags} · {job} · " + (member.ai ? "AI 托管" : "手控")
                + (member.disconnected ? " · 已断开" : "");
        }

        private void RenderRoomMembers(RoomSnapshot room)
        {
            var members = (room?.roster ?? new RoomMemberSnapshot[0]).Where(m => m != null)
                .OrderBy(m => IsRoomSeat(m.seat) ? m.seat : Seats.Length).ToArray();
            var self = members.FirstOrDefault(m => m.self);
            RoomAliasCurrent.Text = self == null ? "" : "当前 · " + RoomDisplay.Alias(self);
            var online = room?.state == "disconnected" || room?.state == "reconnecting" ? "在线人数未知"
                : $"在线 {members.Count(m => !m.disconnected)} 人";
            RoomMemberSummary.Text = members.Length > 0 ? $"{online}  ·  已就座 {members.Count(m => IsRoomSeat(m.seat))}/{Seats.Length}"
                : room?.members?.Length > 0 ? "请更新插件以查看房间成员详情。" : "";
            RoomMemberSummary.Visibility = RoomMemberSummary.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            RoomMembers.Text = string.Join(Environment.NewLine, members.Select(RoomMemberLine));
            RoomMembers.Visibility = members.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private int roomSeatOrigin = -1;
        private bool updatingRoomSeat, roomSeatInvalid;
        private static bool SeatAvailable(RoomSnapshot room, int role) => role == -1 ? IsRoomSeat(room.mySeat) :
            IsRoomSeat(role) && role != room.mySeat && room.availableSeats?.Contains(role) == true;

        private void RoomSeatChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updatingRoomSeat || TakeSeat == null) return;
            if (Id(RoomSeat) != null) roomSeatInvalid = false;
            UpdateSeatButton();
        }

        private void UpdateSeatButton()
        {
            var choice = Id(RoomSeat);
            TakeSeat.IsEnabled = RoomSeat.IsEnabled && choice != null;
            TakeSeat.Content = choice == "-1" ? "释放位置" : "锁定位置";
            RoomSeatHint.Text = roomSeatInvalid ? "席位已变化，请重新选择。" :
                IsRoomSeat(roomSeatOrigin) ? "当前 · " + Seats[roomSeatOrigin] : RoomSeat.Items.Count == 0 && current?.room?.state == "lobby" ? "暂无空位" : "未就座";
        }

        private void RenderRoomSeats(ControlClientView view, bool runtimeChanged)
        {
            var room = view.Snapshot?.room;
            var lobby = room?.state == "lobby";
            var origin = room?.mySeat ?? -1;
            var selected = Id(RoomSeat);
            if (!lobby || runtimeChanged || view.State != "connected")
            {
                selected = null;
                roomSeatInvalid = false;
            }
            else if (int.TryParse(selected, out var role) && (origin != roomSeatOrigin || !SeatAvailable(room, role)))
            {
                // A confirmed claim or release also removes its option from the list.
                roomSeatInvalid = role != origin;
                selected = null;
            }
            var choices = (lobby ? room.availableSeats ?? new int[0] : new int[0]).Where(i => IsRoomSeat(i) && i != origin)
                .Select(i => new Option(i.ToString(CultureInfo.InvariantCulture), Seats[i])).ToList();
            if (lobby && IsRoomSeat(origin)) choices.Add(new Option("-1", "释放 " + Seats[origin]));
            updatingRoomSeat = true;
            try
            {
                // Unlike the general option picker, never default to another seat or to release.
                if (origin != roomSeatOrigin || !RoomSeat.Items.OfType<Option>().Select(o => o.Id).SequenceEqual(choices.Select(o => o.Id)))
                    RoomSeat.ItemsSource = choices;
                roomSeatOrigin = origin;
                RoomSeat.SelectedItem = RoomSeat.Items.OfType<Option>().FirstOrDefault(o => o.Id == selected);
                RoomSeat.IsEnabled = OpenLobby(room) && view.Can("roomSeat") && choices.Count > 0;
            }
            finally { updatingRoomSeat = false; }
            UpdateSeatButton();
        }

        private string roomRuntime;
        private bool wasInRoom;
        private void RenderRoom(ControlClientView view)
        {
            EnsureRunHistoryLoaded();
            var latestRoomRun = lastRun ?? runHistory.FirstOrDefault()?.ToSnapshot();
            RoomLastRun.Text = latestRoomRun == null ? "暂无战绩历史" : "最近 · " + string.Join(" · ",
                new[] { latestRoomRun.duty, latestRoomRun.phase, latestRoomRun.summary }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var room = current?.room;
            var runtime = room == null ? null : current.runtimeId;
            var runtimeChanged = runtime != roomRuntime;
            if (runtimeChanged)
            {
                roomRuntime = runtime;
                RoomAddress.Text = room?.address ?? "";
                RoomPort.Text = room?.port.ToString(CultureInfo.InvariantCulture) ?? "";
                RoomAdvanced.IsExpanded = false;
                RoomNetwork.SelectedIndex = 0;
                RoomIPv6Address.ItemsSource = null;
                RoomWanAddress.Clear();
                RoomWanPort.Clear();
                PeerInvite.Clear();
            }
            var idle = room?.state == "idle";
            RoomSetup.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            RenderRoomNetwork(room, idle);
            var stage = current?.capabilities?.Contains(ControlContract.CountingDown) == true ? "倒计时中" :
                current?.capabilities?.Contains(ControlContract.WaitingForPull) == true ? "等待开场" : "练习中";
            RoomStatus.Text = room == null ? "等待游戏连接" : idle ? "联机房间" :
                room.state == "creating" ? "正在创建房间…" : room.state == "joining" ? "正在加入房间…" :
                room.state == "reconnecting" ? "正在重连…" : room.state == "disconnected" ? "房间已断开" :
                (room.host ? "我的房间 · 房主" : "已加入房间") + (room.state == "running" ? " · " + stage : "")
                + (string.IsNullOrEmpty(room.selectedDuty) ? "" : "　" + room.selectedDuty)
                + (string.IsNullOrEmpty(room.roomPhase) ? "" : "　" + room.roomPhase);
            RoomDetail.Text = room == null ? (current == null ? "请先连接游戏客户端。" : "请重载最新版练习插件。") :
                !string.IsNullOrEmpty(room.detail) ? room.detail : idle && !(current.capabilities ?? new string[0]).Contains("command.createRoom") ? "进入旅馆房间后可创建或加入房间。" : "";
            RoomStartFailure.Text = room?.state == "lobby" ? room.startFailure ?? "" : "";
            RoomStartFailure.Visibility = RoomStartFailure.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            RoomDetail.Visibility = RoomDetail.Text.Length == 0 || RoomDetail.Text == RoomStartFailure.Text ? Visibility.Collapsed : Visibility.Visible;
            bool inRoom = room != null && !idle;
            LocalAppearance.Visibility = LocalRoleControls.Visibility = inRoom ? Visibility.Collapsed : Visibility.Visible;
            RoomRoleSummary.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            RoomRoleSummary.Text = inRoom ? JobName(RoomDisplay.Job(current)) + " · " + SeatLabel(current) : "";
            if (wasInRoom && (!inRoom || runtimeChanged)) RoomAliasBox.Clear();
            wasInRoom = inRoom;
            bool supported = SupportsRoomAlias;
            CreateRoom.IsEnabled = supported && view.Can("createRoom") && SupportsRoomRelay;
            RoomCreateHint.Text = !SupportsRoomRelay && view.Can("createRoom") ? UpdateRoomsHint :
                "创建后，把 6 位邀请码发给队友。副本和阶段由房主选择。";
            CreateDirectRoom.IsEnabled = supported && view.Can("createRoom") && (MappingMode != "ipv6" || RoomIPv6Address.SelectedItem != null);
            JoinRoom.IsEnabled = supported && view.Can("joinRoom");
            ApplyRoomAlias.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            ApplyRoomAlias.IsEnabled = supported && OpenLobby(room) && view.Can("roomAlias");
            RoomAliasBox.IsEnabled = !inRoom || ApplyRoomAlias.IsEnabled;
            RenderRoomMembers(inRoom ? room : null);
            RoomAliasHint.Text = !supported && (view.Can("createRoom") || view.Can("joinRoom") || inRoom)
                ? "当前插件不支持匿名联机，请更新并重载插件后再创建或加入房间。"
                : inRoom ? "队友会看到此角色名。开战前可修改，留空改为随机名。"
                : "创建或加入时使用此名，留空随机生成。队友可见，请勿填写真实游戏 ID。";
            var invite = room?.invite ?? "";
            if (FullInvite.Text != invite) FullInvite.Text = invite;
            RoomInviteHint.Text = invite.Length == 6 ? "请把这 6 位邀请码私发给可信队友，重建房间后请使用新码。" :
                "邀请码包含房主的网络地址和端口，房间直连未加密。请只私发给可信队友。";
            HostInvitation.Visibility = invite.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoom.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoom.Content = room?.state == "joining" || room?.state == "creating" ? "取消" : room?.host == true ? "解散房间" : "离开房间";
            RoomPartyActions.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            RoomHostActions.Visibility = inRoom && room.host ? Visibility.Visible : Visibility.Collapsed;
            RoomStart.IsEnabled = OpenLobby(room) && view.Can("roomStart"); RoomStop.IsEnabled = view.Can("roomStop");
            RenderRoomSeats(view, runtimeChanged);
            bool sync = (current?.capabilities ?? new string[0]).Contains(ControlContract.RoomSelectionFeature);
            updatingRoomScenario = true;
            try
            {
                Options(RoomScenario, (room?.scenarios ?? new string[0]).Select((id, i) => new Option(id, room.scenarioTitles?.ElementAtOrDefault(i) ?? id)));
                if (sync && room?.host == true && !view.CommandPending && Id(RoomScenario) != room.selectedScenario)
                    RoomScenario.SelectedItem = RoomScenario.Items.OfType<Option>().FirstOrDefault(o => o.Id == room.selectedScenario);
            }
            finally { updatingRoomScenario = false; }
            RoomScenario.IsEnabled = OpenLobby(room) && view.Can(sync ? "roomSelect" : "roomStart");
            UpdateRoomTargetEditor(room);
            RoomSelectionHint.Text = !sync || idle ? "" : room?.host == true ? "选择副本或阶段后自动同步给全队" : "副本和阶段跟随房主";
            RenderRoomCombat(view, sync);
            bool isFruRoom = sync ? room?.selectedScenario?.StartsWith("fru.", StringComparison.Ordinal) == true :
                Id(RoomScenario)?.StartsWith("fru.", StringComparison.Ordinal) == true || room?.selectedDuty?.Contains("伊甸") == true;
            if (isFruRoom)
            {
                Options(RoomJob, new[] { new Option("0", "当前 100 级职业") });
                RoomJobLabel.Text = "绝伊甸使用当前装备的 100 级职业（空位自动补 AI）";
            }
            else
            {
                Options(RoomJob, new[] { new Option("0", "当前职业") }.Concat((current?.practiceJob?.supportedJobs ?? new PracticeJobOption[0])
                    .Where(j => j.level == 90 && j.jobId > 0).Select(j => new Option(j.jobId.ToString(), j.name))));
                RoomJobLabel.Text = (room?.selectedJob > 0 ? "已选：" + JobName(room.selectedJob) : "当前职业") + "（空位自动补 AI）";
            }
            ApplyRoomJob.IsEnabled = OpenLobby(room) && view.Can("roomJob");
            LeaveRoom.IsEnabled = view.Can("leaveRoom");
        }

        private void RoomCommand(object sender, RoutedEventArgs e)
        {
            if (TrySubmitRoomCommand((string)((Button)sender).Tag)) Refresh();
        }

        private bool TrySubmitRoomCommand(string action)
        {
            bool direct = action == "createDirectRoom";
            if (direct) action = "createRoom";
            var command = new ControlCommand { action = action };
            if (UsesRoomAlias(action))
            {
                if (!SupportsRoomAlias) { Notice.Text = "请先更新并重载支持联机角色名的插件。"; return false; }
                command.playerAlias = RoomAliasBox.Text.Trim();
            }
            if (direct)
            {
                if (!RoomAdvanced.IsExpanded || !TryReadHostOptions(out command.roomOptions)) return false;
            }
            else if (action == "createRoom")
            {
                if (!SupportsRoomRelay) { Notice.Text = UpdateRoomsHint; return false; }
                command.roomOptions = new RoomOptions { address = RoomOptions.BuiltInRelay };
            }
            if (action == "setPlayerAi") return TrySubmitPlayerAi(true);
            if (action == "roomJob" && int.TryParse(Id(RoomJob), out var job)) command.playerJob = job;
            if (action == "roomSeat")
            {
                var view = client.View;
                var room = view.Snapshot?.room;
                if (!OpenLobby(room) || view.Snapshot.runtimeId != roomRuntime || !view.Can("roomSeat") ||
                    !int.TryParse(Id(RoomSeat), out var role) || room.mySeat != roomSeatOrigin || !SeatAvailable(room, role))
                {
                    RenderRoomSeats(view, view.Snapshot?.runtimeId != roomRuntime);
                    return false;
                }
                command.role = role;
            }
            if (action == "roomStart") command.roomOptions = new RoomOptions { scenario = Id(RoomScenario) };
            if (action == "joinRoom")
            {
                var invite = PeerInvite.Text.Trim();
                if (invite.Length == 6 && !SupportsRoomRelay) { Notice.Text = UpdateRoomsHint; return false; }
                if (invite.Length != 6 && !invite.StartsWith("MQ1-", StringComparison.OrdinalIgnoreCase) &&
                    !invite.StartsWith("MQ6-", StringComparison.OrdinalIgnoreCase))
                {
                    Notice.Text = "请输入房主发来的 6 位邀请码或完整直连邀请码。";
                    return false;
                }
                if (invite.StartsWith("MQ6-", StringComparison.OrdinalIgnoreCase) && !SupportsRoomIPv6)
                {
                    Notice.Text = "这是 IPv6 邀请码，请先更新并重载支持 IPv6 直连的练习插件。";
                    return false;
                }
                command.roomOptions = new RoomOptions { invite = invite };
            }
            if (!PrepareDragonsongTargets(command)) return false;
            if (client.Submit(command) != null) return true;
            Notice.Text = "房间状态变化中，请稍后重试。";
            return false;
        }

        private void CopyRoomInvite(object sender, RoutedEventArgs e)
        {
            var invite = client.View.Snapshot?.room?.invite;
            if (string.IsNullOrEmpty(invite)) return;
            try { Clipboard.SetText(invite); Notice.Text = "已复制房间邀请码。"; }
            catch (System.Runtime.InteropServices.ExternalException) { FullInvite.Focus(); FullInvite.SelectAll(); Notice.Text = "请按 Ctrl+C 复制邀请码。"; }
        }

        private static string SeatLabel(RuntimeSnapshot snapshot)
        {
            var seat = RoomDisplay.Seat(snapshot);
            return IsRoomSeat(seat) ? Seats[seat] : RoomDisplay.InRoom(snapshot) ? "未就座" : "自动";
        }

        private void UpdateHud(bool waitingForPull, bool countingDown)
        {
            if (HudBadge == null || RailSummary == null) return;
            if (current == null)
            {
                HudBadge.Text = connectedGamePid != 0 ? "等待插件就绪" : "等待连接";
                HudLbBorder.Visibility = Visibility.Collapsed;
                RailJobIcon.Visibility = Visibility.Collapsed;
                RailSummary.Text = "未连接游戏";
                RailSubSummary.Text = "进入旅馆后自动连接";
                return;
            }

            if (current.state == "offline" && !current.loggedIn)
            {
                HudBadge.Text = "等待角色登录";
                HudLbBorder.Visibility = Visibility.Collapsed;
                RailJobIcon.Visibility = Visibility.Collapsed;
                RailSummary.Text = "角色未登录";
                RailSubSummary.Text = "登录后进入旅馆房间";
                return;
            }

            int effJob = RoomDisplay.Job(current);
            if (effJob >= 19 && effJob <= 42)
            {
                RailJobIcon.Visibility = Visibility.Visible;
                RailJobIcon.Source = new BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/JobIcons/" + effJob + ".png"));
            }
            else RailJobIcon.Visibility = Visibility.Collapsed;

            var job = JobName(effJob);
            var level = current.practiceJob?.effectiveLevel > 0 ? "Lv." + current.practiceJob.effectiveLevel : "";
            var seat = SeatLabel(current);
            var playerActor = RoomDisplay.SelfActor(current);
            var modeLabel = RoomDisplay.InRoom(current) && current.playerAiStatus == "同步中" ? "同步中" : current.playerAiEnabled ? "AI托管" : "手动";
            var idleLabel = current.capabilities?.Contains("command.enter") == true ? "旅馆就绪" : "暂不可入场";
            RailSummary.Text = job + " · " + seat + " · " + modeLabel;
            RailSubSummary.Text = playerActor?.maxHp > 0
                ? (string.IsNullOrEmpty(level) ? "" : level + " · ") + $"HP {playerActor.hp:N0}"
                : (string.IsNullOrEmpty(level) ? "" : level + " · ") + (current.state == "offline" ? idleLabel : "练习场地");

            var dutyObj = current.duties?.FirstOrDefault(d => d.id == current.dutyId);
            var dutyTitle = dutyObj != null ? CleanDutyLabel(dutyObj) : RoomBattle(current) ? current.room.selectedDuty : null;
            if (current.state == "offline")
                HudBadge.Text = idleLabel;
            else if (countingDown || waitingForPull)
                HudBadge.Text = (string.IsNullOrEmpty(dutyTitle) ? "" : dutyTitle + " · ") + (countingDown ? "倒计时中" : "等待开场");
            else if (string.IsNullOrEmpty(dutyTitle))
                HudBadge.Text = "等待场地就绪";
            else if (current.state == "ready")
                HudBadge.Text = dutyTitle + " · 准备就绪";
            else if (current.state == "running" || current.state == "paused")
            {
                var phaseLabel = !string.IsNullOrWhiteSpace(current.damageMeter?.phase) ? current.damageMeter.phase : "进行中";
                var dpsText = "";
                if (current.damageMeter?.seconds > 0 && current.damageMeter.rows?.Length > 0)
                    dpsText = " · " + (current.damageMeter.rows.Sum(r => r?.damage ?? 0L) / (double)current.damageMeter.seconds).ToString("N0") + "/s";
                HudBadge.Text = dutyTitle + " · " + phaseLabel + " · " + Time(current.elapsed) + dpsText + (current.dutyComplete ? " · 过本" : "");
            }
            else
                HudBadge.Text = dutyTitle + " · 切换中";

            if (current.limitBreak != null && (current.state == "running" || current.state == "ready" || current.state == "paused"))
            {
                HudLbBorder.Visibility = Visibility.Visible;
                int units = Math.Max(0, current.limitBreak.currentUnits);
                int barUnit = Math.Max(1, current.limitBreak.barUnits);
                string lockTag = current.limitBreak.locked == true ? " 🔒" : "";
                HudLb.Text = $"LB {current.limitBreak.filledBars}/{current.limitBreak.barCount}{lockTag}";
                LbBar1.Maximum = LbBar2.Maximum = LbBar3.Maximum = barUnit;
                LbBar1.Value = Math.Min(barUnit, units);
                LbBar2.Value = Math.Min(barUnit, Math.Max(0, units - barUnit));
                LbBar3.Value = Math.Min(barUnit, Math.Max(0, units - barUnit * 2));
                LbBar3.Opacity = current.limitBreak.barCount >= 3 ? 1.0 : 0.35;
            }
            else HudLbBorder.Visibility = Visibility.Collapsed;
        }

        private static string Time(float t) => TimeSpan.FromSeconds(Math.Max(0, t)).ToString(@"mm\:ss", CultureInfo.InvariantCulture);

        private void ActChanged(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            requestRaidboss = SpeakLive.IsChecked == true;
            Save();
            if (ReferenceEquals(sender, ActMeter) && ActMeter.IsChecked == true)
                overlays.TriggerPreview(TimeSpan.FromSeconds(25));
            ObserveAct(client.View.State == "connected" ? client.View.Snapshot : null);
        }

        private void ObserveAct(RuntimeSnapshot snapshot)
        {
            EnsureRunHistoryLoaded();
            var fallbackRun = lastRun ?? runHistory.FirstOrDefault()?.ToSnapshot();
            overlays.Observe(snapshot, VoiceEndpoint, snapshot != null && ActTimeline.IsChecked == true,
                ActMeter.IsChecked == true, snapshot != null && requestRaidboss, settings.actStyle, settings.actPageId, fallbackRun);
            VoiceMode.Text = !requestRaidboss ? "" : snapshot?.state == "paused" ? "练习已暂停" :
                snapshot?.state != "running" ? "等待练习开始" : snapshot.raidboss != null ? "本轮事件由 ACT 的 raidboss 处理" :
                snapshot.capabilities?.Contains(ControlContract.RaidbossFeature) == true ? "正在连接本轮战斗事件" : "请重载新版练习插件";
        }

        private async void ReloadCactbot(object sender, RoutedEventArgs e)
        {
            if (!ReloadCactbotButton.IsEnabled) return;
            ReloadCactbotStatus.Visibility = Visibility.Visible;
            var endpoint = VoiceEndpoint;
            if (!OverlayConnection.TryEndpoint(endpoint, out _))
            {
                ReloadCactbotStatus.Text = "请填写本机 ACT 的 WebSocket 地址，例如 " + OverlayConnection.DefaultAddress;
                return;
            }
            ReloadCactbotButton.IsEnabled = false;
            ReloadCactbotStatus.Text = "正在请求重载…";
            try
            {
                var result = await overlays.ReloadRaidbossAsync(endpoint);
                ReloadCactbotStatus.Text = string.IsNullOrWhiteSpace(result) ? "未收到重载结果，请检查 ACT 中的 raidboss。" : result;
            }
            catch (Exception ex)
            {
                RememberError(PracticeFault.Overlay, PracticeFault.Overlay.Stamp(ex));
                ReloadCactbotStatus.Text = PracticeFault.Overlay.Message;
            }
            finally { ReloadCactbotButton.IsEnabled = true; }
        }

        private static string NormalizeMeterStyle(string input) => PracticeOverlayFiles.BroadcastStyle(input) ?? input.Trim();

        private void ActStyleSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized || !(ActStyle.SelectedItem is string preset)) return;
            if (ActStyle.Text != preset) ActStyle.Text = preset;
            ApplyActStyle(preset);
        }

        private void ActStyleCommitted(object sender, RoutedEventArgs e)
        {
            if (initialized && !ActStyle.IsKeyboardFocusWithin && !ActStyle.IsDropDownOpen)
                ApplyActStyle(ActStyle.Text);
        }

        private void ActStyleKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter || ActStyle.IsDropDownOpen) return;
            ApplyActStyle(ActStyle.Text);
            e.Handled = true;
        }

        private string ApplyActStyle(string input, bool copying = false)
        {
            var style = NormalizeMeterStyle(input);
            if (string.IsNullOrWhiteSpace(input)) ActStyle.Text = style;
            string url;
            try { url = PracticeOverlayFiles.MeterUrlFor(style); }
            catch (ArgumentException ex) { CopyStatus.Text = ex.Message + " 原样式保留。"; return null; }
            bool changed = settings.actStyle != style;
            if (!MeterPresets.Contains(style))
            {
                if (changed) settings.actPageId = Guid.NewGuid().ToString("N");
                url += "&page=" + settings.actPageId;
            }
            settings.actStyle = style;
            if (changed)
            {
                if (ActMeter.IsChecked == true) overlays.TriggerPreview(TimeSpan.FromSeconds(25));
                ObserveAct(client.View.State == "connected" ? client.View.Snapshot : null);
            }
            var hint = MeterPresets.Contains(style) ? "已切换为 " + style + " 并推送实时预览（练习中亦自动生效）。" : "自定义样式需重新点「复制地址」粘贴到 ACT 悬浮窗。";
            CopyStatus.Text = Save() ? (copying ? "" : hint) : "无法写入设置文件，本次选择不会保留。";
            return url;
        }

        private void PreviewMeterStyle(object sender, RoutedEventArgs e)
        {
            if (ActMeter.IsChecked != true) ActMeter.IsChecked = true;
            var url = ApplyActStyle(ActStyle.Text, copying: true);
            if (url == null) return;
            overlays.TriggerPreview(TimeSpan.FromSeconds(25));
            ObserveAct(client.View.State == "connected" ? client.View.Snapshot : null);
            CopyStatus.Text = "已向 ACT 推送 " + settings.actStyle + " 25 秒预览（若未连接，请点「复制地址」粘贴到 ACT 的 DPS 悬浮窗）。";
        }

        private void CopyMeterAddress(object sender, RoutedEventArgs e)
        {
            var url = ApplyActStyle(ActStyle.Text, copying: true);
            if (url == null) return;
            try { Clipboard.SetText(url); CopyStatus.Text += "已复制，请粘贴到 ACT 的 DPS 悬浮窗地址栏。"; }
            catch (System.Runtime.InteropServices.ExternalException) { CopyStatus.Text = url; }
        }
        private LastRunSnapshot displayedRun;
        private void RenderLastRun()
        {
            RenderHistoryOverview();
            var run = ResolveRunToDisplay(out var matchedRecord, out var isHistorical);
            // The runtime publishes one immutable settlement per run.
            if (!string.IsNullOrEmpty(run?.runId) && displayedRun?.runId == run.runId &&
                displayedRun.rows?.Length == (run.rows?.Length ?? 0) && (displayedRun.logs?.Length ?? 0) == (run.logs?.Length ?? 0) && Rows.Children.Count > 0) return;
            if (run != null && displayedRun == null) ShowLogPanel(false);
            displayedRun = run;
            ResetRunLogs(run);
            Rows.Children.Clear();
            if (run == null)
            {
                RunTitle.Text = "暂无战绩记录";
                RunTotals.Text = current == null ? "连接游戏并完成练习后将自动记录战绩历史。" : "练习结束后在这里查看八席输出、事件复盘与历史统计。";
                RunSummary.Text = "";
                RunAdvice.Text = "";
                return;
            }
            var data = (run.rows ?? Array.Empty<LastRunRow>()).Where(r => r != null && r.role >= 0 && r.role < Seats.Length)
                .GroupBy(r => r.role).ToDictionary(g => g.Key, g => g.First());
            var total = data.Values.Sum(r => r.damage);
            string Dps(long damage) => run.seconds > 0 ? (damage / (double)run.seconds).ToString("N0") : "—";
            var outcome = OutcomeLabel(run.outcome);
            var tagPrefix = isHistorical && matchedRecord != null
                ? $"[历史回放 · {FormatRecordTimestamp(matchedRecord, shortFormat: true)}]"
                : "[最新结算]";
            var phaseText = !string.IsNullOrWhiteSpace(run.startPhase) && !string.IsNullOrWhiteSpace(run.phase) &&
                            !string.Equals(run.startPhase, run.phase, StringComparison.Ordinal)
                ? $"{run.startPhase} → {run.phase}"
                : run.phase;
            RunTitle.Text = tagPrefix + "  " + string.Join(" · ", new[] { run.duty, phaseText, outcome, Time(run.seconds) }.Where(s => !string.IsNullOrWhiteSpace(s)));
            RunTotals.Text = data.Count == Seats.Length ? $"八席总伤 {total:N0}     八席 DPS {Dps(total)}（不含极限技）" : $"已收到 {data.Count}/8 席，等待完整结算";
            RunSummary.Text = string.IsNullOrWhiteSpace(run.summary) ? "暂无可靠复盘信息。" : run.summary;
            var me = data.Values.FirstOrDefault(r => r.player);
            RunAdvice.Text = string.IsNullOrWhiteSpace(me?.advice) ? "" : $"我的改进 · {Seats[me.role]}   {me.advice}";
            var max = data.Values.Select(r => r.damage).DefaultIfEmpty().Max();
            for (int i = 0; i < Seats.Length; i++)
            {
                data.TryGetValue(i, out var row);
                AddRunSeat(i, row, max, data.Count == Seats.Length ? total : 0, row == null ? "—" : Dps(row.damage));
            }
        }

        private void BrowseGame(object sender, RoutedEventArgs e)
        {
            var d = new OpenFileDialog { Filter = "国服游戏客户端|ffxiv_dx11.exe", CheckFileExists = true };
            if (d.ShowDialog(this) == true) { GamePath.Text = d.FileName; Save(); }
        }

        private void CreateLoginShortcut(object sender, RoutedEventArgs e)
        {
            try
            {
                var channel = (sender as Button)?.Tag as string == "Soil" ? PracticeChannel.Soil : PracticeChannel.Blue;
                var name = ChannelName(channel) + "登录";
                var save = new SaveFileDialog
                {
                    Title = "保存" + name + "快捷方式",
                    FileName = "塔塔露帮手 · " + name + ".lnk",
                    Filter = "Windows 快捷方式|*.lnk",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };
                if (save.ShowDialog(this) != true) return;
                EnvironmentInstaller.MakeShortcut(EnvironmentInstaller.ProfileFor(channel), save.FileName, channel: channel);
                Save();
                InstallStatus.Text = "已生成「" + name + "」快捷方式。";
            }
            catch (Exception ex) { InstallStatus.Text = ShowFailure(PracticeFault.Shortcut, ex); }
        }

        private async void LocalLoginClicked(object sender, RoutedEventArgs e)
        {
            if (installing) return;
            CancelNewsCheck();
            SetInstalling(true);
            try
            {
                UpdateChannel.SelectedIndex = 0;
                Save();
                var progress = new Progress<string>(text => InstallStatus.Text = text);
                var pid = await LocalPracticeWorld.Launch(GamePath.Text.Trim(), UpdateSource.Text.Trim(), PluginUrl.Text.Trim(), progress);
                ReadInstalledBuild();
                nextConnect = DateTime.MinValue;
                InstallStatus.Text = "免登录客户端与卫月练习环境已启动（PID " + pid + "）。";
            }
            catch (FullDownloadRequiredException ex) { ShowFullDownload(ex); }
            catch (Exception ex) { InstallStatus.Text = ShowFailure(PracticeFault.LocalLogin, ex, PracticeChannel.Blue); }
            finally { SetInstalling(false); await RecheckAfterLogin(); }
        }

        private async void PracticeLogin(object sender, RoutedEventArgs e) => await OpenPracticeLogin(PracticeChannel.Blue);
        private async void SoilLogin(object sender, RoutedEventArgs e) => await OpenPracticeLogin(PracticeChannel.Soil);

        private async Task OpenPracticeLogin(PracticeChannel channel)
        {
            if (installing) return;
            CancelNewsCheck();
            SetInstalling(true);
            UpdateChannel.SelectedIndex = channel == PracticeChannel.Soil ? 1 : 0;
            Save();
            var game = GamePath.Text.Trim();
            var source = UpdateSource.Text.Trim();
            var zipOverride = PluginUrl.Text.Trim();
            var name = ChannelName(channel) + "登录";
            SelectPage(2);
            InstallStatus.Text = name + " · 正在核对游戏客户端与练习组件…";
            var progress = new Progress<string>(text => InstallStatus.Text = name + " · " + text);
            try
            {
                var installer = await Task.Run(() => EnvironmentInstaller.ForChannel(channel, ReleaseInfo.Read()));
                var start = await Task.Run(() => installer.PreparePracticeLogin(game, source, zipOverride, progress));
                using (Process.Start(start)) { }
                var profileHint = channel == PracticeChannel.Soil
                    ? (installer.UsesNativeSoilProfile ? "（本机橙月配置）" : "（独立练习配置）") : "";
                InstallStatus.Text = name + "已启动" + profileHint + "，请登录角色并进入旅馆房间。";
                SelectPage(0);
            }
            catch (FullDownloadRequiredException ex) { ShowFullDownload(ex); }
            catch (Exception ex)
            {
                InstallStatus.Text = name + "未启动 · " + ShowFailure(PracticeFault.Login, ex, channel);
            }
            finally
            {
                SetInstalling(false);
                await RecheckAfterLogin();
            }
        }

        private void OpenLauncher(object sender, RoutedEventArgs e)
        {
            var soil = (sender as Button)?.Tag as string == "Soil";
            var url = soil ? "https://github.com/AtmoOmen/FFXIVQuickLauncher" : "https://ottercorp.github.io/";
            var label = soil ? "橙月" : "蓝月";
            try { Clipboard.SetText(url); InstallStatus.Text = "已复制" + label + "启动器官网地址。"; }
            catch (System.Runtime.InteropServices.ExternalException) { InstallStatus.Text = label + "启动器官网 " + url; }
        }

        private async void InstallClicked(object sender, RoutedEventArgs e) => await RunInstallation(null);

        private async Task RunInstallation(ReleaseInfo expected)
        {
            if (installing) return;
            CancelNewsCheck();
            SetInstalling(true);
            Save();
            var path = GamePath.Text.Trim();
            var url = PluginUrl.Text.Trim();

            var source = UpdateSource.Text;
            var channel = SelectedChannel;
            var label = ChannelName(channel);
            var profile = EnvironmentInstaller.ProfileFor(channel);
            var progress = new Progress<string>(text => InstallStatus.Text = label + " · " + text);
            try
            {
                var installer = EnvironmentInstaller.ForChannel(channel, ReleaseInfo.Read());
                var ready = await Task.Run(() => installer.CheckAndUpdate(path, source, url, false, progress, expected));
                nextConnect = DateTime.MinValue;
                if (!ready)
                {
                    var version = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "ffxivgame.ver")).Trim();
                    RememberError(PracticeFault.Unsupported, null, channel);
                    InstallStatus.Text = PracticeFault.Unsupported.WithDetail("当前更新源暂无适配游戏 " + version + " 的练习包。");
                    return;
                }
                ReadInstalledBuild();
                ClearNewsOffer();
                var availability = InstalledFor(channel)?.PracticeAvailability;
                var launcher = installer.LauncherPath;
                settings.launcher = launcher;
                Save();
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var desktop = Path.Combine(desktopDir, "塔塔露帮手 · " + label + "登录.lnk");
                if (channel == PracticeChannel.Blue)
                    foreach (var oldName in new[] { "国服副本练习.lnk", "塔塔露帮手 · 副本练习.lnk" })
                    {
                        var legacy = Path.Combine(desktopDir, oldName);
                        if (File.Exists(legacy)) EnvironmentInstaller.MakeShortcut(profile, legacy, true);
                    }
                EnvironmentInstaller.MakeShortcut(profile, desktop, true, channel);
                if (installer.ConsoleUpdatedPendingRestart)
                {
                    InstallStatus.Text = "塔塔露帮手与练习组件已升级至最新版，正在自动重启…";
                    var updatedExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MoniqiConsole.exe");
                    if (File.Exists(updatedExe))
                    {
                        installing = false;
                        using (Process.Start(new ProcessStartInfo(updatedExe) { UseShellExecute = false, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory })) { }
                        Close();
                        return;
                    }
                }
                InstallStatus.Text = label + "组件已就绪。" + (string.IsNullOrEmpty(availability) ? "可点击「" + label + "登录」进入旅馆。" : availability.TrimStart());
            }
            catch (FullDownloadRequiredException ex) { ShowFullDownload(ex); }
            catch (Exception ex) { InstallStatus.Text = "更新未完成 · " + ShowFailure(PracticeFault.Update, ex, channel); }
            finally
            {
                SetInstalling(false);
                if (IsLoaded) await CheckForNews(false);
            }
        }
    }
}
