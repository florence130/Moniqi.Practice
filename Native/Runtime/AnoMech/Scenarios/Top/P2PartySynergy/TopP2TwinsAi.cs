using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

internal static class TopP2TwinsAi
{
    internal static bool West(PartyRole role) => role is MainTank or RegenHealer or ShieldHealer or PhysRangedDps;

    internal static void Opening(AiManager ai, SimParty party)
    {
        ai.Move(0, OpeningGroups, jitter: 0, precise: true);
        ai.Move(TopP2Twins.FirewallActiveAt + .2f, () => LightParties(party, true, tanksOnly: true), jitter: .1f);
        ai.Move(10.4f, () => LightParties(party, true, nonTanksOnly: true), jitter: .1f);
        ai.Move(17, () => LightParties(party, false), jitter: .1f);
    }

    // Register this order on the Synergy clock only once its direction is known.
    internal static void Regroup(AiManager ai, TopP2PartySynergyState state, bool numerical,
        Func<ISimPartyMember?> maleHolder)
    {
        ai.Move(35.05f, () => AiMove.All(new(0, -6.5f)).ApplyPositions(state.NewNorthB.Apply),
            jitter: .2f, arrivalTime: numerical ? TopP2PartySynergyScenario.TargetableAgainAt : null);
        // Lead M across the edge of the center target ring. Only the tank
        // gets a destination here, never the boss. F holds her position.
        ai.Move(37.65f, () => maleHolder() is { } tank && tank.Role.IsTank()
            ? AiMove.Single(tank.Role, new(1.6f, 4.4f)).ApplyPositions(state.NewNorthB.Apply)
            : AiMove.Create().NaturalOrder(), jitter: .15f);
        ai.Move(41.95f, () =>
        {
            var tank = maleHolder()?.Role;
            return AiMove.Create(Enum.GetValues<PartyRole>()
                .Select(role => role == tank ? (Vector2?)null : new Vector2(0, -2)).ToArray()).NaturalOrder();
        }, _ => 45f, jitter: .2f, arrivalTime: 45f);
        ai.Move(45.8f, () => AiMove.All(new(0, -2)), jitter: .2f);
    }

    private static IAiMove OpeningGroups() => AiMove.Create(
        new(-4.7f, -1.5f), new(4.7f, -1.5f),
        new(-4.7f, 1.5f), new(-4.2f, 2.6f),
        new(5.25f, 0), new(4.7f, 1.5f),
        new(-5.25f, 0), new(4.2f, 2.6f)).NaturalOrder();

