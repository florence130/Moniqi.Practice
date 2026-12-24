using System;
using System.Linq;

namespace Starlit;

// A seat gets a rotated public table and exactly one hand. Seat zero is always the viewer.
// The source round, RNG state, unseen cards and undealt kitty never cross this boundary.
internal sealed record SeatSnapshot(int Number, int Revision, Step Step, int Turn, int Landlord, int Bid, int Bombs,
    int Winner, Bonus Spring, int LeadSeat, ulong Lead, ulong Bottom, ulong Hand,
    int[] Counts, string[] Actions, int[] Scores, int[] Totals)
{
    internal static SeatSnapshot For(Round r,int number,int[] totals,int viewer)
    {
        int Relative(int seat)=>seat<0?-1:(seat-viewer+3)%3;
        int[] order=[viewer,(viewer+1)%3,(viewer+2)%3];
        return new(number,r.Revision,r.Step,Relative(r.Turn),Relative(r.Landlord),r.Bid,r.Bombs,Relative(r.Winner),
            r.Spring,Relative(r.LeadSeat),r.Lead.Bits,r.Bottom,r.Hand(viewer),order.Select(r.Count).ToArray(),
            order.Select(s=>r.Action(s).Note??"").ToArray(),order.Select(r.Score).ToArray(),order.Select(s=>totals[s]).ToArray());
    }
    internal bool Valid()
    {
        if(Number is <1 or >1000000 || Revision<1 || !Enum.IsDefined(Step) || !Enum.IsDefined(Spring) ||
            Bombs is <0 or >14 || Bid is <0 or >3 || Counts is not {Length:3} || Scores is not {Length:3} || Totals is not {Length:3} ||
            Actions is not {Length:3} || Actions.Any(x=>x==null || x.Length>8 || x.Any(char.IsControl)) ||
            Counts.Any(n=>n is <0 or >20) || Scores.Any(n=>n is <-196608 or >196608) || Scores.Sum()!=0 || Totals.Sum(n=>(long)n)!=0 ||
            ((Hand|Bottom|Lead)&~Cards.Deck)!=0 || Cards.Count(Hand)!=Counts[0] || (Hand&Lead)!=0 ||
            (Lead==0?LeadSeat!=-1:LeadSeat is <0 or >2 || Rules.Read(Lead).Empty))return false;
        if(Step==Step.Finished)
        {
            if(Turn!=-1 || Winner is <0 or >2 || Counts[Winner]!=0 || Counts.Count(n=>n==0)!=1 || Lead==0 || LeadSeat!=Winner)return false;
        }
        else if(Turn is <0 or >2 || Winner!=-1 || Counts.Any(n=>n<1) || Scores.Any(n=>n!=0) || Spring!=Bonus.None)return false;
        if(Number==1 && !Totals.SequenceEqual(Scores))return false;
        if(Step==Step.Bidding)return Landlord==-1 && Bid<3 && Bottom==0 && Lead==0 && Counts.All(n=>n==17) && Bombs==0;
        if(Landlord is <0 or >2 || Bid==0 || Cards.Count(Bottom)!=3 || Landlord!=0 && (Hand&Bottom)!=0 ||
            Lead!=0 && (LeadSeat==Turn || LeadSeat!=Landlord && (Lead&Bottom)!=0))return false;
        int played=54-Counts.Sum();
        if(Cards.Count(Lead)>played || Bombs*4-2>played || Landlord==0 && Cards.Count(Bottom&~Hand)>20-Counts[0])return false;
        for(int i=0;i<3;i++)
            if(Counts[i]+(LeadSeat==i?Cards.Count(Lead):0)>(i==Landlord?20:17))return false;
        if(Step!=Step.Finished)return true;
        bool untouched=Counts[(Landlord+1)%3]==17 && Counts[(Landlord+2)%3]==17;
        if((Spring==Bonus.Spring)!=(Winner==Landlord && untouched) || Spring==Bonus.CounterSpring && Winner==Landlord)return false;
        for(int i=0;i<3;i++)
            if(Scores[i]!=Round.Settlement(i,Winner,Landlord,Bid,Bombs,Spring))return false;
        return true;
    }
}
