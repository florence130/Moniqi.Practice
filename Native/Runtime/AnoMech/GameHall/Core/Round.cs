using System;
using System.Collections.Generic;
using System.Linq;

namespace Starlit;

internal enum Step { Bidding, Playing, Finished }
internal enum Bonus { None, Spring, CounterSpring }
internal readonly record struct SeatAction(string? Note, Move Play = default);

internal sealed class Round
{
    internal const int Me = 0, Right = 1, Left = 2;
    internal static readonly string[] Names = ["你", "青弦", "白露"];
    private readonly Func<int,int> draw;
    private readonly ulong[] hands = new ulong[3];
    private readonly int[] plays = new int[3];
    private readonly SeatAction[] actions = new SeatAction[3];
    private readonly int[] scores = new int[3];
    private readonly int[]? publicCounts;
    private ulong bottom;
    private int starter, bids, passes, bidder;

    internal Step Step { get; private set; }
    internal int Turn { get; private set; }
    internal int Landlord { get; private set; }
    internal int Bid { get; private set; }
    internal int LeadSeat { get; private set; }
    internal Move Lead { get; private set; }
    internal int Winner { get; private set; }
    internal int Bombs { get; private set; }
    private static int Factor(int bombs,Bonus bonus)=>1 << (bombs+(bonus==Bonus.None?0:1));
    internal int Multiplier => Factor(Bombs,Spring);
    internal static int Settlement(int seat,int winner,int landlord,int bid,int bombs,Bonus bonus) =>
        ((winner==landlord)==(seat==landlord)?1:-1)*(seat==landlord?2:1)*bid*Factor(bombs,bonus);
    internal Bonus Spring { get; private set; }
    internal int DealNumber { get; private set; }
    internal int Redeals { get; private set; }
    internal int Revision { get; private set; }
    internal ulong Played { get; private set; }
    internal ulong Bottom => Step == Step.Bidding ? 0 : bottom;
    internal int Count(int seat) => publicCounts?[seat] ?? Cards.Count(hands[seat]);
    internal int Score(int seat) => scores[seat];
    internal SeatAction Action(int seat) => actions[seat];
    internal ulong Hand(int seat) => hands[seat];
    internal bool Won(int seat) => Winner >= 0 && (Winner == Landlord) == (seat == Landlord);
    internal bool CanPass => Step == Step.Playing && !Lead.Empty;
    internal bool IsHumanTurn => Step != Step.Finished && Turn == Me;
    internal string Role(int seat) => Landlord < 0 ? "待叫分" : Landlord == seat ? "地主" : "农民";

    internal Round(Random random, int? startingSeat = null) : this(random.Next, startingSeat) { }
    internal Round(SeatSnapshot s)
    {
        if(!s.Valid())throw new ArgumentException("Invalid seat snapshot.",nameof(s));
        draw=_=>throw new InvalidOperationException("Only the host can deal.");
        publicCounts=(int[])s.Counts.Clone();
        for(int i=0;i<3;i++){scores[i]=s.Scores[i];actions[i]=new(s.Actions[i]);}
        hands[Me]=s.Hand;bottom=s.Bottom;
        Revision=s.Revision;Step=s.Step;Turn=s.Turn;Landlord=s.Landlord;Bid=s.Bid;Bombs=s.Bombs;
        Winner=s.Winner;Spring=s.Spring;LeadSeat=s.LeadSeat;Lead=Rules.Read(s.Lead);DealNumber=s.Number;
    }
    internal Round(Func<int,int> draw, int? startingSeat = null)
    {
        this.draw = draw;
        starter = startingSeat ?? draw(3);
        if (starter is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(startingSeat));
        Deal();
    }

    private void Deal()
    {
        Span<int> deck = stackalloc int[54];
        for (int i = 0; i < deck.Length; ++i) deck[i] = i;
        for (int i = 0; i < deck.Length - 1; i++)
        {
            int j = i + draw(deck.Length - i);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }
        Array.Clear(hands);
        Array.Clear(plays);
        Array.Clear(actions);
        Array.Clear(scores);
        for (int i = 0; i < 51; i++) hands[i % 3] |= 1UL << deck[i];
        bottom = Cards.Deck ^ (hands[0] | hands[1] | hands[2]);
        Step = Step.Bidding;
        Turn = starter;
        Landlord = Winner = LeadSeat = bidder = -1;
        Bid = bids = passes = Bombs = 0;
        Lead = default;
        Spring = Bonus.None;
        Played = 0;
        DealNumber++;
        Revision++;
    }

    internal bool Next()
    {
        if (publicCounts!=null || Step != Step.Finished) return false;
        starter = (starter + 1) % 3;
        Redeals = 0;
        Deal();
        return true;
    }

    internal bool Call(int seat, int points)
    {
        if (publicCounts!=null || Step != Step.Bidding || Turn != seat || points is < 0 or > 3 ||
            (points != 0 && points <= Bid)) return false;
        if (points > 0) { bidder = seat; Bid = points; }
        bids++;
        actions[seat] = new(points == 0 ? "不叫" : $"{points} 分");
        Revision++;
        Turn = (seat + 1) % 3;
        if (bids < 3 && Bid < 3) return true;
        if (bidder == -1)
        {
            starter = (starter + 1) % 3;
            Redeals++;
            Deal();
            return true;
        }
        Landlord = Turn = bidder;
        hands[Landlord] |= bottom;
        Step = Step.Playing;
        Array.Clear(actions);
        return true;
    }

