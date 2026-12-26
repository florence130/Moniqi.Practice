using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Starlit.Hall;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class GameHallPage : UserControl
    {
        private GameConnection.Instance target;
        private HallState state;
        private bool stopped,changing,polling;
        private string localError="";
        private string lastTableAlias;
        private DateTime localUntil,copiedUntil;
        private readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
        private readonly CancellationTokenSource stop=new CancellationTokenSource();
        private readonly TextBlock[,] cells=new TextBlock[4,7];
        private readonly Border[] bands=new Border[4];

        internal System.Action PageChanged;
        internal bool InLab => Lab.Visibility==Visibility.Visible;
        internal bool CardsActive => changing || state?.Busy==true;
        internal bool CardsConfirmed => state!=null && !CardsActive;
        private void PickGame(object sender,RoutedEventArgs e) => SelectLab(sender==LabTab);
        internal void SelectLab(bool lab)
        {
            if (lab && (!HallFeatures.ActionLabEnabled || CardsActive) || changing || Lab.Pending) return;
            var changed=lab!=InLab;
            Lab.Visibility=Show(lab);
            Cards.Visibility=Show(!lab);
            if (!lab) Lab.Detach();
            foreach(var button in new[]{LabTab,CardsTab})
            {
                bool active=(button==LabTab)==lab;
                button.SetResourceReference(BackgroundProperty,active?"AccentSoft":"Card");
                button.SetResourceReference(ForegroundProperty,active?"Gold":"InkSecondary");
                button.SetResourceReference(BorderBrushProperty,active?"Accent":"Line");
            }
            if (changed) PageChanged?.Invoke();
        }
        private static Visibility Show(bool visible)=>visible?Visibility.Visible:Visibility.Collapsed;
        private static string Signed(int score)=>score.ToString("+0;-0;0");
        private static string Metric(int n)=>n==0?"—":n.ToString();
        private static bool Same(GameConnection.Instance a,GameConnection.Instance b)=>a==b || a!=null && b!=null && a.Id==b.Id && a.Started==b.Started;
        public GameHallPage()
        {
            InitializeComponent();
            GameTabs.Visibility=Show(HallFeatures.ActionLabEnabled);
            var headers=new[]{"座位","牌手","身份","状态","余牌","本局","累计"};
            for(int i=0;i<4;i++)
            {
                var row=new Grid();
                foreach(double weight in new[]{.90,2.65,1.0,1.40,.85,1.05,1.12})row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(weight,GridUnitType.Star) });
                for(int col=0;col<7;col++)
                {
                    var cell=new TextBlock {Text=i==0?headers[col]:"—",VerticalAlignment=VerticalAlignment.Center,FontSize=i==0?12:13,
                        TextAlignment=col>=4?TextAlignment.Right:TextAlignment.Left,TextWrapping=TextWrapping.NoWrap,
                        Margin=new Thickness(4,0,4,0),TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=col==6 && i>0?FontWeights.SemiBold:FontWeights.Normal};
                    cell.SetResourceReference(ForegroundProperty,i==0?"Muted":"InkSecondary");
                    cells[i,col]=cell;Grid.SetColumn(cell,col);row.Children.Add(cell);
                }
                var band=new Border {Child=row,Padding=new Thickness(9,i==0?7:10,9,i==0?7:10),CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,1)};
                bands[i]=band;Rows.Children.Add(band);
            }
            bands[0].SetResourceReference(BackgroundProperty,"CardAlt");
            Paint(null);
            SelectLab(false);
        }
        internal void Target(GameConnection.Instance next)
        {
            if(Same(target,next))return;
            Lab.Detach();
            target=next;localError="";lastTableAlias=null;copiedUntil=DateTime.MinValue;Invite.Clear();VirtualIp.Clear();Paint(null);
        }
        internal void Stop(){ stopped=true;stop.Cancel();Lab.Detach();state=null;Invite.Clear();VirtualIp.Clear(); }
        internal void Poll()
        {
            if(stopped || changing || polling || !IsVisible)return;
            if(target==null){Paint(null);return;}
            _=Exchange(new HallCommand(),true);
        }
        private static async Task<HallState> Send(GameConnection.Instance game,HallCommand request,CancellationToken stopToken)
        {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(stopToken))
            using(var pipe=new NamedPipeClientStream(".",HallProtocol.Pipe(game.Id),PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification))
            using(deadline.Token.Register(pipe.Dispose))
            {
                deadline.CancelAfter(2800);
                var token=deadline.Token;
                await pipe.ConnectAsync(520,token).ConfigureAwait(false);
                if(!GameConnection.OwnsPipe(pipe,game))throw new IOException();
                var json=new JavaScriptSerializer {MaxJsonLength=HallProtocol.Limit,RecursionLimit=8};
                await HallProtocol.Write(pipe,json.Serialize(request),token).ConfigureAwait(false);
                var result=json.Deserialize<HallState>(await HallProtocol.Read(pipe,token).ConfigureAwait(false));
                if(result==null || result.Seats==null || result.Seats.Length>3 || !GameConnection.OwnsPipe(pipe,game))throw new InvalidDataException();
                return result;
            }
        }
        private async Task Exchange(HallCommand request,bool poll)
        {
            var game=target;
            if(game==null || stopped)return;
            if(poll)polling=true;else { changing=true;localError="";ContentRoot.IsEnabled=false; }
            try
            {
                await gate.WaitAsync(stop.Token);
                try
                {
                    if(stopped || !Same(target,game) || !poll && state?.Session!=request.Session)return;
                    var result=await Task.Run(()=>Send(game,request,stop.Token));
                    if(!Same(target,game) || stopped)return;
                    if(!poll && !string.IsNullOrEmpty(result.Error))LocalError(result.Error);
                    if(result.Busy && state?.Busy!=true)Invite.Clear();
                    Paint(result);
                }
                finally{gate.Release();}
            }
            catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is TimeoutException || e is ArgumentException || e is InvalidOperationException || e is OperationCanceledException)
            {
                if(stopped || !Same(target,game))return;
                if(!poll)LocalError("还没有收到游戏确认。请先查看牌桌状态，再决定是否重试。");
                Paint(null);
            }
            finally
            {
                if(poll)polling=false;else {changing=false;ContentRoot.IsEnabled=true;}
            }
        }
        private void LocalError(string error)
        {
            localError=error;localUntil=DateTime.UtcNow.AddSeconds(6);
            Alert.Text=error;AlertBox.Visibility=Visibility.Visible;
        }
        private void Paint(HallState current)
        {
            bool changedTable=state?.Session!=current?.Session;
            state=current;
            LabTab.IsEnabled=HallFeatures.ActionLabEnabled && current?.Busy!=true;
            if(current?.Busy==true && InLab)
            {
                Lab.Detach();
                SelectLab(false);
            }

            bool open=current?.Busy==true,canEnter=current?.CanEnter==true;
            if(current!=null && lastTableAlias!=current.SavedNickname && !Nickname.IsKeyboardFocusWithin)
                Nickname.Text=lastTableAlias=current.SavedNickname??"";
            if(changedTable || !open)Stay(null,null);
            Phase.Text=current?.Phase??"等待连接";
            Status.Text=current?.Status??(target==null?"请用橙月登录并进入旅馆。多开时请在右上角选择客户端。":"请确认游戏已加载带有游戏大厅的橙月版塔塔露帮手。");
            Alert.Text=localError.Length>0 && DateTime.UtcNow<localUntil?localError:current?.Error??"";
            AlertBox.Visibility=Show(!string.IsNullOrEmpty(Alert.Text));
            Solo.Visibility=NetworkPane.Visibility=Show(!open);Controls.Visibility=Show(open);
            Solo.IsEnabled=canEnter;
            Host.IsEnabled=Join.IsEnabled=canEnter && current.Network==HallProtocol.KeyPrefix;
            if(canEnter && current.Network!=HallProtocol.KeyPrefix)Status.Text="请更新游戏插件并重启游戏，再使用牌桌密钥联机。";
            Seat.Visibility=Show(current?.CanSeat==true);Start.Visibility=Show(current?.CanStart==true);Next.Visibility=Show(current?.CanNext==true);
            View.IsEnabled=Wide.IsEnabled=current?.CanView==true;Leave.IsEnabled=current?.CanLeave==true;
            CopyInvite.Visibility=Show(ValidInvite(current?.Invite));
            CopyInvite.Content=DateTime.UtcNow<copiedUntil?"已复制":"复制牌桌密钥";
            Leave.Content=current?.Phase=="连接中"?"取消连接":current?.Mode=="联机 · 房主"?"解散牌桌":"离开牌室";
            RoundNo.Text=Metric(current?.Number??0);Bid.Text=Metric(current?.Bid??0);Factor.Text=current?.Factor>0?"×"+current.Factor:"—";
            Bonus.Text=current?.Bonus??"";
            for(int i=1;i<=3;i++)
            {
                var seat=current?.Seats.ElementAtOrDefault(i-1);
                string place=i==1?"自己":i==2?"右席":"左席";
                string name=seat==null?"—":seat.Name+(string.IsNullOrEmpty(seat.Kind) || seat.Kind=="本人"?"":" · "+seat.Kind);
                var values=new[]{place,name,seat?.Role??"—",seat?.State??"—",seat?.Remaining>=0?seat.Remaining.ToString():"—",
                    current?.Settled==true && seat!=null?Signed(seat.Points):"—",seat!=null && current.Number>0?Signed(seat.Total):"—"};
                bool active=seat?.Active==true;
                if(active)bands[i].SetResourceReference(BackgroundProperty,"AccentSoft");else bands[i].Background=Brushes.Transparent;
                for(int col=0;col<7;col++)
                {
                    var cell=cells[i,col];cell.Text=values[col];cell.ToolTip=values[col];
                    var color=active && (col==0 || col==3) || col==2 && seat?.Role=="地主"?"Gold":col>=5 && values[col].StartsWith("-")?"DangerInk":col==1 || col==6?"Ink":"InkSecondary";
                    cell.SetResourceReference(ForegroundProperty,color);
                }
            }
            ScoreNote.Text=open?"当前行动席已高亮。炸弹、王炸、春天或反春会翻倍，累计分保留到离场。":"开桌后显示三位牌手的身份、余牌和得分。计分只在本次牌局中有效。";
        }
        private static bool ValidInvite(string text)=>RoomLanKey.TryDecode(text,HallProtocol.KeyPrefix,out _,out _,out _) ||
            text?.Length==HallProtocol.InviteLength && text.StartsWith(HallProtocol.InvitePrefix,StringComparison.OrdinalIgnoreCase);
        private void CopyCode(object sender,RoutedEventArgs e)
        {
            if(!ValidInvite(state?.Invite))return;
            try{Clipboard.SetText(state.Invite);copiedUntil=DateTime.UtcNow.AddSeconds(2);CopyInvite.Content="已复制";}
            catch(System.Runtime.InteropServices.ExternalException){LocalError("剪贴板正忙，请稍后再试。");}
        }
        private void Stay(object sender,RoutedEventArgs e){Confirmation.Visibility=Visibility.Collapsed;ControlsRow.Visibility=Visibility.Visible;}
        private void ConfirmLeave(object sender,RoutedEventArgs e)
        {
            LeaveText.Text=state?.Mode=="联机 · 房主"?"解散后所有牌友都会离场，确定继续吗？":"确定离开牌室并返回旅馆吗？";
            ControlsRow.Visibility=Visibility.Collapsed;Confirmation.Visibility=Visibility.Visible;
        }
        private async void Action(object sender,RoutedEventArgs e)
        {
            if(InLab || Lab.Pending || state==null || changing || stopped || !(sender is Button button))return;
            string op=(string)button.Tag;
            var request=new HallCommand {Operation=op,Session=state.Session};
            if(op=="host" || op=="join")
            {
                if(!state.CanEnter || state.Network!=HallProtocol.KeyPrefix)return;
                request.Nickname=Nickname.Text.Trim();
                if(op=="join")
                {
                    request.Invite=Invite.Password.Trim();
                    if(!ValidInvite(request.Invite))
                    {
                        LocalError("请粘贴房主在游戏大厅复制的完整牌桌密钥。小队密钥和 UU 房间 ID 不能用于加入牌桌。");
                        Invite.Focus();Invite.SelectAll();return;
                    }
                }
                else
                {
                    if(!RoomLan.TryHost(VirtualIp.Text,out var ip))
                    {
                        LocalError(RoomGuide.InvalidAddress);VirtualIp.Focus();return;
                    }
                    request.Address=ip.ToString();request.FillSeat=FillSeat.IsChecked==true;
                }
            }
            if(op=="leave")Stay(null,null);
            await Exchange(request,false);
        }
    }
}
