using System.Linq;
using System.Security.Cryptography;
using Moniqi.Control.Protocol;
using Starlit.Hall;
using Starlit.Online;
using Starlit.World;

namespace Starlit.Stage;

internal sealed partial class CardRoomController
{
    private readonly HallServer hall = new();
    private CardRoom? network;
    private TableView? presented;
    private int pendingRevision;
    private string session=Guid.NewGuid().ToString("N"),hallError="",hallInfo="";
    private long feedbackUntil;
    private bool Problem(string message)
    {
        hallError=message;hallInfo="";feedbackUntil=Environment.TickCount64+12000;Say(message);return false;
    }
    private void Disconnect()
    {
        var old=network;network=null;presented=null;pendingRevision=0;old?.Dispose();
    }
    private void AdvanceNetwork(float delta)
    {
        var room=network;if(room==null)return;
        room.Pump(delta);
        if(room.Failure.Length!=0)
        {
            if(room.Failure=="房主已解散牌桌。")
            {
                hallError="";hallInfo=room.Failure;feedbackUntil=Environment.TickCount64+9000;Say(hallInfo);
            }
            else Problem(room.Failure);
            Leave();return;
        }
        if(!room.Connected)return;
        if(Visit?.Phase==VisitPhase.Idle)Begin();
        if(table.Online && !ReferenceEquals(presented,room.View))PresentOnline();
    }
    private void ReadySeat()
    {
        var room=network!;
        if(table.Place==Place.Ready)table.TakeNetworkSeat(room.IsHost);
        else table.Reopen();
        if(room.View?.Game==null)room.Submit(new("ready"));
        PresentOnline();
    }
    private void PresentOnline()
    {
        if(network is not {View:{ } view} room || !table.Online)return;
        int before=table.Round?.Revision??0;
        presented=view;
        if((view.Game?.Revision??0)>pendingRevision || room.Notice.Length>0)pendingRevision=0;
        string wait=view.Game!=null?"":!view.Players[0].Ready?"正在确认入座…":room.CanStart?"牌友已就座　请在大厅发牌":room.IsHost?"已入座　等待牌友准备":"已准备　等待房主发牌";
        table.NetworkState(view.Players.Select(p=>p.Name).ToArray(),wait,view.Game);
        if(room.Notice.Length>0 && pendingRevision==0)table.Inform(room.Notice);
        if((table.Round?.Revision??0)!=before){hover=-1;ReportAction();}
        Refresh();
    }
    private bool OnlineAction(Command cmd)
    {
        if(!table.Online || cmd.Op is not (Op.Bid or Op.Play or Op.Pass or Op.Next))return false;
        if(network is not {Connected:true} room || !table.Live || table.Round is not {} r || pendingRevision!=0)return true;
        Request? request=cmd.Op switch
        {
            Op.Bid when r.Step==Step.Bidding && r.IsHumanTurn && (cmd.Value==0 || cmd.Value>r.Bid && cmd.Value<=3)=>new("bid",r.Revision,cmd.Value),
            Op.Play when table.CanPlay=>new("play",r.Revision,Cards:table.Selected),
            Op.Pass when table.MyPlay && r.CanPass=>new("pass",r.Revision),
            Op.Next when room.CanNext=>new("next",r.Revision),
            _=>null
        };
        // Invalid plays are explained by the same feedback as the local table.
        if(request==null)return false;
        table.EndDrag();
        if(room.Submit(request))
        {
            if(room.IsHost)PresentOnline();
            else{pendingRevision=r.Revision;table.Inform("正在确认操作…");}
        }
        else table.Inform("轮次已经变化，请重试");
        Refresh();return true;
    }
    private HallState HandleHall(HallCommand request)
    {
        var state=Status();
        if(request.Operation=="status")return state;
        if(request.Session!=session){state.Error="牌室已切换，请确认当前牌桌。";return state;}
        switch(request.Operation)
        {
            case "solo" when state.CanEnter:
                if(Prepare())Begin();
                break;
            case "host" or "join" when state.CanEnter:
                string name=request.Nickname.Trim();if(name.Length==0)name="牌友"+RandomNumberGenerator.GetInt32(1000,10000);
                string code=request.Operation=="host"?"":request.Invite.Trim();
                if(!Names.Valid(name)){state.Error="昵称限 1 至 8 个汉字、字母、数字或短横线。";return state;}
                if(request.Operation=="host" && !RoomLan.TryHost(request.Address,out _)){state.Error=RoomGuide.InvalidAddress;return state;}
                if(request.Operation=="join" && !HallLanLink.ValidCode(code)){state.Error="请粘贴房主在游戏大厅复制的牌桌密钥。";return state;}
                if(Prepare())
                {
                    network=new(request.Address.Trim(),code,name,request.FillSeat);
                    network.Gesture += (index, avatar) => (index == Round.Left ? left : right).Accept(avatar, Environment.TickCount64);
                    if(AnoMech.Plugin.Config.SavedTableAlias!=name)
                    {
                        var previous=AnoMech.Plugin.Config.SavedTableAlias;
                        AnoMech.Plugin.Config.SavedTableAlias=name;
                        try{AnoMech.Plugin.Config.Save();}
                        catch(Exception ex)
                        {
                            AnoMech.Plugin.Config.SavedTableAlias=previous;
                            Trace($"Table alias save failed ({ex.GetType().Name})");
                            Say("本次牌桌昵称已生效，保存失败，下次进桌时请重新填写。");
                        }
                    }
                }
                break;
            case "seat" when state.CanSeat: Seat();break;
            case "start" when state.CanStart:
                if(network!.Submit(new("start")))PresentOnline();
                break;
            case "next" when state.CanNext: Submit(new(Op.Next));break;
            case "leave" when state.CanLeave: Leave();break;
            case "portrait" when state.CanView && placed && player!=null: camera?.Portrait();break;
            case "view" or "wide" when state.CanView: camera?.Frame(player!=null,request.Operation=="wide");break;
            default:state.Error="当前阶段不能执行该操作，请确认牌桌状态。";return state;
        }
        return Status();
    }

