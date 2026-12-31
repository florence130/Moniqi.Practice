using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using AnoMech.Core;
using Lumina.Excel.Sheets;
using Starlit.World;
using Host = AnoMech.Plugin;
using RoomVisit = Starlit.Practice.Visit;

namespace Starlit.Stage;

internal sealed partial class CardRoomController(Host plugin) : IDisposable
{
    private readonly ConcurrentQueue<string> pending = new();
    private readonly TableSession table = new(RandomNumberGenerator.GetInt32);
    private RoomVisit? Visit;
    internal bool Busy => Visit != null || network != null;
    internal void Enqueue(string command) => pending.Enqueue(command.Trim());
    private RoomViewpoint? camera;
    private WorldModels? models;
    private TableFeedback feedback = new();
    private TableAudio? audio;
    private WorldLabels? labels;
    private RoomPlates? plates;
    private ChairPose? player;
    private TableLayout layout = new(null);
    private readonly TableDaylight daylight = new();
    private SceneFrame? scene;
    private readonly HandSweep projectedHand=new();
    private Vector2? previousPointer;
    private int[]? projectedCards;
    private HandSweep? sweep;
    private int hover=-1;
    private bool disposed, resuming, reported, initialView, placed, actorsReady;
    private float enteredFor, frameFor, seatedFor, poseFor;
    private VisitPhase lastPhase;
    private (int Generation,ulong Selection,int Hover,string Notice,Place Place,Layer Layer,bool Folded) visible;
    private RoomSpec Room => layout.Room;
    private static void Say(string message) => Host.ChatGui.Print("[塔塔露帮手 · 斗地主] "+message);
    private static void Trace(string text) => DiagnosticLog.Info("[GameHall] " + text);
    private string EntryProblem()
    {
        if (!Host.ClientState.IsLoggedIn || Host.ObjectTable.LocalPlayer == null) return "请先登录并进入旅馆客房。";
        if (Host.Multiplayer.InSession) return "请先离开联机练习房间。";
        if (plugin.Controls?.CanVisitCardRoom != true) return "请等待当前练习结束并恢复角色状态。";
        return RoomVisit.EntryProblem(Host.Game);
    }
    private bool Prepare()
    {
        if (Busy) return false;
        if (EntryProblem() is { Length: > 0 } why) return Problem(why);
        var z=Host.DataManager.GetExcelSheet<TerritoryType>().GetRow(Room.Territory);
        var chair=Host.DataManager.GetExcelSheet<Emote>().GetRow(50);
        if(z.ContentFinderCondition.RowId!=262 || z.ContentFinderCondition.Value.Content.RowId!=57 ||
           chair.EmoteMode.RowId!=2 || chair.EmoteMode.Value.ConditionMode!=11 || chair.ActionTimeline[0].RowId!=643 ||
           Host.DataManager.GetExcelSheet<ActionTimeline>().GetRow(643).Key.ToString()!="emote/sit" ||
           CardRoomDesign.RequiredModels.Any(model=>!Host.DataManager.FileExists(Prop.GamePath(model))))
            return Problem("当前客户端缺少牌室场景资源，已取消入场。");
        Visit = new RoomVisit(Host.Game);
        session=Guid.NewGuid().ToString("N");hallError=hallInfo="";
        return true;
    }
    private void Begin()
    {
        if(Visit?.Phase!=VisitPhase.Idle)return;
        table.Input(new(Op.Enter)); enteredFor=0; lastPhase=VisitPhase.Idle;
        layout = new(network?.View);
        Visit.Enter(Room,table.RoomSeed);
        Trace($"request {(network==null?"solo":"network")} visit. territory=662; duty sync off");
    }
    private void CreateRoom(RoomVisit visit)
    {
        camera=new(Room.Origin,layout);
        models=new(Room.Origin,layout); labels=new(Host.GameGui,Host.AddonLifecycle);
        feedback = new();
        audio = new();
        BindGuests(visit);
        actorsReady=initialView=reported=placed=resuming=false;
        hover=-1; frameFor=enteredFor=0;
        table.Arrived(showRoom:true);
        Refresh();
    }
    private void Refresh()
    {
        var state=(table.Generation,table.Selected,hover,table.Notice,table.Place,table.Layer,table.Folded);
        if(scene!=null && visible==state) return;
        if (models==null) return;
        var next=CardRoomDesign.Build(table,hover);
        var change = feedback.Observe(table);
        models.Sync(next, change, left.Bot, right.Bot); visible=state;scene=next;
        if (Visit is { Phase: VisitPhase.Present, Owns: true }) audio?.Observe(change, table);
    }
    private void Seat()
    {
        if(Visit is not { Owns:true, Phase:VisitPhase.Present } visit || camera==null || Host.ObjectTable.LocalPlayer==null) return;
        if(player!=null && !placed)return;
        if(!actorsReady || models?.LoadedKey("table")!=true) {Say("正在安置牌桌，请稍候。");return;}
        if(table.Place!=Place.Ready && !resuming) { camera.Frame(true);return; }
        visit.SeatPlayer(); player?.Dispose(); player=new(Host.ObjectTable,Host.ObjectTable.LocalPlayer.EntityId,true,Room.Player);
        seatedFor=poseFor=0;resuming=false;placed=false;hover=-1;
        plates?.SetSeated(true);
        reported=false;frameFor=0;
        initialView=true;
        labels?.Hide();
    }
    private void ReportAction()
    {
        var r=table.Round; if(r==null) return;
        Trace($"round={r.DealNumber} step={r.Step} turn={r.Turn} landlord={r.Landlord} hand={table.Hand.Length} lead={r.Lead.Label}/{r.Lead.Count} revision={r.Revision}");
    }
    private void Submit(Command cmd)
    {
        if(cmd.Op==Op.Deal) {Seat();return;}
        if(cmd.Op==Op.AcceptLeave){Leave();return;}
        if(cmd.Op==Op.View){camera?.Frame(player!=null);return;}
        if(table.Place!=Place.Seated || resuming && cmd.Op is not (Op.Leave or Op.Back)) return;
        if(OnlineAction(cmd))return;
        int gen=table.Generation;
        table.Input(cmd);
        if(gen!=table.Generation) {hover=-1; ReportAction();}
        Refresh();
    }
    private void Dispatch(string args)
    {
        var a=args.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        string op=a.FirstOrDefault()?.ToLowerInvariant()??"";
        switch(op)
        {
            case "leave" or "exit" or "离开": if(Visit!=null)Leave(); else Say("当前没有牌局。"); return;
            case "help" or "帮助": Say("点击牌桌入座，点选或划选手牌，再点出牌、提示或不出。/ddz view 回正，/ddz wide 全景，/ddz portrait 对座，/ddz leave 返回旅馆。"); return;
            case "":
                if(Visit==null){if(Prepare())Begin();}
                else if(Visit?.Phase==VisitPhase.Present) Seat();
                return;
        }
        if(Visit is not { Phase:VisitPhase.Present,Owns:true }) {Say("请先在旅馆输入 /ddz 进入牌室。");return;}
        switch(op)
        {
            case "sit" or "入座": Seat();break;
            case "view" or "视角": camera?.Frame(player!=null);break;
            case "wide" or "全景": camera?.Frame(player!=null,true);break;
            case "portrait" or "对座": if(placed && player!=null)camera?.Portrait();break;
            case "hint" or "提示": Submit(new(Op.Hint));break;
            case "pass" or "不出": Submit(new(Op.Pass));break;
            case "play" or "出牌": Submit(new(Op.Play));break;
            case "clear" or "重选": Submit(new(Op.Clear));break;
            case "next" or "再来": Submit(new(Op.Next));break;
            case "bid" or "叫分" when a.Length==2 && int.TryParse(a[1],out int bid): Submit(new(Op.Bid,bid));break;
            case "card" or "选牌" when a.Length>=2:
                foreach(var s in a.Skip(1)) if(int.TryParse(s,out int i) && i>0 && i<=table.Hand.Length) Submit(new(Op.Card,i-1));
                table.EndDrag();break;
            default: Say("输入 /ddz help 查看牌室操作。");break;
        }
    }
    private void HandleMouse()
    {
        if(camera==null || scene==null || models==null) return;
        var m=RoomViewpoint.Mouse();
        if(!m.Allow || Host.GameGui.GameUiHidden){hover=-1;table.EndDrag();sweep=null;projectedCards=null;previousPointer=null;camera.HoldForSelection(false,false);return;}
        if(sweep!=null && table.Dragging)
        {
            camera.HoldForSelection(false,true);
            hover=sweep.IndexAt(m.Position);
            if(hover>=0)table.DragTo(hover);
            if(m.Released || !m.Held && !m.Down){table.EndDrag();sweep=null;}
            return;
        }
        sweep=null;
        bool haveHand=m.Down && table.MyPlay && ReferenceEquals(projectedCards,table.Hand);
        int start=haveHand?projectedHand.StartAt(m.Position,m.Motion,m.Size,previousPointer):-1;
        if(start>=0)
        {
            sweep=projectedHand;
            camera.HoldForSelection(true,true);
            Submit(new(Op.Card,start));
            hover=sweep.IndexAt(m.Position);
            table.DragTo(hover);
            if(m.Released || !m.Held){table.EndDrag();sweep=null;}
            return;
        }
        var hit=Picking.Pick(scene,camera.Project,m.Position,projectedHand,models.HitArea);
        projectedCards=table.MyPlay?table.Hand:null;
        previousPointer=m.Position;
        hover=hit.Op==Op.Card?hit.Value:-1;
        if(m.Down && hit.Op!=Op.None && !(haveHand && (hit.Op==Op.Card || MathF.Abs(m.Motion.X)>m.Size.X*.5f)))
        {
            if(hit.Op==Op.Card)
            {
                sweep=projectedHand;
                camera.HoldForSelection(true,true);
            }
            Trace($"picked {hit.Op} {hit.Value}"); Submit(hit);
        }
        else camera.HoldForSelection(false,false);
        if(m.Released || !m.Held && !m.Down)table.EndDrag();
    }
    private static unsafe string NativeStatus()
    {
        var main=FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        return main==null?"no scene":$"map={main->CurrentTerritoryTypeId}/{main->TransitionTerritoryTypeId} load={main->TerritoryLoadState} transition={main->TerritoryTransitionState}";
    }
    private void Advance(float delta)
    {
        if (Visit is not { } visit || !AdvanceVisit(visit, delta)) return;
        if (!PrepareTable(visit, delta) || !AdvanceSeat(visit, delta)) return;
        if (player == null || seatedFor > .35f) HandleMouse();
        if (models == null) return;
        var before = table.Generation;
        table.Tick(delta);
        if (before != table.Generation)
        {
            hover = -1;
            ReportAction();
        }
        Refresh();
        models.Tick(delta);
        audio?.Tick(table);
        if (scene != null && (player == null || seatedFor > .23f)) labels!.Place(scene, models, camera!.Project);
        if (frameFor > 2 && (!reported || frameFor > 20)) ReportScene(visit);
    }

