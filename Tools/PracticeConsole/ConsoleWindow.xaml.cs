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
                MessageBox.Show(error.Message, "塔塔露帮手");
                return;
            }
            var launchPractice = args.Length == 1 && args[0] == EnvironmentInstaller.LoginArgument;
            new Application().Run(new ConsoleWindow(launchPractice));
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
        public string launcher { get; set; } = "";
        public int seedMode { get; set; }
        public int fixedSeed { get; set; } = 2026;
        public string actPageId { get; set; }
        public string actStyle { get; set; } = "";
        public bool edenAutoEnabled { get; set; }
    }

    public partial class ConsoleWindow : Window
    {
        private readonly Random practiceSeeds = new Random();

        private sealed class Option
        {
            public string Id { get; }
            public string Label { get; }
            public int JobId { get; }
            public string Icon => JobId >= 19 && JobId <= 42 ? "/MoniqiConsole;component/JobIcons/" + JobId + ".png" : null;
            public Visibility IconVisibility => Icon == null ? Visibility.Collapsed : Visibility.Visible;
            public Option(string id, string label, int jobId = 0) { Id = id; Label = label; JobId = jobId; }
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
        private string installedPluginBuild;

        private void ReadInstalledBuild()
        {
            try { installedPluginBuild = EnvironmentInstaller.ReadInstalledRelease(EnvironmentInstaller.DefaultProfile)?.pluginBuildId; }
            catch (Exception) { installedPluginBuild = null; }
        }

        private RuntimeSnapshot current;
        private bool initialized, installing;
        private string noticeId, appearanceRuntime, appliedAlias;
        private bool appliedOutfit;
        private static readonly string[] Seats = { "MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4" };
        private static readonly string[] Jobs = { "骑士", "武僧", "战士", "龙骑士", "吟游诗人", "白魔法师", "黑魔法师", "", "召唤师", "学者", "", "忍者", "机工士", "暗黑骑士", "占星术士", "武士", "赤魔法师", "", "绝枪战士", "舞者", "钐镰客", "贤者", "蝰蛇剑士", "绘灵法师" };
        private static string JobName(int id) => id >= 19 && id <= 42 ? Jobs[id - 19] : "队员";

        private static readonly string[] PageTitles = { "副本练习", "上局统计", "环境设置", "联机房间" };
        private static readonly string[] PageIcons =
        {
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_cockpit.png",
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_meter.png",
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_setup.png",
            "pack://application:,,,/MoniqiConsole;component/UiIcons/nav_rooms.png",
        };

        public ConsoleWindow(bool launchPractice = false)
        {
            InitializeComponent();
            ReadInstalledBuild();
            var version = typeof(ConsoleWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
            Title = "塔塔露帮手 · " + version;
            if (VersionBadgeText != null)
            {
                string releaseVer = "0.8.7";
                try
                {
                    var rawVer = ReleaseInfo.Read()?.version;
                    if (!string.IsNullOrWhiteSpace(rawVer) && Version.TryParse(rawVer, out var parsedVer))
                        releaseVer = parsedVer.ToString(3);
                }
                catch { }
                VersionBadgeText.Text = "v" + releaseVer + " · 绝境战练习台";
            }
            try { settings = json.Deserialize<Preferences>(File.ReadAllText(settingsPath)) ?? new Preferences(); }
            catch { settings = new Preferences(); }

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
                GamePath.Text = settings.game;
                PluginUrl.Text = settings.url;
                UpdateSource.Text = settings.updateSource;
                FixedSeedCheck.IsChecked = settings.seedMode == 1;
                SeedInput.Text = (settings.fixedSeed > 0 ? settings.fixedSeed : 2026).ToString(CultureInfo.InvariantCulture);
                SeedInput.IsEnabled = FixedSeedCheck.IsChecked == true;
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
                if (launchPractice) await OpenPracticeLogin();
                else await CheckUpdatesOnOpen();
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
                client.Dispose();
                gameClaim?.Dispose();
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
                if (current?.capabilities?.Contains(ControlContract.BriefingFeature) == true)
                    request.queryCommandId += "+" + ControlContract.BriefingFeature;
                if (current?.capabilities?.Contains(ControlContract.LastRunFeature) == true)
                {
                    request.queryCommandId += "+" + ControlContract.LastRunFeature;
                    request.queryCommandId += ControlContract.KnownRunToken(current?.lastRun);
                }
            }
            var writer = new JavaScriptSerializer();
            var text = writer.Serialize(request);
            if (request.command == null) return text;
            // Older v2 plugins reject unknown command fields even when null.
            var body = (Dictionary<string, object>)writer.DeserializeObject(text);
            var fields = (Dictionary<string, object>)body["command"];
            if (request.command.action != "setPartySetup") { fields.Remove("partyJobs"); fields.Remove("dancePartnerSeat"); }
            if (request.command.action != "setPresentation") fields.Remove("playerAlias");
            if (request.command.action != "setPracticeOptions") fields.Remove("practiceOptions");
            if (request.command.strategy == null) fields.Remove("strategy");
            if (request.command.roomOptions == null) fields.Remove("roomOptions");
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
            settings.url = PluginUrl.Text;
            settings.updateSource = UpdateSource.Text.Trim();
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

        private static void Options(ComboBox box, IEnumerable<Option> options, string preferred = null)
        {
            var items = options.ToArray();
            var old = box.ItemsSource as Option[];
            if (old != null && old.Length == items.Length && old.Zip(items, (a, b) => a.Id == b.Id && a.Label == b.Label).All(s => s)) return;
            var previous = Id(box);
            box.ItemsSource = items;
            box.SelectedItem = items.FirstOrDefault(i => i.Id == previous)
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
                DutySyncBadge.Text = "1 / 3 / 5 目标木人 · 循环与数值校验";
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

        private static readonly Option[] DragonsongOpenings =
        {
            new Option("DragonsongRun", "P1 双骑士 (连续至 P7)"),
            new Option("DragonsongP1PureOfHeartScenario", "P1.5 纯洁心灵"),
            new Option("DragonsongThordanCheckpoint", "P2 骑神托尔丹"),
            new Option("DragonsongP3DiveFromGraceScenario", "P3 尼德霍格"),
            new Option("DragonsongP4EyesScenario", "P4 双眼"),
            new Option("DragonsongP45RescueScenario", "P4.5 救援"),
            new Option("DragonsongP5WrathOfTheHeavensScenario", "P5 骑神再临"),
            new Option("DragonsongP6WyrmsbreathScenario", "P6 双龙"),
            new Option("DragonsongP7Scenario", "P7 龙神托尔丹")
        };

        private static readonly Option[] EdenOpenings =
        {
            new Option("FruEncounterScenario", "P1 绝命战士 (连续至 P5)"),
            new Option("FruEncounterScenario.P2", "P2 希瓦·米特隆"),
            new Option("FruEncounterScenario.Ice", "P2.5 冰晶转场"),
            new Option("FruEncounterScenario.P3", "P3 暗之巫女"),
            new Option("FruEncounterScenario.P4", "P4 双首领"),
            new Option("FruEncounterScenario.P5", "P5 潘多拉")
        };

        private static bool DragonsongEntry(string id) => id == "DragonsongRun.ResumePractice" ||
            DragonsongOpenings.Any(p => p.Id == id);

        private static string EntryGroup(string id) =>
            id.EndsWith(".ResumePractice", StringComparison.Ordinal) ? "继续上次进度" : "阶段开场";

        private static string FormatPhaseLabel(string dutyId, PhaseInfo phase)
        {
            if (dutyId == "dragonsong")
                return DragonsongOpenings.FirstOrDefault(o => o.Id == phase.id)?.Label ?? phase.name;
            if (dutyId == "fru")
            {
                var mapped = EdenOpenings.FirstOrDefault(o => o.Id == phase.id)?.Label;
                if (mapped != null) return mapped;
                if (phase.id.EndsWith(".ResumePractice", StringComparison.Ordinal))
                    return phase.name.Replace("·阶段验证", "").Replace("·阶段练习", "");
            }
            return phase.name;
        }

        private bool updatingPhases;
        private void UpdatePhases()
        {
            if (Phase == null || PhaseGroup == null || updatingPhases) return;
            bool isFru = Id(Duty) == "fru";
            if (EdenJobHint != null) EdenJobHint.Visibility = isFru ? Visibility.Visible : Visibility.Collapsed;
            if (EdenFullRow != null) EdenFullRow.Visibility = isFru && current?.capabilities?.Contains("command.setPracticeOptions") == true ? Visibility.Visible : Visibility.Collapsed;

            var duty = current?.duties?.FirstOrDefault(d => d.id == Id(Duty));
            var phases = (duty?.phases ?? new PhaseInfo[0]).Where(p => p.available).ToArray();
            if (duty?.id == "fru")
                phases = phases.Where(p => p.id.StartsWith("FruEncounterScenario", StringComparison.Ordinal)).ToArray();
            // Filter the backing collection before grouping, text search and selection restoration.
            if (duty?.id == "dragonsong")
                phases = phases.Where(p => DragonsongEntry(p.id)).ToArray();

            var groups = duty == null
                ? new string[0]
                : phases.Select(p => EntryGroup(p.id)).Distinct().OrderBy(g => g == "阶段开场" ? 0 : 1).ToArray();

            updatingPhases = true;
            try { Options(PhaseGroup, groups.Select(g => new Option(g, g))); }
            finally { updatingPhases = false; }
            PhaseGroup.IsEnabled = PhaseGroup.Items.Count > 1;

            var entries = duty == null
                ? Enumerable.Empty<PhaseInfo>()
                : phases.Where(p => EntryGroup(p.id) == Id(PhaseGroup));
            if (duty?.id == "dragonsong" && Id(PhaseGroup) == "阶段开场")
                entries = entries.OrderBy(p => Array.FindIndex(DragonsongOpenings, o => o.Id == p.id));
            if (duty?.id == "fru" && Id(PhaseGroup) == "阶段开场")
                entries = entries.OrderBy(p => Array.FindIndex(EdenOpenings, o => o.Id == p.id));

            Options(Phase, entries.Select(p => new Option(p.id, FormatPhaseLabel(duty?.id, p))), current?.phaseId);
            Phase.IsEnabled = Phase.Items.Count > 0;
            UpdateStrategy();
        }

        private void PhaseChanged(object sender, SelectionChangedEventArgs e) => UpdateStrategy();

        private void UpdateStrategy()
        {
            if (Strategy == null) return;
            var strategy = current?.duties?.FirstOrDefault(d => d.id == Id(Duty))?.phases?.FirstOrDefault(p => p.id == Id(Phase))?.strategy;
            Options(Strategy, string.IsNullOrWhiteSpace(strategy) ? new Option[0] : new[] { new Option(strategy, strategy) });
            Strategy.IsEnabled = Strategy.Items.Count > 0;
        }

        private void SeedModeChanged(object sender, RoutedEventArgs e)
        {
            if (SeedInput == null || syncingOptions) return;
            SeedInput.IsEnabled = FixedSeedCheck.IsChecked == true;
            Save();
        }

        private void SeedInputChanged(object sender, TextChangedEventArgs e)
        {
            if (!initialized || syncingOptions) return;
            if (int.TryParse(SeedInput.Text.Trim(), out var v) && v > 0) settings.fixedSeed = v;
        }

        private void LockLastSeedClicked(object sender, RoutedEventArgs e)
        {
            int last = current?.practiceOptions?.lastSeed ?? 0;
            if (last <= 0)
            {
                Notice.Text = "暂无可锁定的实战种子，请先开始一轮练习。";
                return;
            }
            syncingOptions = true;
            try
            {
                SeedInput.Text = last.ToString(CultureInfo.InvariantCulture);
                FixedSeedCheck.IsChecked = true;
                SeedInput.IsEnabled = true;
            }
            finally { syncingOptions = false; }
            Save();
            Notice.Text = "已锁定本轮种子 " + last + "。";
        }

        private int ResolveCommandSeed()
        {
            if (FixedSeedCheck.IsChecked == true && int.TryParse(SeedInput.Text.Trim(), out var fixedVal) && fixedVal > 0)
                return fixedVal;
            return practiceSeeds.Next(1, int.MaxValue);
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
            scopedPipe = game != null && GameConnection.HasScopedPipe(game.Id);
            ResetClient();
            return true;
        }

        private void ResetClient()
        {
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
        }

        private async void RefreshGameConnection()
        {
            checkingGame = true;
            var game = boundGame;
            try
            {
                var pid = await Task.Run(() => GameConnection.Check(game));
                var failure = await Task.Run(() => PracticeLoadDiagnostic.Read(EnvironmentInstaller.DefaultProfile));
                if (SameGame(game, boundGame)) { connectedGamePid = pid; practiceLoadFailure = failure; gameConnectionError = null; }
            }
            catch (Exception ex)
            {
                connectedGamePid = 0;
                if (SameGame(game, boundGame)) gameConnectionError = ex.GetBaseException().Message;
            }
            finally { checkingGame = false; }
            if (IsLoaded) Render(client.View);
        }

        internal void Render(ControlClientView view)
        {
            current = view.Snapshot;
            var connectedSnapshot = view.State == "connected" ? current : null;
            ObserveAct(connectedSnapshot);
            if (connectedSnapshot != null)
            {
                if (lastRuntime != current.runtimeId) lastRun = displayedRun = null;
                lastRuntime = current.runtimeId;
                if (current.lastRun != null && (current.lastRun.rows?.Length == Seats.Length || lastRun == null))
                {
                    lastRun = current.lastRun;
                    RememberLogRun(lastRun);
                }
            }

            bool compatibilityOnly = view.State == "connected" && current?.state == "compatibility";
            bool starting = view.State == "connected" && current?.state == "starting";
            Connection.Content = starting ? "● 初始化中"
                : compatibilityOnly ? "● 待适配"
                : view.State == "connected" ? "● 已连接"
                : connectedGamePid != 0 ? "● 只读"
                : view.State == "connecting" ? "◌ 连接中"
                : "○ 未连接";

            TataruOnlineDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                view.State == "connected" && !compatibilityOnly ? "#52D88A"
                : view.State == "connecting" || connectedGamePid != 0 ? "#E8BE66"
                : "#7D8696"));

            if (current != null && view.State == "connected" && !string.IsNullOrEmpty(installedPluginBuild))
            {
                bool matches = string.Equals(current.pluginBuildId, installedPluginBuild, StringComparison.OrdinalIgnoreCase);
                if (!matches && !string.IsNullOrEmpty(current.pluginBuildId)) Connection.Content += " · 待重载";
                Connection.ToolTip = matches ? "已加载最新练习插件。" : "可在卫月中重载 Moniqi.Practice 插件。";
            }
            else Connection.ToolTip = null;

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

            Options(Duty, (current?.duties ?? new DutyInfo[0]).Where(x => x.available).Select(x => new Option(x.id, CleanDutyLabel(x))), current?.dutyId);
            UpdateDutyBanner();
            UpdatePhases();

            var jobs = current?.practiceJob?.supportedJobs ?? new PracticeJobOption[0];
            var edenCombat = Id(Duty) == "fru" && Id(Phase)?.StartsWith("FruEncounterScenario", StringComparison.Ordinal) == true;
            RenderFormation(view, edenCombat);
            Options(Job, jobs.Where(j => j.available && (!edenCombat || j.level == 100))
                .Select(j => new Option(j.jobId + "/" + j.level, j.name, j.jobId)),
                current?.practiceJob?.effectiveJob + "/" + current?.practiceJob?.effectiveLevel);

            bool preparingSummoner = (current?.state == "offline" || current?.state == "ready") &&
                (Id(Duty) == "dragonsong" || Id(Duty) == "fru" || Id(Duty) == "uwu" || Id(Duty) == "training") &&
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
            ResetRun.IsEnabled = view.Can("reset") && active && running;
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
            UpdateHud();

            if (current != null && !string.IsNullOrEmpty(current.playerAlias))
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
            RunState.Text = current == null
                ? (gameConnectionError ?? "未连接游戏。首次使用请前往「环境设置」一键安装插件，并进入旅馆房间。")
                : !string.IsNullOrWhiteSpace(current.blockReason)
                    ? current.blockReason
                    : edenUnchecked ? "请勾选「连续练习」以显示绝伊甸阶段。"
                    : state == "offline" ? "旅馆已就绪：选择副本后点击「进入场地」。"
                    : state == "ready" ? "场地已就绪：确认职业与站位后点击「▶ 开始」。"
                    : state == "running" ? string.Join(" · ", new[] { "练习中", current.damageMeter?.phase, Time(current.elapsed) }.Where(s => !string.IsNullOrWhiteSpace(s)))
                    : state == "paused" ? "已暂停：可点击「重开」或「返回准备」。"
                    : "场地切换中…";

            LookState.Text = current == null ? ""
                : !view.Can("setPresentation") && ready && string.IsNullOrEmpty(current.outfitStatus) ? "当前插件版本未启用外观设置。"
                : string.Join(" · ", new[] { current.playerAlias, current.outfitStatus }.Where(s => !string.IsNullOrEmpty(s)));

            var receipt = view.Receipts?.LastOrDefault();
            if (receipt != null && noticeId != receipt.commandId + receipt.status)
            {
                noticeId = receipt.commandId + receipt.status;
                Notice.Text = receipt.status == "completed"
                    ? (string.IsNullOrWhiteSpace(receipt.message) ? "已完成。" : receipt.message)
                    : receipt.status == "failed" || receipt.status == "rejected" || receipt.status == "unknown"
                        ? receipt.message
                        : "处理中…";
            }
            else if (compatibilityOnly || starting) Notice.Text = "已连接 Moniqi.Practice " + current.pluginVersion;
            else if (current == null && practiceLoadFailure != null) Notice.Text = practiceLoadFailure;
            else if (receipt == null)
                Notice.Text = current == null
                    ? (connectedGamePid != 0 ? "已识别游戏进程，等待插件响应。" : "等待游戏与练习插件连接。")
                    : JobName(current.practiceJob?.effectiveJob ?? 0) + " · " + (current.playerRoleOverride >= 0 && current.playerRoleOverride < 8 ? Seats[current.playerRoleOverride] : "自动站位");

            if (page == 1)
            {
                RenderLastRun();
            }
        }

        private void RenderTacticalSwitchesAndOptions(ControlClientView view)
        {
            bool canOpts = view.Can("setPracticeOptions");
            var opts = current?.practiceOptions;

            StyleIconToggle(Autoplay, view.Can("setPlayerAi"), current?.playerAiEnabled == true, "ic_ai.png", "AI 托管");
            bool casterMobile = current?.casterMobileCast != false;
            StyleIconToggle(CasterMobileCast, view.Can("setCasterMobileCast"), casterMobile, "ic_mobilecast.png", "移动施法");
            StyleIconToggle(God, view.Can("setInvincible"), current?.invincible == true, "ic_invincible.png", "无敌模式");
            StyleIconToggle(Teaching, view.Can("setTeaching"), current?.teachingEnabled == true, "ic_guide.png", "场地指引");
            var canBrief = view.Can("setBriefing");
            var briefEnabled = current?.briefingEnabled == true;
            StyleIconToggle(Briefing, canBrief, briefEnabled, "ic_guide.png", "机制简述", "仅已编写机制简述的场景会在聊天栏打印提示");
            StyleIconToggle(RoomBriefing, canBrief, briefEnabled, "ic_guide.png", "个人机制简述", "仅对本人生效 · 已编写简述的场景在聊天栏提示");

            bool canSpeed = view.Can("setSpeed");
            SpeedSlider.IsEnabled = canSpeed;
            HudSpeedButton.IsEnabled = canSpeed;
            float liveSpeed = current?.speed > 0 ? current.speed : 1.0f;
            HudSpeedText.Text = liveSpeed.ToString("0.00", CultureInfo.InvariantCulture) + "x";
            HudSpeedButton.SetResourceReference(BorderBrushProperty, Math.Abs(liveSpeed - 1.0f) > 0.02f ? "Gold" : "Line");

            SafeModeCheck.IsEnabled = canOpts;
            OpenOnInnCheck.IsEnabled = canOpts;
            EventLoggingCheck.IsEnabled = canOpts;
            EdenFullCheck.IsEnabled = canOpts;

            int lastSeed = opts?.lastSeed ?? 0;
            LockLastSeedBtn.IsEnabled = lastSeed > 0;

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

        private void StyleIconToggle(Button button, bool canUse, bool active, string iconFile, string title, string subtitle = null)
        {
            if (button == null) return;
            button.IsEnabled = canUse;
            button.SetResourceReference(BackgroundProperty, active ? "AccentSoft" : "CardAlt");
            button.SetResourceReference(BorderBrushProperty, active ? "Accent" : "Line");
            string sig = iconFile + "|" + title + "|" + subtitle + "|" + active;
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

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            textStack.Children.Add(label);
            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11,
                    Margin = new Thickness(0, 1, 0, 0),
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                textStack.Children.Add(sub);
            }
            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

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
            var playerActor = (current?.actors ?? new ActorSnapshot[0]).FirstOrDefault(a => a != null && a.kind == "player");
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
                if (command.dutyId == "dragonsong" && !DragonsongEntry(command.phaseId)) { UpdatePhases(); return; }
                command.strategy = Id(Strategy);
            }
            if (action == "setTeaching") command.enabled = current?.teachingEnabled != true;
            if (action == "setBriefing") command.enabled = current?.briefingEnabled != true;
            if (action == "start" || action == "jump" || action == "restart")
                command.seed = ResolveCommandSeed();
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
            if (action == "setPlayerAi") command.enabled = current?.playerAiEnabled != true;
            if (action == "setCasterMobileCast") command.enabled = current?.casterMobileCast == false;
            if (client.Submit(command) == null) Notice.Text = "状态变化中，请稍后重试。";
            Refresh();
        }

        private string roomRuntime;
        private void RenderRoom(ControlClientView view)
        {
            RoomLastRun.Text = lastRun == null ? "暂无上局统计" : "上局 · " + string.Join(" · ",
                new[] { lastRun.duty, lastRun.phase, lastRun.summary }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var room = current?.room;
            var runtime = room == null ? null : current.runtimeId;
            if (runtime != roomRuntime)
            {
                roomRuntime = runtime;
                RoomAddress.Text = room?.address ?? "";
                RoomPort.Text = room?.port.ToString(CultureInfo.InvariantCulture) ?? "";
                PeerInvite.Clear();
            }
            var idle = room?.state == "idle";
            RoomSetup.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            RoomStatus.Text = room == null ? "等待游戏连接" : idle ? "联机房间" :
                room.state == "creating" ? "正在创建房间…" : room.state == "joining" ? "正在加入房间…" :
                room.state == "reconnecting" ? "正在重连…" : room.state == "disconnected" ? "房间已断开" :
                (room.host ? "我的房间 · 房主" : "已加入房间") + (room.state == "running" ? " · 练习中" : "")
                + (string.IsNullOrEmpty(room.selectedDuty) ? "" : "　" + room.selectedDuty)
                + (string.IsNullOrEmpty(room.roomPhase) ? "" : "　" + room.roomPhase);
            RoomDetail.Text = room == null ? (current == null ? "请先连接游戏客户端。" : "请重载最新版练习插件。") :
                !string.IsNullOrEmpty(room.detail) ? room.detail : idle && !(current.capabilities ?? new string[0]).Contains("command.createRoom") ? "进入旅馆房间后可创建或加入房间。" : "";
            RoomDetail.Visibility = RoomDetail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            CreateRoom.IsEnabled = view.Can("createRoom"); JoinRoom.IsEnabled = view.Can("joinRoom");
            var invite = room?.invite ?? "";
            if (FullInvite.Text != invite) FullInvite.Text = invite;
            HostInvitation.Visibility = invite.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            RoomMembers.Text = room?.members?.Length > 0 ? $"成员 ({room.members.Length}/8)：{string.Join("、", room.members)}" : "";
            RoomMembers.Visibility = RoomMembers.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoom.Visibility = room != null && !idle ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoom.Content = room?.state == "joining" || room?.state == "creating" ? "取消" : room?.host == true ? "解散房间" : "离开房间";
            RoomPartyActions.Visibility = room != null && !idle ? Visibility.Visible : Visibility.Collapsed;
            RoomHostActions.Visibility = room?.host == true ? Visibility.Visible : Visibility.Collapsed;
            TakeSeat.IsEnabled = view.Can("roomSeat"); RoomStart.IsEnabled = view.Can("roomStart"); RoomStop.IsEnabled = view.Can("roomStop");
            var choices = (room?.availableSeats ?? new int[0]).Where(i => i >= 0 && i < Seats.Length).Select(i => new Option(i.ToString(), Seats[i]));
            if (room?.mySeat >= 0 && room.mySeat < Seats.Length) choices = choices.Concat(new[] { new Option("-1", "释放 " + Seats[room.mySeat]) });
            Options(RoomSeat, choices);
            Options(RoomJob, new[] { new Option("0", "当前职业") }.Concat((current?.practiceJob?.supportedJobs ?? new PracticeJobOption[0])
                .Where(j => j.level == 90 && j.jobId > 0).Select(j => new Option(j.jobId.ToString(), j.name))));
            ApplyRoomJob.IsEnabled = view.Can("roomJob");
            RoomJobLabel.Text = room?.selectedJob > 0 ? "已选：" + JobName(room.selectedJob) : "当前职业";
            Options(RoomScenario, (room?.scenarios ?? new string[0]).Select((id, i) => new Option(id, room.scenarioTitles?.ElementAtOrDefault(i) ?? id)));
            LeaveRoom.IsEnabled = view.Can("leaveRoom"); Rooms.IsEnabled = view.Can("openRooms");
        }

        private void RoomCommand(object sender, RoutedEventArgs e)
        {
            var action = (string)((Button)sender).Tag;
            var command = new ControlCommand { action = action };
            if (action == "createRoom")
            {
                if (!int.TryParse(RoomPort.Text, out var port) || port < 1 || port > 65535) { Notice.Text = "端口范围为 1–65535。"; return; }
                command.roomOptions = new RoomOptions { address = RoomAddress.Text.Trim(), port = port };
            }
            if (action == "roomJob" && int.TryParse(Id(RoomJob), out var job)) command.playerJob = job;
            if (action == "roomSeat")
            {
                if (!int.TryParse(Id(RoomSeat), out var role)) return;
                command.role = role;
            }
            if (action == "roomStart") command.roomOptions = new RoomOptions { scenario = Id(RoomScenario) };
            if (action == "joinRoom") command.roomOptions = new RoomOptions { invite = PeerInvite.Text.Trim() };
            if (client.Submit(command) == null) Notice.Text = "房间状态变化中，请稍后重试。";
            Refresh();
        }

        private void CopyRoomInvite(object sender, RoutedEventArgs e)
        {
            var invite = client.View.Snapshot?.room?.invite;
            if (string.IsNullOrEmpty(invite)) return;
            try { Clipboard.SetText(invite); Notice.Text = "已复制房间邀请码。"; }
            catch (System.Runtime.InteropServices.ExternalException) { FullInvite.Focus(); FullInvite.SelectAll(); Notice.Text = "请按 Ctrl+C 复制邀请码。"; }
        }

        private void UpdateHud()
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

            int effJob = current.practiceJob?.effectiveJob ?? 0;
            if (effJob >= 19 && effJob <= 42)
            {
                RailJobIcon.Visibility = Visibility.Visible;
                RailJobIcon.Source = new BitmapImage(new Uri("pack://application:,,,/MoniqiConsole;component/JobIcons/" + effJob + ".png"));
            }
            else RailJobIcon.Visibility = Visibility.Collapsed;

            var job = JobName(effJob);
            var level = current.practiceJob?.effectiveLevel > 0 ? "Lv." + current.practiceJob.effectiveLevel : "";
            var seat = current.playerRoleOverride >= 0 && current.playerRoleOverride < 8 ? Seats[current.playerRoleOverride] : "自动";
            var playerActor = (current.actors ?? new ActorSnapshot[0]).FirstOrDefault(a => a != null && a.kind == "player");
            var modeLabel = current.playerAiEnabled ? "AI托管" : "手动";
            RailSummary.Text = job + " · " + seat + " · " + modeLabel;
            RailSubSummary.Text = playerActor?.maxHp > 0
                ? (string.IsNullOrEmpty(level) ? "" : level + " · ") + $"HP {playerActor.hp:N0}"
                : (string.IsNullOrEmpty(level) ? "" : level + " · ") + (current.state == "offline" ? "旅馆就绪" : "练习场地");

            var dutyObj = current.duties?.FirstOrDefault(d => d.id == current.dutyId);
            var dutyTitle = dutyObj != null ? CleanDutyLabel(dutyObj) : null;
            if (current.state == "offline" || string.IsNullOrEmpty(dutyTitle))
                HudBadge.Text = "旅馆就绪";
            else if (current.state == "ready")
                HudBadge.Text = dutyTitle + " · 准备就绪";
            else if (current.state == "running" || current.state == "paused")
            {
                var phaseLabel = !string.IsNullOrWhiteSpace(current.damageMeter?.phase) ? current.damageMeter.phase : "进行中";
                var dpsText = "";
                if (current.damageMeter?.seconds > 0 && current.damageMeter.rows?.Length > 0)
                    dpsText = " · " + (current.damageMeter.rows.Sum(r => r.damage) / current.damageMeter.seconds).ToString("N0") + "/s";
                HudBadge.Text = dutyTitle + " · " + phaseLabel + " · " + Time(current.elapsed) + dpsText + (current.dutyComplete ? " · 过本" : "");
            }
            else
                HudBadge.Text = dutyTitle + " · 切换中";

            if (current.limitBreak != null && (current.state == "running" || current.state == "ready" || current.state == "paused"))
            {
                HudLbBorder.Visibility = Visibility.Visible;
                int units = Math.Max(0, current.limitBreak.currentUnits);
                int barUnit = Math.Max(1, current.limitBreak.barUnits);
                HudLb.Text = $"LB {current.limitBreak.filledBars}/{current.limitBreak.barCount}";
                LbBar1.Maximum = LbBar2.Maximum = LbBar3.Maximum = barUnit;
                LbBar1.Value = Math.Min(barUnit, units);
                LbBar2.Value = Math.Min(barUnit, Math.Max(0, units - barUnit));
                LbBar3.Value = Math.Min(barUnit, Math.Max(0, units - barUnit * 2));
            }
            else HudLbBorder.Visibility = Visibility.Collapsed;
        }

        private static string Time(float t) => TimeSpan.FromSeconds(Math.Max(0, t)).ToString(@"mm\:ss", CultureInfo.InvariantCulture);

        private void ActChanged(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            requestRaidboss = SpeakLive.IsChecked == true;
            Save();
        }

        private void ObserveAct(RuntimeSnapshot snapshot)
        {
            overlays.Observe(snapshot, VoiceEndpoint, snapshot != null && ActTimeline.IsChecked == true,
                snapshot != null && ActMeter.IsChecked == true, snapshot != null && requestRaidboss, settings.actStyle, settings.actPageId);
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
            catch (Exception)
            {
                ReloadCactbotStatus.Text = "重载失败，请检查 ACT、WebSocket 地址和 raidboss 悬浮窗后重试。";
            }
            finally { ReloadCactbotButton.IsEnabled = true; }
        }

        private static string NormalizeMeterStyle(string input) => PracticeOverlayFiles.BroadcastStyle(input) ?? input.Trim();

        private void ActStyleSelected(object sender, SelectionChangedEventArgs e)
        {
            if (initialized && ActStyle.SelectedItem is string preset) ApplyActStyle(preset);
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
            if (changed) ObserveAct(client.View.State == "connected" ? client.View.Snapshot : null);
            var hint = MeterPresets.Contains(style) ? "已选择 " + style + "，练习中自动切换。" : "请复制练习页地址到 ACT 悬浮窗。";
            CopyStatus.Text = Save() ? (copying ? "" : hint) : "无法写入设置文件，本次选择不会保留。";
            return url;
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
            var run = lastRun;
            // The runtime publishes one immutable settlement per run.
            if (!string.IsNullOrEmpty(run?.runId) && displayedRun?.runId == run.runId &&
                displayedRun.rows?.Length == Seats.Length && (displayedRun.logs?.Length ?? 0) == (run.logs?.Length ?? 0) && Rows.Children.Count > 0) return;
            if (run != null && displayedRun == null) ShowLogPanel(false);
            displayedRun = run;
            ResetRunLogs(run);
            Rows.Children.Clear();
            if (run == null)
            {
                RunTitle.Text = "暂无上局统计";
                RunTotals.Text = current == null ? "连接游戏后可查看最近一次结算。" : "练习结束后在这里查看八席输出与复盘。";
                RunSummary.Text = "";
                RunAdvice.Text = "";
                return;
            }
            var data = (run.rows ?? Array.Empty<LastRunRow>()).Where(r => r != null && r.role >= 0 && r.role < Seats.Length)
                .GroupBy(r => r.role).ToDictionary(g => g.Key, g => g.First());
            var total = data.Values.Sum(r => r.damage);
            string Dps(long damage) => run.seconds > 0 ? (damage / (double)run.seconds).ToString("N0") : "—";
            var outcome = run.outcome switch
            {
                "clear" => "通关", "enrage" => "狂暴", "failed" => "机制失败", "wipe" => "团灭",
                "stopped" => "主动结束", "exited" => "已退出", "unknown" => "练习失败", _ => "已结算"
            };
            RunTitle.Text = string.Join(" · ", new[] { run.duty, run.phase, outcome, Time(run.seconds) }.Where(s => !string.IsNullOrWhiteSpace(s)));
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
                var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile, EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
                var launcher = installer.LauncherPath;
                var save = new SaveFileDialog
                {
                    Title = "保存桌面快捷方式",
                    FileName = "塔塔露帮手 · 副本练习.lnk",
                    Filter = "Windows 快捷方式|*.lnk",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };
                if (save.ShowDialog(this) != true) return;
                EnvironmentInstaller.MakeShortcut(EnvironmentInstaller.DefaultProfile, save.FileName);
                settings.launcher = launcher;
                Save();
                InstallStatus.Text = "已生成桌面快捷方式。";
            }
            catch (Exception ex) { InstallStatus.Text = ex.GetBaseException().Message; }
        }

        private async void LocalLoginClicked(object sender, RoutedEventArgs e)
        {
            if (installing) return;
            installing = true;
            LocalLogin.IsEnabled = false;
            try
            {
                Save();
                var progress = new Progress<string>(text => InstallStatus.Text = text);
                var pid = await LocalPracticeWorld.Launch(GamePath.Text.Trim(), UpdateSource.Text.Trim(), PluginUrl.Text.Trim(), progress);
                ReadInstalledBuild();
                nextConnect = DateTime.MinValue;
                InstallStatus.Text = "免登录客户端与卫月练习环境已启动（PID " + pid + "）。";
            }
            catch (Exception ex) { InstallStatus.Text = ex.GetBaseException().Message; }
            finally { installing = false; LocalLogin.IsEnabled = true; }
        }

        private async void PracticeLogin(object sender, RoutedEventArgs e) => await OpenPracticeLogin();

        private async Task OpenPracticeLogin()
        {
            if (installing) return;
            manualUpdateStarted = true;
            installing = true;
            Install.IsEnabled = false;
            var game = GamePath.Text.Trim();
            var source = UpdateSource.Text.Trim();
            var zipOverride = PluginUrl.Text.Trim();
            SelectPage(2);
            InstallStatus.Text = "正在核对游戏客户端与练习组件…";
            var progress = new Progress<string>(text => InstallStatus.Text = text);
            try
            {
                var start = await Task.Run(() =>
                {
                    var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,
                        EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
                    return installer.PreparePracticeLogin(game, source, zipOverride, progress);
                });
                using (Process.Start(start)) { }
                InstallStatus.Text = "组件已就绪，请登录角色并进入旅馆房间。";
                SelectPage(0);
            }
            catch (Exception ex)
            {
                InstallStatus.Text = "练习登录未启动 · " + ex.Message;
            }
            finally
            {
                installing = false;
                Install.IsEnabled = true;
            }
        }

        private void OpenLauncher(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText("https://ottercorp.github.io/"); InstallStatus.Text = "已复制启动器官网地址。"; }
            catch (System.Runtime.InteropServices.ExternalException) { InstallStatus.Text = "启动器官网 https://ottercorp.github.io/"; }
        }

        private async Task CheckUpdatesOnOpen()
        {
            var path = GamePath.Text.Trim();
            if (!File.Exists(path)) return;
            var source = UpdateSource.Text.Trim();

            InstallStatus.Text = "正在检查练习组件版本…";
            string message;
            try
            {
                message = await Task.Run(() =>
                {
                    var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,
                        EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
                    return installer.CheckAvailable(path, source, false);
                });
            }
            catch (Exception ex) { message = "自动检查未完成 · " + ex.GetBaseException().Message; }
            if (IsLoaded && !manualUpdateStarted && path == GamePath.Text.Trim() && source == UpdateSource.Text.Trim())
                InstallStatus.Text = message;
        }

        private bool manualUpdateStarted;
        private async void InstallClicked(object sender, RoutedEventArgs e)
        {
            if (installing) return;
            manualUpdateStarted = true;
            installing = true;
            Install.IsEnabled = false;
            Save();
            var path = GamePath.Text.Trim();
            var url = PluginUrl.Text.Trim();

            var source = UpdateSource.Text;
            var progress = new Progress<string>(text => InstallStatus.Text = text);
            try
            {
                var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile, EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
                var ready = await Task.Run(() => installer.CheckAndUpdate(path, source, url, false, progress));
                nextConnect = DateTime.MinValue;
                if (!ready)
                {
                    var version = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "ffxivgame.ver")).Trim();
                    InstallStatus.Text = "当前更新源暂无适配游戏 " + version + " 的练习包。";
                    return;
                }
                ReadInstalledBuild();
                var availability = EnvironmentInstaller.ReadInstalledRelease(EnvironmentInstaller.DefaultProfile)?.PracticeAvailability;
                var launcher = installer.LauncherPath;
                settings.launcher = launcher;
                Save();
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var desktop = Path.Combine(desktopDir, "塔塔露帮手 · 副本练习.lnk");
                var legacyDesktop = Path.Combine(desktopDir, "国服副本练习.lnk");
                if (File.Exists(legacyDesktop))
                    EnvironmentInstaller.MakeShortcut(EnvironmentInstaller.DefaultProfile, legacyDesktop, true);
                var madeShortcut = EnvironmentInstaller.MakeShortcut(EnvironmentInstaller.DefaultProfile, desktop, true);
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
                if (!madeShortcut)
                {
                    InstallStatus.Text = "组件已就绪，可点击「练习登录」或「免登录启动」。" + availability;
                    return;
                }
                InstallStatus.Text = "练习组件安装完毕！" + (string.IsNullOrEmpty(availability) ? "可点击「练习登录」或「免登录启动」进入旅馆。" : availability.TrimStart());
            }
            catch (Exception ex) { InstallStatus.Text = "更新未完成 · " + ex.GetBaseException().Message; }
            finally { installing = false; Install.IsEnabled = true; }
        }
    }
}