    private static IAiMove LightParties(SimParty party, bool spread, bool tanksOnly = false, bool nonTanksOnly = false)
    {
        var seats = new Vector2?[8];
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (tanksOnly && !role.IsTank() || nonTanksOnly && role.IsTank()) continue;
            var member = party.Get(role);
            var west = member?.FindStatus(TopConstants.StatusId.PacketFilterF) is { Hidden: false } ||
                member?.FindStatus(TopConstants.StatusId.PacketFilterM) is not { Hidden: false } && West(role);
            seats[(int)role] = new(west ? -4 : 4, role.IsTank() ? (spread ? -7 : -1) : 2);
        }
        return AiMove.Create(seats).NaturalOrder();
    }

    internal static void Limitless(AiManager ai, TopP2LimitlessState state)
    {
        var bait = Direction.N.RotateRad(MathF.PI / 8);
        ai.Move(5.3f, () => AiMove.All(new(0, -7.5f)).ApplyPositions(bait.Apply),
            _ => 9.45f, jitter: 0, arrivalTime: 9.45f, precise: true);
        ai.Move(10.6f, () => Collect(state, true), jitter: 0, precise: true);
        ai.Move(11.2f, () => Collect(state, false), jitter: 0, precise: true);
        // Get both receivers clear before moving the six players across the
        // passable lines. Waiting until the last moment can give a line back.
        ai.Move(12.1f, () => Dodge(state, tanks: true), jitter: 0, precise: true);
        ai.Move(13.1f, () => Dodge(state, tanks: false), jitter: 0, precise: true);
        ai.Move(18.9f, () => AiMove.All(Vector2.Zero), _ => 24f,
            jitter: .12f, arrivalTime: 24f, useArrivalTime: member => member is ISimPartyMember seat && !seat.Role.IsTank());
        ai.Move(24.4f, () => Baits(state, false), _ => 29.1f, jitter: .12f, arrivalTime: 29.1f);
        ai.Move(29.9f, () => Baits(state, true), _ => 32.15f, jitter: .12f, arrivalTime: 32.15f);
        ai.Move(33.2f, () => AiMove.All(new(0, -3)), _ => 37.5f, jitter: .3f, arrivalTime: 37.5f);
    }

    private static IAiMove Collect(TopP2LimitlessState state, bool releaseWrong)
    {
        var seats = new Vector2?[8];
        void Position(PartyRole tank, SimTether? line, SimTether? other)
        {
            if (line?.A == null || line.B == null) return;
            var wrong = other?.B is ISimPartyMember holder && holder.Role == tank;
            if (wrong && !releaseWrong) return;
            var beam = wrong ? other! : line;
            var from = beam.B!.Placement().Position2;
            var toward = beam.A!.Placement().Position2 - from;
            if (toward.LengthSquared() < .01f) return;
            seats[(int)tank] = from + Vector2.Normalize(toward) * (wrong ? -1.5f : 1.5f);
        }
        Position(MainTank, state.NorthLine, state.SouthLine);
        Position(OffTank, state.SouthLine, state.NorthLine);
        return AiMove.Create(seats).NaturalOrder();
    }

    private static IAiMove Dodge(TopP2LimitlessState state, bool tanks)
    {
        var seats = new Vector2?[8];
        var side = MathF.Sign(state.North.Position.X);
        var arrow = state.Arrow is { } aim ? new AoeQuery(TopConstants.ActionId.SagittariusArrow, aim) : (AoeQuery?)null;
        bool Clear(Vector2 p) => arrow == null || arrow.Value.SignedDistance(new(p.X, 0, p.Y)) > .65f;
        static bool OutsideFan(Placement clone, Vector2 tank, Vector2 other)
        {
            var facing = clone.Face(new Vector3(tank.X, 0, tank.Y));
            return new AoeQuery(TopConstants.ActionId.BladedanceHit, facing, size: MathF.PI / 4)
                .SignedDistance(new(other.X, 0, other.Y)) > .65f;
        }
        Vector2 Ring(float x) => new(side * x, -MathF.Sqrt(19 * 19 - x * x));
        ReadOnlySpan<float> offsets = [0f, 3.25f, 6.5f, 8.5f, 10.5f, 12f];
        ReadOnlySpan<Vector2> groups = [Vector2.Zero, new(-4.5f, 0), new(4.5f, 0),
            new(-5, 5), new(5, -5), new(-6.5f, 0), new(6.5f, 0), new(-5, -5), new(5, 5)];
        foreach (var spot in groups)
        {
            if (!Clear(spot)) continue;
            foreach (var x in offsets)
            {
                var north = Ring(x);
                if (!Clear(north) || !OutsideFan(state.North, north, spot)) continue;
                foreach (var y in offsets)
                {
                    var south = -Ring(y);
                    if (!Clear(south) || !OutsideFan(state.South, south, spot) ||
                        !OutsideFan(state.North, north, south) || !OutsideFan(state.South, south, north)) continue;
                    if (!tanks) Array.Fill(seats, spot);
                    seats[(int)MainTank] = tanks ? north : null;
                    seats[(int)OffTank] = tanks ? south : null;
                    return AiMove.Create(seats).NaturalOrder();
                }
            }
        }
        return AiMove.Create(seats).NaturalOrder();
    }

    private static IAiMove Baits(TopP2LimitlessState state, bool afterCharge)
    {
        var seats = new Vector2?[8];
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (state.Meteors.Contains(role)) seats[(int)role] = new(0, 7.5f);
            else if (!afterCharge && role.IsTank()) seats[(int)role] = new(role == MainTank ? -3.8f : 3.8f, -7);
            else if (afterCharge && state.Charged == role) seats[(int)role] = new(role == MainTank ? -8 : 8, 4);
            else seats[(int)role] = Vector2.Zero;
        }
        return AiMove.Create(seats).NaturalOrder().ApplyPositions(state.Shield.Apply);
    }
}