    private bool AdvanceVisit(RoomVisit visit, float delta)
    {
        if ((!ReferenceEquals(rosterView, network?.View) || !rosterInitialized) &&
            visit.Phase is VisitPhase.Loading or VisitPhase.Present)
        {
            visit.SyncGuests(network?.View, ReleaseGuests);
            rosterView = network?.View;
            rosterInitialized = true;
        }
        visit.Tick(delta);
        if (lastPhase != visit.Phase)
        {
            lastPhase = visit.Phase;
            Trace($"phase={lastPhase} {visit.Message} {NativeStatus()}");
        }
        if (visit.Phase == VisitPhase.Ended)
        {
            var reason = visit.Message;
            Retire();
            if (reason.Length > 0) Problem(reason);
            else Say("已离开星灯牌室。");
            return false;
        }
        if (visit.Phase == VisitPhase.Present && visit.Owns) return true;
        if (visit.Phase != VisitPhase.Spawning || models == null)
        {
            StopAudio();
            daylight.Dispose();
        }
        return false;
    }

    private bool PrepareTable(RoomVisit visit, float delta)
    {
        if (Host.ClientState.TerritoryType != Room.Territory || Host.ObjectTable.LocalPlayer == null)
        {
            Leave();
            return false;
        }
        if (models == null) CreateRoom(visit);
        else if (plates == null) BindGuests(visit);
        daylight.Tick();
        enteredFor += delta;
        frameFor += delta;
        if (!initialView && enteredFor > .45f) initialView = camera!.Frame(false);
        TickGuests(visit);
        if (actorsReady || enteredFor <= 12) return true;
        Say("牌友模型未能加载。");
        Leave();
        return false;
    }

