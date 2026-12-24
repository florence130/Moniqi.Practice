using System.Linq;
using Starlit.Hall;
using Starlit.Online;

namespace Starlit.Stage;

internal static class Scoreboard
{
    internal static void Fill(HallState state,TableSession table,TableView? view,bool online)
    {
        var r=table.Round;
        state.Number=r==null?0:table.Number;state.Bid=r?.Bid??0;state.Factor=r?.Multiplier??0;
        state.Settled=r?.Step==Step.Finished;
        state.Bonus=r?.Spring switch{Bonus.Spring=>"春天",Bonus.CounterSpring=>"反春",_=>""};
        state.Seats=Enumerable.Range(0,3).Select(i=>
        {
            var participant=view?.Players[i];
            bool waiting=online && r==null && participant?.Human!=true;
            bool bot=!waiting && i>0 && participant?.Human!=true;
            return new HallSeat
            {
                Name=waiting?"空位":participant?.Name??Round.Names[i],
                Kind=waiting?"":bot?"电脑":participant?.Owner==true?"房主":i==0?"本人":"牌友",
                Role=r?.Role(i)??"—",Active=r?.Turn==i,Remaining=r?.Count(i)??-1,
                State=waiting?"待加入":r==null?bot?"候场":participant?.Ready==true?"已准备":"待入座":
                    state.Settled?r.Won(i)?"胜利":"落败":r.Turn==i?r.Step==Step.Bidding?"叫分中":"出牌中":r.Action(i).Note is {Length:>0} note?note:"等待",
                Points=r?.Score(i)??0,Total=r==null?0:table.Total(i)
            };
        }).ToArray();
    }
}
