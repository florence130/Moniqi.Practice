using System;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game.Ai;

internal interface IPartyNavigation
{
    bool UseSteeredArrival { get; }
    bool UsesCasterArrival(SimParty party, SimCharacter member);
    float? CastDeadline(SimParty party, SimCharacter member, float? casterArrival, float? arrival);
    float? TravelSpeed(SimWorld world, SimCharacter member, float distance, bool sprint);
}

internal sealed record MovementOrder(float RequestedAt, float Time, Func<IAiMove> Positions, float Jitter,
    float? Arrival, bool Sprint, bool Precise, Func<SimCharacter, bool>? UseArrival, float? CasterArrival,
    Func<SimCharacter, float?>? CastWindowEnd, string File, int Line)
{
    internal float At => RequestedAt + Time;

    internal float? ArrivalFor(SimCharacter member) => UseArrival?.Invoke(member) == false ? null : Arrival;

    internal bool MustLeaveImmediately(SimWorld world, SimCharacter member)
    {
        if (Arrival.HasValue && UseArrival?.Invoke(member) != false) return false;
        return !CasterArrival.HasValue || world.Numbers is not IPartyNavigation policy ||
            !policy.UsesCasterArrival(world.Party, member);
    }

    internal bool ChangesPosition(PartyRole role, Vector3 position)
    {
        if (Positions()[(int)role] is not { } destination) return false;
        var origin = new Vector2(position.X, position.Z);
        return Vector2.Distance(origin, destination) + Jitter > (Precise ? .05f : .4f);
    }

    internal float? SafeUntil(SimCharacter member, float? arrival) =>
        arrival is { } latest && CastWindowEnd?.Invoke(member) is { } end ? RequestedAt + MathF.Min(end, latest) : null;
}
