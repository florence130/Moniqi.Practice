using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    internal static class Program
    {
        [STAThread] public static void Main(string[] args)
        {
            var launchPractice = args.Length == 1 && args[0] == EnvironmentInstaller.LoginArgument;
            new Application().Run(new ConsoleWindow(launchPractice));
        }
    }
    public sealed class Preferences
    {
        public int theme { get; set; }
        public string alias { get; set; } = "冒险者";
        public string game { get; set; } = "";
        public string updateSource { get; set; } = "";
        public string url { get; set; } = "";
        public string launcher { get; set; } = "";
    }
    public partial class ConsoleWindow : Window
    {
        private sealed class Option
        {
            public string Id, Label;
            public Option(string id,string label){Id=id;Label=label;}
            public override string ToString()=>Label;
        }
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength=ControlContract.MaxFrameBytes };
        private readonly ControlClient client;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        private readonly Preferences settings;
        private readonly string settingsPath = Path.Combine(EnvironmentInstaller.DataPath,"settings.json");
        private Window overlay;
        private TextBlock overlayTitle;
        private StackPanel overlayRows;
        private int page;
        private DateTime nextConnect;
        private string gameConnectionError, practiceLoadFailure;
        private int connectedGamePid;
        private bool checkingGame;
        private RuntimeSnapshot current;
        private bool initialized, installing;
        private string noticeId, appearanceRuntime, appliedAlias;
        private bool appliedOutfit;
        private static readonly string[] Seats={"MT","ST","H1","H2","D1","D2","D3","D4"};
        private static readonly string[] Jobs={"骑士","武僧","战士","龙骑士","吟游诗人","白魔法师","黑魔法师","","召唤师","学者","","忍者","机工士","暗黑骑士","占星术士","武士","赤魔法师","","绝枪战士","舞者","钐镰客","贤者","蝰蛇剑士","绘灵法师"};
        private static string JobName(int id) => id>=19 && id<=42 ? Jobs[id-19] : "队员";
        public ConsoleWindow(bool launchPractice = false)
        {
            InitializeComponent();
            try { settings = json.Deserialize<Preferences>(File.ReadAllText(settingsPath)) ?? new Preferences(); } catch { settings = new Preferences(); }
            client = new ControlClient(Encode, s=>json.Deserialize<ControlResponse>(s), sharePipeBetweenPolls: true);
            Alias.Text=settings.alias; GamePath.Text=settings.game; PluginUrl.Text=settings.url; UpdateSource.Text=settings.updateSource;
            if(string.IsNullOrEmpty(GamePath.Text))try {using(var process=Process.GetProcessesByName("ffxiv_dx11").FirstOrDefault())GamePath.Text=process?.MainModule?.FileName??"";}catch(System.ComponentModel.Win32Exception){}
            initialized=true; Theme.SelectedIndex=Math.Max(0,Math.Min(2,settings.theme)); SelectPage(0);
            timer.Tick += (s, e) => Refresh();
            Loaded += async (s, e) => {
                client.Connect();
                timer.Start();
                Refresh();
                if (launchPractice) await OpenPracticeLogin();
                else await CheckUpdatesOnOpen();
            };
            Closing+=(s,e)=>{if(installing){e.Cancel=true;InstallStatus.Text="安装进行中，完成后即可关闭。";SelectPage(2);}};
            Closed+=(s,e)=>{timer.Stop();client.Dispose();overlay?.Close();Save();};
        }
        private string Encode(ControlRequest request)
        {
            // v2 servers reject unknown fields. Emit the optional name only for the advertised command.
            var writer=new JavaScriptSerializer(); var text=writer.Serialize(request);
            if(request.command==null || request.command.action=="setPresentation")return text;
            var body=(Dictionary<string,object>)writer.DeserializeObject(text);
            ((Dictionary<string,object>)body["command"]).Remove("playerAlias");return writer.Serialize(body);
        }
        private void Save()
        {
            settings.theme=Theme.SelectedIndex;settings.alias=Alias.Text.Trim();settings.game=GamePath.Text;settings.url=PluginUrl.Text;settings.updateSource=UpdateSource.Text.Trim();
            try {Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));File.WriteAllText(settingsPath,json.Serialize(settings));}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        private void Navigate(object sender,RoutedEventArgs e)=>SelectPage(int.Parse((string)((Button)sender).Tag));
        private void SelectPage(int index)
        {
            page=index; var panels=new[]{Practice,MeterPage,SetupPage};var tabs=new[]{PracticeTab,MeterTab,SetupTab};
            for(int i=0;i<3;i++){panels[i].Visibility=i==index?Visibility.Visible:Visibility.Collapsed;tabs[i].SetResourceReference(BackgroundProperty,i==index?"Accent":"Rail");tabs[i].Foreground=i==index?(Brush)FindResource("OnAccent"):Brushes.White;}
            TitleText.Text=tabs[index].Content.ToString();
        }
        private void ThemeChanged(object sender,SelectionChangedEventArgs e)
        {
            if(!initialized)return;
            var palettes=new[]{new[]{"#101D28","#172936","#12202B","#273E4E","#314B59","#EAF2F5","#ADC1CA","#61DEC4","#102C2B"},new[]{"#EEF2F1","#FFFFFF","#243C3B","#DDEBE7","#CDDBD6","#172E2C","#46605B","#116E60","#FFFFFF"},new[]{"#211C2C","#2C253A","#241B32","#41354E","#50435F","#F6EEF8","#CBBBD3","#D9ACEF","#33223C"}};
            var keys=new[]{"Canvas","Card","Rail","Soft","Line","Ink","Muted","Accent","OnAccent"};var colors=palettes[Theme.SelectedIndex];
            for(int i=0;i<keys.Length;i++)Application.Current.Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            SelectPage(page);
        }
        private static string Id(ComboBox box)=>(box.SelectedItem as Option)?.Id;
        private static void Options(ComboBox box,IEnumerable<Option> options,string preferred=null)
        {
            var items=options.ToArray(); var old=box.ItemsSource as Option[];
            if(old!=null&&old.Length==items.Length&&old.Zip(items,(a,b)=>a.Id==b.Id&&a.Label==b.Label).All(s=>s))return;
            var previous=Id(box);box.ItemsSource=items;
            box.SelectedItem=items.FirstOrDefault(i=>i.Id==previous)??items.FirstOrDefault(i=>i.Id==preferred)??items.FirstOrDefault();
        }
        private void DutyChanged(object sender,SelectionChangedEventArgs e)=>UpdatePhases();
        private void UpdatePhases()
        {
            if(Phase==null)return;
            var duty=current?.duties?.FirstOrDefault(d=>d.id==Id(Duty));
            Options(Phase,(duty?.phases??new PhaseInfo[0]).Where(p=>p.available).Select(p=>new Option(p.id,p.name)),current?.phaseId);
        }
        private void Reconnect(object sender,RoutedEventArgs e){nextConnect=DateTime.MinValue;Refresh();}
        private void Refresh()
        {
            var view=client.View;
            if (view.State != "connected" && DateTime.UtcNow >= nextConnect)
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
            var path = GamePath.Text.Trim();
            try
            {
                var pid = await Task.Run(() => GameConnection.Check(path));
                practiceLoadFailure = await Task.Run(() => PracticeLoadDiagnostic.Read(EnvironmentInstaller.DefaultProfile));
                if (path == GamePath.Text.Trim()) { connectedGamePid = pid; gameConnectionError = null; }
                else { connectedGamePid = 0; gameConnectionError = null; nextConnect = DateTime.MinValue; }
            }
            catch (Exception ex)
            {
                connectedGamePid = 0;
                gameConnectionError = ex.GetBaseException().Message;
            }
            finally { checkingGame = false; }
            if (IsLoaded) Render(client.View);
        }
        internal void Render(ControlClientView view)
        {
            current=view.Snapshot;
            bool compatibilityOnly = view.State == "connected" && current?.state == "compatibility";
            bool starting = view.State == "connected" && current?.state == "starting";
            Connection.Content=starting?"●  插件已连接 · 正在初始化练习":compatibilityOnly?"●  插件已连接 · 练习待适配":view.State=="connected"?"●  练习控制已连接":connectedGamePid!=0?"●  游戏已连接 · 只读":view.State=="connecting"?"◌  正在连接":"○  等待游戏连接";
            Options(Duty,(current?.duties??new DutyInfo[0]).Where(x=>x.available).Select(x=>new Option(x.id,x.name)),current?.dutyId);UpdatePhases();
            var jobs=current?.practiceJob?.supportedJobs??new PracticeJobOption[0];
            Options(Job,jobs.Where(j=>j.available).Select(j=>new Option(j.jobId+"/"+j.level,j.name)),current?.practiceJob?.effectiveJob+"/"+current?.practiceJob?.effectiveLevel);
            bool preparingSummoner = (current?.state == "offline" || current?.state == "ready") && Id(Duty) == "dragonsong" &&
                (Id(Job) == "27/90" || current.practiceJob?.effectiveJob == 27);
            SummonerEntryHint.Visibility = preparingSummoner ? Visibility.Visible : Visibility.Collapsed;
            if (preparingSummoner)
                SummonerEntryHint.Text = current.state == "offline"
                    ? "召唤师练习：先在旅馆换上召唤师套装，使用「宝石兽召唤」，看到宝石兽后再进入场地。"
                    : "召唤师练习需要带宝石兽进场。如果进场前没有召唤，请返回旅馆，换上召唤师套装并使用「宝石兽召唤」，再重新进入。";
            bool fixedDps = current?.capabilities?.Contains("party.fixedDpsSeats") == true;
            Options(Role,new[]{new Option("-1","按职业分配")}.Concat(Seats.Select((s,i)=>new Option(i.ToString(),s)).Skip(fixedDps ? 4 : 0)),current?.playerRoleOverride.ToString());
            bool active=current?.dutyId==Id(Duty) && !string.IsNullOrEmpty(Id(Duty)); bool ready=current?.state=="ready"; bool running=current?.state=="running" || current?.state=="paused";
            Enter.IsEnabled=view.Can("enter")&&current?.state=="offline"&&Id(Duty)!=null;Start.IsEnabled=view.Can("start")&&active&&ready&&Id(Phase)!=null;
            Jump.IsEnabled=view.Can("jump")&&active&&(ready||running)&&Id(Phase)!=null;Restart.IsEnabled=view.Can("restart")&&active&&running;Leave.IsEnabled=view.Can("leave")&&current?.state!="offline";
            SetJob.IsEnabled=view.Can("setPracticeJob")&&Id(Job)!=null;SetRole.IsEnabled=view.Can("setPlayerRole");ApplyLook.IsEnabled=view.Can("setPresentation");
            God.IsEnabled=view.Can("setInvincible");God.Content="无敌保护 · "+(current?.invincible==true?"已开启":"关闭");Autoplay.IsEnabled=view.Can("setPlayerAi");Autoplay.Content="主控 AI · "+(current?.playerAiEnabled==true?"已开启":"关闭");
            if(current!=null && !string.IsNullOrEmpty(current.playerAlias))
            {
                bool first=appearanceRuntime!=current.runtimeId;
                if(first || appliedAlias!=current.playerAlias){if(!Alias.IsKeyboardFocusWithin && (!first || string.IsNullOrEmpty(settings.alias) || settings.alias=="冒险者"))Alias.Text=current.playerAlias;appliedAlias=current.playerAlias;}
                if(first || appliedOutfit!=current.jobOutfit){Outfit.IsChecked=current.jobOutfit;appliedOutfit=current.jobOutfit;}
                appearanceRuntime=current.runtimeId;
            }
            if(current==null)appearanceRuntime=null;
            var state=current?.state;RunState.Text=current==null?(gameConnectionError??"连接后显示可选副本与阶段。首次使用请打开「安装与设置」。"):!string.IsNullOrWhiteSpace(current.blockReason)?current.blockReason:state=="offline"?"已连接，选择副本后进入场地。":state=="ready"?"场地已就绪，可以切换职业或开始练习。":state=="running"?string.Join(" · ",new[]{"练习中",Time(current.elapsed),current.playerAiEnabled?current.playerAiStatus:null}.Where(s=>!string.IsNullOrWhiteSpace(s))):state=="paused"?"本次练习已暂停。":"正在切换场地…";
            LookState.Text=current==null?"显示名用于练习名牌、小队列表与伤害统计。":!view.Can("setPresentation")&&ready&&string.IsNullOrEmpty(current.outfitStatus)?"此插件版本未提供角色外观设置。":string.Join(" · ",new[]{current.playerAlias,current.outfitStatus}.Where(s=>!string.IsNullOrEmpty(s)));
            var receipt=view.Receipts?.LastOrDefault();
            if(receipt!=null && noticeId!=receipt.commandId+receipt.status){noticeId=receipt.commandId+receipt.status;Notice.Text=receipt.status=="completed"?"操作已完成。":receipt.status=="failed"||receipt.status=="rejected"||receipt.status=="unknown"?receipt.message:"正在等待游戏确认…";}
            else if(compatibilityOnly || starting)Notice.Text="已连接 Moniqi.Practice " + current.pluginVersion + "。";
            else if(current==null && practiceLoadFailure!=null)Notice.Text=practiceLoadFailure;
            else if(receipt==null)Notice.Text=current==null?(connectedGamePid!=0?"已收到游戏进程的只读应答。副本控制等待练习插件，可在「安装与设置」检查更新。":"等待练习插件连接。"):"当前主控 · "+(JobName(current.practiceJob?.effectiveJob??0))+"    位置 · "+(current.playerRoleOverride>=0&&current.playerRoleOverride<8?Seats[current.playerRoleOverride]:"自动");
            if(page==1)DrawMeter(MeterSummary,Rows,false);
            if(overlay!=null)DrawMeter(overlayTitle,overlayRows,true);
        }
        private void Command(object sender,RoutedEventArgs e)
        {
            var action=(string)((Button)sender).Tag;
            var command=new ControlCommand {action=action,dutyId=Id(Duty)??"",phaseId=Id(Phase)??""};
            if(action=="setPracticeJob"){var j=Id(Job)?.Split('/');if(j==null)return;command.playerJob=int.Parse(j[0]);command.playerLevel=int.Parse(j[1]);}
            if(action=="setPlayerRole")command.role=int.Parse(Id(Role));
            if(action=="setPresentation"){command.playerAlias=Alias.Text;command.enabled=Outfit.IsChecked==true;Save();}
            if(action=="setInvincible")command.enabled=current?.invincible!=true;
            if(action=="setPlayerAi")command.enabled=current?.playerAiEnabled!=true;
            if(client.Submit(command)==null)Notice.Text="状态已变化，请待游戏就绪后重试。";
            Refresh();
        }
        private static string Time(float t)=>TimeSpan.FromSeconds(Math.Max(0,t)).ToString(@"mm\:ss",CultureInfo.InvariantCulture);
        private void DrawMeter(TextBlock title,StackPanel rows,bool compact)
        {
            var meter=current?.damageMeter;var data=meter?.rows??new DamageMeterRow[0];rows.Children.Clear();
            if(data.Length==0){title.Text=current==null?"等待游戏连接":meter==null?"当前插件未提供伤害统计":"等待首次有效伤害";return;}
            bool timed=meter.seconds>0;var total=data.Sum(r=>r.damage);
            title.Text=(string.IsNullOrEmpty(meter.phase)?"本段":meter.phase)+"   "+Time(meter.seconds)+(meter.finished?"  ·  已结束":"")+"\n"+(timed?(total/meter.seconds).ToString("N0"):"—")+"  队伍 DPS";
            foreach(var row in data)
            {
                string label=row.role==8?"极限技":row.player?(string.IsNullOrWhiteSpace(current.playerAlias)?"冒险者":current.playerAlias)+" · "+JobName(row.job):JobName(row.job);
                var grid=new Grid {Margin=new Thickness(0,6,0,1),MinHeight=27};grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
                var name=new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};grid.Children.Add(name);
                var numbers=new TextBlock {Text=(compact?"":row.damage.ToString("N0")+" 总伤     ")+(timed?(row.damage/meter.seconds).ToString("N0"):"—")+" DPS",VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(numbers,1);grid.Children.Add(numbers);rows.Children.Add(grid);
                var bar=new ProgressBar {Minimum=0,Maximum=Math.Max(1,data[0].damage),Value=row.damage,Height=compact?3:5,BorderThickness=new Thickness(0)};bar.SetResourceReference(BackgroundProperty,"Soft");bar.SetResourceReference(ForegroundProperty,"Accent");rows.Children.Add(bar);
            }
        }
        private void ShowOverlay(object sender,RoutedEventArgs e)
        {
            if(overlay!=null){overlay.Activate();return;}
            overlayTitle=new TextBlock {FontSize=16,FontWeight=FontWeights.SemiBold};overlayRows=new StackPanel();
            var stack=new StackPanel {Margin=new Thickness(14,9,14,14)};stack.Children.Add(overlayTitle);stack.Children.Add(overlayRows);
            overlay=new Window {Title="小队 DPS",Topmost=true,Width=310,MinWidth=220,MaxHeight=600,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.CanResizeWithGrip,ShowInTaskbar=false,ShowActivated=false,Content=new ScrollViewer {Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},FontFamily=FontFamily};
            overlay.SetResourceReference(BackgroundProperty,"Card");overlay.SetResourceReference(ForegroundProperty,"Ink");overlay.Closed+=(s,a)=>overlay=null;DrawMeter(overlayTitle,overlayRows,true);overlay.Show();
        }
        private void BrowseGame(object sender,RoutedEventArgs e)
        {var d=new OpenFileDialog {Filter="国服游戏客户端|ffxiv_dx11.exe",CheckFileExists=true};if(d.ShowDialog(this)==true){GamePath.Text=d.FileName; Save();}}
        private void CreateLoginShortcut(object sender,RoutedEventArgs e)
        {
            try
            {
                var installer=new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,Path.Combine(EnvironmentInstaller.DataPath,"downloads"),AppDomain.CurrentDomain.BaseDirectory,ReleaseInfo.Read());
                var launcher=installer.LauncherPath;
                var save = new SaveFileDialog {Title="保存练习登录入口",FileName="国服副本练习.lnk",Filter="Windows 快捷方式|*.lnk",InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)};
                if(save.ShowDialog(this)!=true)return;
                EnvironmentInstaller.MakeShortcut(EnvironmentInstaller.DefaultProfile,save.FileName);
                settings.launcher=launcher;Save();
                InstallStatus.Text="已创建练习入口。双击该快捷方式，首次登录时启用卫月并选择游戏目录。";
            }
            catch(Exception ex){InstallStatus.Text=ex.GetBaseException().Message;}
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
            InstallStatus.Text = "登录前正在检查游戏和练习组件…";
            var progress = new Progress<string>(text => InstallStatus.Text = text);
            try
            {
                var start = await Task.Run(() => {
                    var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,
                        Path.Combine(EnvironmentInstaller.DataPath, "downloads"), AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
                    return installer.PreparePracticeLogin(game, source, zipOverride, progress);
                });
                using (Process.Start(start)) { }
                InstallStatus.Text = "练习组件已就绪。请在国服启动器中登录。";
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
        private void OpenLauncher(object sender,RoutedEventArgs e)
        {try{Clipboard.SetText("https://ottercorp.github.io/");InstallStatus.Text="已复制国服启动器官网地址。";}catch(System.Runtime.InteropServices.ExternalException){InstallStatus.Text="国服启动器官网 https://ottercorp.github.io/";}}
        private async Task CheckUpdatesOnOpen()
        {
            var path = GamePath.Text.Trim();
            if (!File.Exists(path)) return;
            var source = UpdateSource.Text.Trim();
            bool looks = InstallLooks.IsChecked == true;
            InstallStatus.Text = "正在检查适配当前游戏的组件…";
            string message;
            try
            {
                message = await Task.Run(() => {
                    var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,
                        Path.Combine(EnvironmentInstaller.DataPath, "downloads"), AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
                    return installer.CheckAvailable(path, source, looks);
                });
            }
            catch (Exception ex) { message = "自动检查未完成 · " + ex.GetBaseException().Message; }
            if (IsLoaded && !manualUpdateStarted && path == GamePath.Text.Trim() && source == UpdateSource.Text.Trim() && looks == (InstallLooks.IsChecked == true))
                InstallStatus.Text = message;
        }
        private bool manualUpdateStarted;
        private async void InstallClicked(object sender,RoutedEventArgs e)
        {
            if(installing)return;manualUpdateStarted=true;installing=true;Install.IsEnabled=false;Save();var path=GamePath.Text.Trim();var url=PluginUrl.Text.Trim();var looks=InstallLooks.IsChecked==true;var source=UpdateSource.Text;
            var progress=new Progress<string>(text=>InstallStatus.Text=text);
            try
            {
                var installer=new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,Path.Combine(EnvironmentInstaller.DataPath,"downloads"),AppDomain.CurrentDomain.BaseDirectory,ReleaseInfo.Read());
                var ready = await Task.Run(()=>installer.CheckAndUpdate(path,source,url,looks,progress));
                nextConnect = DateTime.MinValue;
                if (!ready)
                {
                    var version = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "ffxivgame.ver")).Trim();
                    InstallStatus.Text = "当前更新源没有适配游戏 " + version + " 的练习包。" + (looks ? "职业装组件已检查。" : "");
                    return;
                }
                var availability = EnvironmentInstaller.ReadInstalledRelease(EnvironmentInstaller.DefaultProfile)?.PracticeAvailability;
                var launcher=installer.LauncherPath;
                settings.launcher=launcher;Save();
                var desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"国服副本练习.lnk");
                if(!EnvironmentInstaller.MakeShortcut(EnvironmentInstaller.DefaultProfile,desktop,true)){InstallStatus.Text="组件已就位。请点击「打开练习登录」或另存练习入口。" + availability;return;}
                InstallStatus.Text = "练习组件已安装。" + (string.IsNullOrEmpty(availability) ? "使用桌面「国服副本练习」登录后，控制台会显示实际连接状态。" : availability.TrimStart());
            }
            catch(Exception ex){InstallStatus.Text="更新未完成 · "+ex.GetBaseException().Message;}
            finally{installing=false;Install.IsEnabled=true;}
        }
    }
}