    private bool AdvanceSeat(RoomVisit visit, float delta)
    {
        if (player == null) return true;
        seatedFor += delta;
        if (!placed && seatedFor > .15f && player.Sit())
        {
            poseFor += delta;
            if (poseFor >= .88f) FinishSeating();
        }
        if (!placed)
        {
            if (seatedFor > 5)
            {
                Say("入座超时，已结束本次牌局。");
                Leave();
            }
            return false;
        }
        player.LevelChair();
        camera!.Settle();
        if (seatedFor > .65f && Vector3.DistanceSquared(visit.LocalPlayerPosition, Room.Player.Position) > .52f * .52f)
            StepAwayFromTable();
        return true;
    }

    private void FinishSeating()
    {
        player!.LevelChair();
        placed = true;
        camera!.Frame(true);
        Trace("player seated: " + player.Report());
        if (network != null) ReadySeat();
        else if (table.Place == Place.Ready) table.Input(new(Op.Deal));
        else table.Reopen();
        Refresh();
        if (network == null) ReportAction();
    }

    private void StepAwayFromTable()
    {
        player!.Dispose();
        player = null;
        resuming = true;
        plates?.SetSeated(false);
        table.Input(new(Op.Back));
        table.Input(new(Op.Fold));
        table.EndDrag();
        if (network is { View.Game: null }) network.Submit(new("away"));
        hover = -1;
        Refresh();
        Say("已暂时离座。点击牌桌继续这局，或 /ddz leave 离开。");
    }