    internal bool Play(int seat, ulong cards)
    {
        if (publicCounts!=null || Step != Step.Playing || seat != Turn || cards == 0 || (hands[seat] & cards) != cards)
            return false;
        var play = Rules.Read(cards);
        if (!play.Beats(Lead)) return false;
        Lead = play;
        LeadSeat = seat;
        hands[seat] ^= cards;
        Played |= cards;
        passes = 0;
        if (play.Explosive) Bombs++;
        plays[seat]++;
        Revision++;
        actions[seat] = new(play.Label, play);
        if (hands[seat] == 0)
        {
            Finish(seat);
            return true;
        }
        Turn = (seat + 1) % 3;
        actions[Turn] = default;
        return true;
    }

    internal bool Pass(int seat)
    {
        if (publicCounts!=null || !CanPass || seat != Turn) return false;
        Revision++;
        actions[seat] = new("不出");
        Turn = (seat + 1) % 3;
        if (++passes == 2)
        {
            passes = 0;
            Lead = default;
            LeadSeat = -1;
        }
        actions[Turn] = default;
        return true;
    }

    private void Finish(int seat)
    {
        Step = Step.Finished;
        Winner = seat;
        Turn = -1;
        if (seat == Landlord && plays[(seat + 1) % 3] == 0 && plays[(seat + 2) % 3] == 0)
            Spring = Bonus.Spring;
        else if (seat != Landlord && plays[Landlord] == 1)
            Spring = Bonus.CounterSpring;
        for (int i = 0; i < 3; ++i)
            scores[i] = Settlement(i,Winner,Landlord,Bid,Bombs,Spring);
    }

    internal List<Move> Hints() => Step == Step.Playing
        ? Strategy.Options(hands[Turn], Lead) : [];

    internal bool Act()
    {
        if (publicCounts!=null || Step == Step.Finished) return false;
        if (Step == Step.Bidding) return Call(Turn, Strategy.Bid(hands[Turn], Bid));
        int next = (Turn + 1) % 3;
        bool nextEnemy = Landlord == Turn || Landlord == next;
        bool mateLeads = !Lead.Empty && Turn != Landlord && LeadSeat != Landlord;
        var choice = Strategy.Choose(hands[Turn], Lead, mateLeads, Count(next), nextEnemy,
            mateLeads ? Count(LeadSeat) : 0);
        return choice.Empty ? Pass(Turn) : Play(Turn, choice.Bits);
    }
}

// Only public information and the seat's own cards cross this boundary.
internal static class Strategy
{
    internal static int Bid(ulong hand, int current)
    {
        int strength = 0;
        for (int r = 0; r < 15; r++)
        {
            int n = Cards.Count(hand & Cards.RankMask(r));
            strength += n * (r switch { 14 => 5, 13 => 4, 12 => 3, 11 => 1, _ => 0 });
            if (n == 4) strength += 6;
        }
        if ((hand & Cards.Jokers) == Cards.Jokers) strength += 3;
        int ceiling = strength switch { >= 17 => 3, >= 12 => 2, >= 8 => 1, _ => 0 };
        return ceiling > current ? ceiling : 0;
    }

    internal static List<Move> Options(ulong hand, Move lead)
    {
        return Rules.Enumerate(hand).Where(p => p.Beats(lead))
            .OrderBy(p => Cost(p, hand, lead.Empty)).ThenBy(p => p.High).ThenBy(p => p.Bits).ToList();
    }

    private static int Cost(Move move, ulong hand, bool opening)
    {
        if (move.Bits == hand) return -10000;
        int cost = move.Explosive ? (move.Type == Pattern.Rocket ? 900 : 700) : 0;
        if ((hand & Cards.Jokers) == Cards.Jokers && Cards.Count(move.Bits & Cards.Jokers) == 1)
            cost += 165;
        for (int rank = 0; rank < 15; ++rank)
        {
            ulong used = move.Bits & Cards.RankMask(rank);
            if (used == 0) continue;
            int n = Cards.Count(hand & Cards.RankMask(rank));
            if (Cards.Count(used) != n) cost += n switch { 4 => 150, 3 => 14, _ => 6 };
            if (rank >= 11 && rank != move.High) cost += (rank - 10) * 9;
        }
        cost += move.High * (opening ? 2 : 4);
        if (opening)
        {
            cost -= move.Count * 5;
            if (move.High >= 11) cost += 18;
        }
        return cost;
    }

    internal static Move Choose(ulong hand, Move lead, bool mateLeads, int nextCount, bool nextEnemy, int mateCount)
    {
        var options = Options(hand, lead);
        if (options.Count == 0) return default;
        var best = options[0];
        if (best.Bits == hand) return best;
        if (mateLeads && (mateCount <= 2 || best.Explosive || lead.High >= 8 || !nextEnemy))
            return default;
        if (nextEnemy && nextCount == 1 && (lead.Empty || lead.Type == Pattern.Single))
        {
            if (lead.Empty && options.FirstOrDefault(p => p.Count > 1 && !p.Explosive) is { Empty: false } many)
                return many;
            if (options.Where(p => p.Type == Pattern.Single).OrderByDescending(p => p.High).FirstOrDefault() is { Empty: false } high)
                return high;
        }
        if (!nextEnemy && lead.Empty && nextCount <= 2 &&
            options.FirstOrDefault(p => p.Count == nextCount && !p.Explosive && p.High < 8) is { Empty: false } feed)
            return feed;
        if (best.Explosive && !lead.Empty && Cards.Count(hand) > 8 && nextCount > 3 && lead.High <= 9)
            return default;
        return best;
    }
}
