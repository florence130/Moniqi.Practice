using System.Linq;
using System;
using System.Collections.Generic;

namespace Starlit;

internal enum Place { Lobby, Arriving, Ready, Seated, Leaving }
internal enum Layer { Table, Rules, ConfirmLeave }
internal enum Op { None, Enter, Deal, Leave, AcceptLeave, Close, Rules, Back, Fold, Speed, Card, Bid, Hint, Pass, Play, Clear, Next, View }
internal readonly record struct Command(Op Op, int Value = 0);

// Both hosts submit UI events to this object. Only the game host may confirm that
// the native room was entered or left. It never creates a round during a map load.
internal sealed class TableSession
{
    private readonly Func<int,int> draw;
    private readonly int? firstSeat;
    private double botTime;
    private int hintIndex;
    private List<Move>? hints;
    private ulong dragBase;
    private int dragStart = -1;
    private bool dragRemove;
    private double toastLeft;
    private string[]? remoteNames;
    internal bool Online => remoteNames!=null;
    internal bool CanNext {get; private set;}=true;
    internal string WaitMessage {get; private set;}="";
    internal string SeatName(int index)=>index==0?"你":(remoteNames??Round.Names)[index];

    internal Place Place { get; private set; }
    internal Layer Layer { get; private set; }
    internal bool Folded { get; private set; }
    internal bool Fast { get; private set; }
    internal bool CloseRequested { get; private set; }
    internal string Notice { get; private set; } = "";
    internal string Block { get; set; } = "";
    internal Round? Round { get; private set; }
    internal ulong Selected { get; private set; }
    internal Move Selection { get; private set; }
    internal int[] Hand { get; private set; } = [];
    internal int Hands { get; private set; }
    internal int Wins { get; private set; }
    private readonly int[] totals = new int[3];
    internal int Points => totals[0];
    internal int Total(int seat) => totals[seat];
    internal double Time { get; private set; }
    internal double SinceAction { get; private set; }
    internal bool Dragging => dragStart >= 0;
    internal bool Live => Place == Place.Seated && Layer == Layer.Table && !Folded && WaitMessage.Length==0;
    internal bool MyPlay => Live && Round is { Step: Step.Playing, IsHumanTurn: true };
    internal bool CanPlay => MyPlay && Selection.Beats(Round!.Lead);
    internal bool HasReply => MyPlay && (hints ??= Round!.Hints()).Count != 0;
    internal int Number => Hands + (Round is { Step: Step.Finished } ? 0 : 1);
    internal int Generation { get; private set; }
    internal int RoomSeed { get; private set; }

    internal TableSession(Random random, int? firstSeat = null) : this(random.Next, firstSeat) { }
    internal TableSession(Func<int,int> draw, int? firstSeat = null)
    {
        this.draw = draw;
        this.firstSeat = firstSeat;
    }

    internal void Arrived(bool showRoom = false)
    {
        if (Place != Place.Arriving) return;
        Place = Place.Ready;
        Generation++;
        if (!showRoom) Deal();
    }

    private void Deal()
    {
        if (Place != Place.Ready) return;
        Place = Place.Seated;
        Round = new(draw, firstSeat);
        Hands = Wins = 0;
        Array.Clear(totals);
        NewTurn();
    }

    internal void TakeNetworkSeat(bool host)
    {
        if(Place!=Place.Ready)return;
        Place=Place.Seated;
        remoteNames=(string[])Round.Names.Clone();
        Hands=Wins=0;Array.Clear(totals);CanNext=host;WaitMessage="已入座　等待牌友准备";
        Generation++;
    }

    internal void NetworkState(string[] names,string wait,SeatSnapshot? view)
    {
        if(!Online || Place!=Place.Seated)return;
        if(!remoteNames!.SequenceEqual(names) || WaitMessage!=wait)
        {
            remoteNames=(string[])names.Clone();WaitMessage=wait;Generation++;
        }
        if(view==null || view.Revision<=(Round?.Revision??0))return;
        Round=new Round(view);
        Hands=view.Number-(view.Step==Step.Finished?0:1);
        if(view.Step==Step.Finished && Round.Won(0))Wins++;
        Array.Copy(view.Totals,totals,3);
        Hand=[.. Cards.Descending(view.Hand)];
        Generation++;SinceAction=toastLeft=0;hints=null;hintIndex=0;Notice="";
        Select(0);EndDrag();
    }

    internal void Returned(string reason = "")
    {
        remoteNames=null;CanNext=true;WaitMessage="";
        Place = Place.Lobby;
        Layer = Layer.Table;
        Folded = false;
        Round = null;
        Select(0);
        Hand = [];
        hints = null;
        Notice = reason;
        toastLeft = 0;
        EndDrag();
        Generation++;
    }

    internal void Reopen() { CloseRequested = false; Folded = false; }
    internal void RequestReturn()
    {
        if (Place is Place.Lobby or Place.Leaving) return;
        EndDrag();
        Layer = Layer.Table;
        Folded = false;
        Place = Place.Leaving;
        Generation++;
    }