    private void ReportScene(RoomVisit visit)
    {
        reported = true;
        frameFor = 0;
        var p = visit.LocalPlayerPosition;
        Trace($"scene {table.Place} models={models!.Loaded}/{models.Count} stained={models.Dyed} labels={labels!.Status} " +
            $"local=({p.X:F2},{p.Y:F2},{p.Z:F2}) left={left.Report()} right={right.Report()} " +
            $"player={player?.Report() ?? "standing"} {camera!.Report()}");
    }

    internal void Tick(float frameDelta)
    {
        if(disposed)return;
        try
        {
            float delta=Math.Clamp(frameDelta,0,.25f);
            hall.Tick(HandleHall);
            while(pending.TryDequeue(out var args)) Dispatch(args);
            AdvanceNetwork(delta);
            Advance(delta);
        }
        catch(Exception e)
        {
            Host.Log.Error(e,"Starlit room failure"); Trace($"stopped {e.GetType().Name} {e.Message} at {e.TargetSite?.Name}");
            Problem(e is InvalidOperationException && Visit==null?e.Message:"牌室已停止，请检查练习环境。");
            Leave();
        }
    }
    private void StopAudio() => audio?.Stop(Host.Game.ActiveScenario == null &&
        (Visit?.Owns == true || Host.Game.Zone == null));

    private void ClearScene()
    {
        StopAudio();
        audio = null;
        scene=null;sweep=null;projectedCards=null;previousPointer=null;table.EndDrag();
        void Drop<T>(ref T? item) where T:class,IDisposable
        {
            var was=item;item=null;
            try{was?.Dispose();}catch(Exception e){Host.Log.Error(e,"Room cleanup");}
        }
        daylight.Dispose();
        rosterView = null; rosterInitialized = false; localAvatar.Reset();
        Drop(ref labels); ReleaseGuests();
        var seatedPlayer=player;
        Drop(ref player); Drop(ref models); Drop(ref camera);
        if(seatedPlayer!=null)Trace("player released: "+seatedPlayer.Report());
    }
    internal void Logout()
    {
        pending.Clear();
        if (Busy) Retire();
    }
    private void Leave()
    {
        Disconnect();
        if(Visit==null)return;
        if(Visit.Phase==VisitPhase.Idle){Retire();return;}
        ClearScene(); table.RequestReturn(); Visit.Leave();
    }
    private void Retire()
    {
        Disconnect();session=Guid.NewGuid().ToString("N");
        ClearScene(); var old=Visit;Visit=null; old?.Dispose();table.Returned();
        Trace("retired. local props and labels released");
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        hall.Dispose();
        if(Visit!=null || network!=null)
        {
            if(Host.Framework.IsInFrameworkUpdateThread) Retire();
            else Host.Framework.RunOnFrameworkThread(Retire).GetAwaiter().GetResult();
        }
        Trace("unloaded");
    }
}
