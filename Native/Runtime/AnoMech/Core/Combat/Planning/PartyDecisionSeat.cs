using System;

namespace AnoMech.Core.Combat;

// Equal priorities retain insertion order, including a round-robin cursor wrap.
internal readonly record struct PartyDecisionSeat(int Index, bool Urgent, double Rank, float DueAt, double Gcd)
{
    internal void Insert(Span<PartyDecisionSeat> seats, int count)
    {
        while (count > 0 && Precedes(seats[count - 1]))
        {
            seats[count] = seats[count - 1];
            count--;
        }
        seats[count] = this;
    }

    private bool Precedes(PartyDecisionSeat other)
    {
        if (Urgent != other.Urgent) return Urgent;
        var rank = Rank.CompareTo(other.Rank);
        return rank != 0 ? rank < 0 : DueAt.CompareTo(other.DueAt) < 0;
    }
}