    private HallState Status()
    {
        var busy = Busy;
        var blocked = busy ? string.Empty : EntryProblem();
        var arrived = Visit is { Phase: VisitPhase.Present, Owns: true } && actorsReady && models?.LoadedKey("table") == true;
        var seated = arrived && player != null && placed && !resuming;
        var leaving = Visit?.Phase == VisitPhase.Leaving || table.Place == Place.Leaving;
        var showFeedback = Environment.TickCount64 < feedbackUntil;
        var (phase, message) = DescribeTable(busy, leaving, arrived, seated, blocked);
        if (!busy && showFeedback && hallInfo.Length != 0) message = hallInfo;
        if (!leaving && network?.NetworkHint is { } hint) message += " " + hint;
        var state = new HallState
        {
            Session = session,
            Version = typeof(CardRoomController).Assembly.GetName().Version!.ToString(),
            Network = HallProtocol.KeyPrefix,
            SavedNickname = AnoMech.Plugin.Config.SavedTableAlias,
            CanEnter = !busy && blocked.Length == 0,
            Busy = busy,
            CanSeat = arrived && player == null && (table.Place == Place.Ready || resuming),
            CanView = arrived,
            CanStart = seated && network?.CanStart == true,
            CanNext = seated && table.Live && table.Round?.Step == Step.Finished && table.CanNext,
            CanLeave = busy && !leaving,
            Invite = network is { Connected: true } room ? room.Code : "",
            Mode = TableMode(busy, leaving),
            Phase = phase,
            Status = message,
            Error = showFeedback ? hallError : ""
        };
        if (busy && !leaving) Scoreboard.Fill(state, table, network?.View, network != null);
        return state;
    }

    private string TableMode(bool busy, bool leaving)
    {
        if (!busy) return "未开桌";
        if (leaving) return "正在离场";
        return network switch { null => "单人练习", { IsHost: true } => "联机 · 房主", _ => "联机 · 牌友" };
    }

    private (string Phase, string Message) DescribeTable(bool busy, bool leaving, bool arrived, bool seated, string blocked)
    {
        if (!busy) return ("待入场", blocked.Length == 0 ? "在旅馆客房开桌，进入牌室后点击桌面入座。" : blocked);
        if (leaving) return ("正在离场", "正在返回旅馆。");
        if (network is { Connected: false }) return ("连接中", network.Status);
        if (!arrived) return ("正在入场", "正在布置牌桌和座位…");
        if (resuming) return ("暂时离座", "已暂时离座，点击牌桌继续。");
        if (!seated) return ("待入座", player == null ? "点击游戏里的牌桌或在此入座。" : "正在入座…");
        if (table.Round is not { } round) return ("等待发牌", network?.Status ?? "正在发牌…");
        if (round.Step == Step.Finished)
        {
            var outcome = round.Won(0) ? "本局胜利" : "本局落败";
            return ("已结算", outcome + (table.CanNext ? "，可以再来一局。" : "，等待房主继续。"));
        }
        var action = round.Step == Step.Bidding ? "叫分" : "出牌";
        var turn = round.Turn == 0 ? "轮到你" : table.SeatName(round.Turn) + "正在";
        return (action, turn + action + "。");
    }
}
