using System.Linq;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Starlit;

// Physical cards have distinct bits. Ranks 0..12 run from three through two.
internal static class Cards
{
    internal const ulong Deck = (1UL << 54) - 1;
    internal const ulong Jokers = 3UL << 52;
    internal static readonly string[] Names = ["3","4","5","6","7","8","9","10","J","Q","K","A","2","小","大"];
    internal static int Rank(int card) => card < 52 ? card / 4 : card - 39;
    internal static ulong RankMask(int rank) => rank < 13 ? 15UL << (rank * 4) : 1UL << (rank + 39);
    internal static int Count(ulong cards) => BitOperations.PopCount(cards);
    internal static ulong Low(ulong cards) => cards & (0UL - cards);

    internal static IEnumerable<int> Descending(ulong cards)
    {
        while (cards != 0)
        {
            int id = BitOperations.Log2(cards);
            yield return id;
            cards ^= 1UL << id;
        }
    }
}

internal enum Pattern
{
    None, Single, Pair, Triple, TripleSingle, TriplePair, Straight, Pairs, Plane,
    PlaneSingles, PlanePairs, FourSingles, FourPairs, Bomb, Rocket
}

internal readonly record struct Move(Pattern Type, int High, ulong Bits)
{
    internal int Count => Cards.Count(Bits);
    internal bool Empty => Type == Pattern.None;
    internal bool Explosive => Type is Pattern.Bomb or Pattern.Rocket;
    internal string Label => Type switch
    {
        Pattern.Single => "单张", Pattern.Pair => "对子", Pattern.Triple => "三张",
        Pattern.TripleSingle => "三带一", Pattern.TriplePair => "三带二",
        Pattern.Straight => "顺子", Pattern.Pairs => "连对", Pattern.Plane => "飞机",
        Pattern.PlaneSingles => "飞机带单", Pattern.PlanePairs => "飞机带对",
        Pattern.FourSingles => "四带二", Pattern.FourPairs => "四带两对",
        Pattern.Bomb => "炸弹", Pattern.Rocket => "王炸", _ => ""
    };

    internal bool Beats(Move lead)
    {
        if (Empty || lead.Type == Pattern.Rocket) return false;
        if (lead.Empty || Type == Pattern.Rocket) return true;
        if (Type == Pattern.Bomb && lead.Type != Pattern.Bomb) return true;
        return Type == lead.Type && Count == lead.Count && High > lead.High;
    }
}

internal static class Rules
{
    // Recognition and hints use the same patterns. With an exact hand, the representative
    // of a rank combination includes the player's original suits.
    internal static Move Read(ulong bits)
    {
        if (bits == 0 || (bits & ~Cards.Deck) != 0 || Cards.Count(bits) > 20) return default;
        foreach (var play in Enumerate(bits, exact: true))
            if (play.Bits == bits) return play;
        return default;
    }

    internal static IEnumerable<Move> Enumerate(ulong hand, bool exact = false)
    {
        int size = Cards.Count(hand);
        if (size == 0 || size > 20 || (hand & ~Cards.Deck) != 0) yield break;
        bool Fits(int n) => exact ? size == n : size >= n;
        var byRank = new ulong[15];
        for (int r = 0; r < 15; r++) byRank[r] = hand & Cards.RankMask(r);
        if (Fits(2) && (hand & Cards.Jokers) == Cards.Jokers)
            yield return new(Pattern.Rocket, 14, Cards.Jokers);
        for (int r = 0; r < 15; ++r)
        {
            var rank = byRank[r];
            int count = Cards.Count(rank);
            if (count == 0) continue;
            if (Fits(1)) yield return new(Pattern.Single, r, Take(rank, 1));
            if (count < 2) continue;
            if (Fits(2)) yield return new(Pattern.Pair, r, Take(rank, 2));
            if (count < 3) continue;
            var triple = Take(rank, 3);
            if (Fits(3)) yield return new(Pattern.Triple, r, triple);
            if (Fits(4) || Fits(5))
                for (int k = 0; k < 15; k++)
                {
                    if (k == r || byRank[k] == 0) continue;
                    if (Fits(4)) yield return new(Pattern.TripleSingle, r, triple | Take(byRank[k], 1));
                    if (Fits(5) && Cards.Count(byRank[k]) >= 2)
                        yield return new(Pattern.TriplePair, r, triple | Take(byRank[k], 2));
                }
            if (count != 4) continue;
            if (Fits(4)) yield return new(Pattern.Bomb, r, rank);
            if (Fits(6))
                foreach (ulong wings in Wings(byRank, r, r, 2, false))
                    yield return new(Pattern.FourSingles, r, rank | wings);
            if (Fits(8))
                foreach (ulong wings in Wings(byRank, r, r, 2, true))
                    yield return new(Pattern.FourPairs, r, rank | wings);
        }

        for (int width = 1; width <= 3; width++)
        {
            int minGroups = width switch { 1 => 5, 2 => 3, _ => 2 };
            for (int first = 0; first <= 12 - minGroups; first++)
            {
                ulong run = 0;
                for (int last = first; last < 12 && Cards.Count(byRank[last]) >= width; last++)
                {
                    run |= Take(byRank[last], width);
                    int n = last - first + 1;
                    if (n < minGroups) continue;
                    if (Fits(n * width))
                        yield return new(width switch { 1 => Pattern.Straight, 2 => Pattern.Pairs, _ => Pattern.Plane }, last, run);
                    if (width != 3) continue;
                    if (Fits(n * 4))
                        foreach (ulong wings in Wings(byRank, first, last, n, false))
                            yield return new(Pattern.PlaneSingles, last, run | wings);
                    if (Fits(n * 5))
                        foreach (ulong wings in Wings(byRank, first, last, n, true))
                            yield return new(Pattern.PlanePairs, last, run | wings);
                }
            }
        }
    }

    private static ulong Take(ulong set, int n)
    {
        ulong taken = 0;
        for (int i = 0; i < n; i++)
        {
            ulong bit = Cards.Low(set);
            taken |= bit;
            set ^= bit;
        }
        return taken;
    }

    // Two loose wings may form a pair. Pair wings must have distinct ranks.
    // The same rank may never be part of both the body and a wing.
    private static IEnumerable<ulong> Wings(ulong[] ranks, int first, int last, int need, bool pairs,
        int start = 0, ulong used = 0)
    {
        for (int r = start; r < 15; r++)
        {
            if (r >= first && r <= last) continue;
            int available = Cards.Count(ranks[r]);
            int max = pairs ? (available >= 2 ? 1 : 0) : Math.Min(available, 2);
            for (int n = 1; n <= Math.Min(need, max); n++)
            {
                ulong next = used | Take(ranks[r], pairs ? 2 : n);
                if (n == need) yield return next;
                else foreach (var result in Wings(ranks, first, last, need - n, pairs, r + 1, next))
                    yield return result;
            }
        }
    }
}