    internal void Tick(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return;
        seconds = Math.Min(.25, seconds);
        Time += seconds;
        if (!Live || Round == null) return;
        SinceAction += seconds;
        if (toastLeft > 0 && (toastLeft -= seconds) <= 0) Notice = "";
        if (Online || Round.IsHumanTurn || Round.Step == Step.Finished || (botTime -= seconds) > 0) return;
        var before = Round.DealNumber;
        if (!Round.Act()) throw new InvalidOperationException("The computer failed to take a legal turn.");
        NewTurn(before);
    }

    private void NewTurn(int beforeDeal = 0)
    {
        var round = Round!;
        Generation++;
        SinceAction = 0;
        hintIndex = 0;
        hints = null;
        botTime = Fast ? .36 : (round.Step == Step.Bidding ? 1.05 : 1.18);
        Notice = "";
        toastLeft = 0;
        Select(0);
        EndDrag();
        Hand = [.. Cards.Descending(round.Hand(0))];
        if (beforeDeal != 0 && beforeDeal != round.DealNumber && round.Redeals != 0)
            Toast("三家都不叫，已重新发牌");
        if (round.Step != Step.Finished) return;
        Hands++;
        if (round.Won(0)) Wins++;
        for (int seat = 0; seat < totals.Length; seat++) totals[seat] += round.Score(seat);
    }

    internal void Inform(string text) => Toast(text);
    private void Toast(string text) { Notice = text; toastLeft = 2.4; }
    private void Select(ulong picked) { Selected = picked; Selection = Rules.Read(picked); }
    internal void EndDrag() => dragStart = -1;

    internal void DragTo(int index)
    {
        if (!MyPlay || dragStart < 0 || index < 0 || index >= Hand.Length) return;
        ulong range = 0;
        for (int i = Math.Min(dragStart, index); i <= Math.Max(dragStart, index); ++i)
            range |= 1UL << Hand[i];
        Select(dragRemove ? dragBase & ~range : dragBase | range);
    }

    internal void Input(Command command)
    {
        var (op, value) = command;
        EndDrag();
        if (op == Op.Back) { Layer = Layer.Table; return; }
        if (Layer == Layer.ConfirmLeave && op == Op.AcceptLeave)
        {
            RequestReturn();
            return;
        }
        if (Layer != Layer.Table) return;
        if (op == Op.Deal && Place == Place.Ready) { Deal(); return; }
        if (op == Op.Leave && Place is Place.Ready or Place.Arriving) { RequestReturn(); return; }
        if (op == Op.Rules && Place is Place.Lobby or Place.Seated) { Layer = Layer.Rules; return; }
        if (op == Op.Enter && Place == Place.Lobby && Block.Length == 0)
        {
            Notice = "";
            RoomSeed = draw(int.MaxValue);
            Place = Place.Arriving;
            Generation++;
            return;
        }
        if (op == Op.Close && Place == Place.Lobby) { CloseRequested = true; return; }
        if (op == Op.Fold && Place == Place.Seated) { Folded = !Folded; return; }
        if (op == Op.Leave && Place == Place.Seated) { Layer = Layer.ConfirmLeave; return; }
        if (!Live || Round is not { } round) return;
        if (op == Op.Speed)
        {
            Fast = !Fast;
            if (Fast) botTime = Math.Min(botTime, .36);
            return;
        }
        if (Online && (op is Op.Next or Op.Bid || op==Op.Play && CanPlay || op==Op.Pass && round.CanPass))return;
        if (op == Op.Next && round.Next()) { NewTurn(); return; }
        if (!round.IsHumanTurn) return;
        if (round.Step == Step.Bidding)
        {
            var before = round.DealNumber;
            if (op == Op.Bid && round.Call(0, value)) NewTurn(before);
            return;
        }
        if (!MyPlay) return;
        switch (op)
        {
            case Op.Card when value >= 0 && value < Hand.Length:
                dragBase = Selected;
                dragStart = value;
                dragRemove = (Selected & (1UL << Hand[value])) != 0;
                Notice = "";
                DragTo(value);
                break;
            case Op.Hint:
                if (!HasReply) { Select(0); Toast("没有能压过的牌，可以不出"); return; }
                Select(hints![hintIndex++ % hints.Count].Bits);
                Notice = "";
                break;
            case Op.Clear: Select(0); hintIndex = 0; Notice = ""; break;
            case Op.Pass:
                if (round.Pass(0)) NewTurn();
                else Toast("本轮由你领出，必须出牌");
                break;
            case Op.Play:
                if (round.Play(0, Selected)) NewTurn();
                else Toast(Selected == 0 ? "先选手牌" : Selection.Empty ? "不能组成有效牌型" : "需要压过桌面上的牌");
                break;
        }
    }
}
