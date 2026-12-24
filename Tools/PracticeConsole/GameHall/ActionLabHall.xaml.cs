using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    public partial class ActionLabHall : UserControl
    {
        private readonly ActionLabLaunch launch=new ActionLabLaunch();
        private ControlClient owner;
        private ControlClientView shown;
        private string block;
        private string mode="drill";
        private bool followingMode;
        internal bool Pending=>launch.Pending;
        internal Func<string> CheckTarget;

        public ActionLabHall()
        {
            InitializeComponent();
            IsVisibleChanged+=(s,e)=>{if(!IsVisible)Detach();};
            Paint();
        }

        private void ModeChanged(object sender,RoutedEventArgs e)
        {
            if(followingMode || Pending || !(sender is RadioButton radio))return;
            mode=(string)radio.Tag;
            launch.Cancel();
            if(Goal!=null)Paint();
        }
        private void StartLab(object sender,RoutedEventArgs e)
        {
            if(Pending || owner==null || !Launch.IsEnabled)return;
            block=CheckTarget?.Invoke();
            if(string.IsNullOrEmpty(block))launch.Begin(owner,shown,mode,DateTime.UtcNow);
            Paint();
        }

        internal void Detach()
        {
            owner=null;
            shown=null;
            block=null;
            launch.Cancel();
            Paint();
        }
        internal void Refresh(ControlClient client,string problem)
        {
            if(!ReferenceEquals(owner,client))Detach();
            owner=client;
            shown=client?.View;
            block=problem;
            if(!string.IsNullOrEmpty(block))
            {
                if(Pending)launch.Cancel("连接或牌室状态已变化，请确认游戏内状态。");
            }
            else launch.Observe(client,shown,DateTime.UtcNow);
            Paint();
        }
        private void Paint()
        {
            var view=shown;
            var s=view?.Snapshot;
            var reason=string.IsNullOrEmpty(block)?ActionLabLaunch.Block(view,mode):block;
            bool running=s?.dutyId=="actionlab" && (s.state=="running" || s.state=="paused");
            if(running && !Pending && mode!=s.phaseId && (s.phaseId=="drill" || s.phaseId=="duel" || s.phaseId=="crossfire" || s.phaseId=="rogue"))
            {
                mode=s.phaseId;
                followingMode=true;
                try { (mode=="duel"?Duel:mode=="crossfire"?Crossfire:mode=="rogue"?Rogue:Drill).IsChecked=true; }
                finally { followingMode=false; }
            }
            Launch.Content=Pending?"正在准备…":running?s.dutyComplete?"本轮完成":"已在场内":s?.state=="ready" && s.dutyId=="actionlab"?"开始练习":"进入练习场";
            Modes.IsEnabled=!Pending && !running;
            Launch.IsEnabled=!Pending && reason==null;
            var job=s?.practiceJob;
            var label=job?.supportedJobs?.FirstOrDefault(p=>p!=null && p.jobId==job.effectiveJob && p.level==90)?.name;
            if(label?.EndsWith(" 90",StringComparison.Ordinal)==true)label=label.Substring(0,label.Length-3);
            Profile.Text=(!string.IsNullOrEmpty(label) && job.effectiveLevel==100?label+"  Lv.100":"100 级战斗职业")+"   ·   装等 735 基准配装";
            var current=running?s.phaseId:mode;
            string title=current=="duel"?"单人对练":current=="crossfire"?"双敌夹击":current=="rogue"?"肉鸽冒险":"自由练招";
            Progression.Text=current=="rogue"?"在游戏内的冒险面板选择祝福、查看下场敌人。前三场胜利可选遗物，3 枚代币刷新，20 枚加购。":
                "输入 /tataruhelper 打开局内强化。开局有一点，每命中四次再得一点。学会的新月岛技能会放进游戏热键栏。";
            Goal.Text=current=="duel"?"练习目标   ·   在直刺读条将满时闪步，随后用职业攻击反击。":
                current=="crossfire"?"练习目标   ·   先引导落焰，再横向闪步，转向两名对手打出穿透反击。":
                current=="rogue"?"冒险目标   ·   连赢四场。生命和复唱跨场保留，选择奖励期间暂停计时。":
                "练习目标   ·   先学魔彗星，再命中四次，将它进化为陨石。";
            Status.Text=Pending?launch.Message:running?title+"   ·   "+reason:
                !string.IsNullOrEmpty(launch.Message)?launch.Message:reason??"旅馆与职业已就绪，点击上方按钮开始「"+title+"」。";
            Indicator.Fill=running || Launch.IsEnabled?new SolidColorBrush(Color.FromRgb(82,202,165)):
                new SolidColorBrush(Color.FromRgb(148,161,181));
        }
    }
}

