using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Game.Ai;

// Drives slot-ordered party movement from a scenario's position functions.
// Owns jitter, run speed, and event scheduling. Position functions return an
// AiMove whose entries are scenario-local XZ coords — same space MoveTo
// consumes, so AiManager forwards them as-is. Eye-spawn flip and slot
// reordering are handled inside the AiMove before it reaches here.
public sealed class AiManager
{
    // Measured in-game.
    internal const float RunSpeed = 6.5f;
    public const float SprintSpeed = 8.3f;
    internal const float SteeredRunSpeed = 3.4f;
    private const float DefaultJitter = 0.3f;
    // Move's deadline math leaves zero margin, and a move needing speed within a hair of RunSpeed
    // arrives short. Only ever makes arrival earlier.
    private const float MoveDeadlineSafetyMargin = 0.25f;

    private readonly SimWorld world;

    private readonly LinkedList<MovementOrder> scheduledMoves = [];

    public AiManager(SimWorld world)
    {
        this.world = world;
    }

    public float NextScheduledMoveIn(SimCharacter member) => NextMoveIn(member, immediateOnly: false);

    public float NextImmediateMoveIn(SimCharacter member) => NextMoveIn(member, immediateOnly: true);

    private float NextMoveIn(SimCharacter member, bool immediateOnly)
    {
        if (member is not ISimPartyMember seat || !ReferenceEquals(world.Party.Get(seat.Role), member))
            return float.MaxValue;
        var now = world.Events.Elapsed;
        var next = float.MaxValue;
        foreach (var order in scheduledMoves)
        {
            if (order.At <= now || order.At >= next) continue;
            if (immediateOnly && !order.MustLeaveImmediately(world, member)) continue;
            if (order.ChangesPosition(seat.Role, member.Position)) next = order.At;
        }
        if (!immediateOnly && member.PlannedDepartureAt is { } departure)
            next = Math.Min(next, Math.Max(now, departure));
        return next == float.MaxValue ? float.MaxValue : next - now;
    }

    /// <summary>Schedule a party movement.</summary>
    /// <param name="arrivalTime">If not empty, this is expected arrival time for bots. They will sprint if there is not enough time to walk, and they will leave as late as possible otherwise</param>
    /// <param name="sprint">Ignored if arrivalTime is set. Sprint towards target instead of walking</param>
    public void Move(float time, Func<IAiMove> positions, float jitter = DefaultJitter, float? arrivalTime = null,
        bool sprint = false, bool precise = false, Func<SimCharacter, bool>? useArrivalTime = null, float? casterArrivalTime = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Move(time, positions, null, jitter, arrivalTime, sprint, precise, useArrivalTime, casterArrivalTime, file, line);

    // A per-member snapshot deadline on the same clock as arrivalTime. A selected member gets
    // the order as soon as the window opens and may spend the remaining travel slack on a cast.
    internal void Move(float time, Func<IAiMove> positions, Func<SimCharacter, float?>? castWindowEnd, float jitter = DefaultJitter,
        float? arrivalTime = null, bool sprint = false, bool precise = false, Func<SimCharacter, bool>? useArrivalTime = null,
        float? casterArrivalTime = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var order = new MovementOrder(world.Events.Elapsed, time, positions, jitter, arrivalTime, sprint, precise,
            useArrivalTime, casterArrivalTime, castWindowEnd, file, line);
        var pending = scheduledMoves.AddLast(order);
        world.Events.AddTracked(time, () => Dispatch(order), () => scheduledMoves.Remove(pending), file, line);
    }

    private void Dispatch(MovementOrder order)
    {
        var positions = order.Positions();
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (positions[(int)role] is not { } local || !member.IsAlive()) continue;
            var arrival = order.ArrivalFor(member);
            var planned = new Vector3(local.X, 0f, local.Y);
            if (member is SimPlayer player) world.Teaching.Point(player.Role, planned, order.RequestedAt + arrival);
            var target = Jitter(planned, order.Jitter);
            var distance = Vector2.Distance(new(member.Position.X, member.Position.Z), new(target.X, target.Z));
            var travel = PlanTravel(order, member, arrival, distance);
            var speed = TravelSpeed(world, member, distance, travel.Sprint);
            member.CastMoveDeadline = null;
            member.CastMovePauseRemaining = 0;
            var safeUntil = order.SafeUntil(member, arrival);
            var delay = safeUntil.HasValue || travel.CastDeadline.HasValue ? 0 : travel.Delay;
            LogMovement(order.Time, role, member, local, target, distance, speed, delay);
            var walk = new PartyWalk(world, role, member, target, speed, order.Precise, travel.Steered,
                safeUntil, travel.CastDeadline, order.Time);
            if (delay <= 0)
            {
                walk.Start();
                continue;
            }
            var departure = world.Events.Elapsed + delay;
            member.PlannedDepartureAt = departure;
            world.Events.AddTracked(delay, walk.Start, ReleaseDeparture, order.File, order.Line);

            void ReleaseDeparture()
            {
                if (member.PlannedDepartureAt == departure) member.PlannedDepartureAt = null;
            }
        }
    }

    private readonly record struct Travel(bool Sprint, float Delay, bool Steered, float? CastDeadline);

    private Travel PlanTravel(MovementOrder order, SimCharacter member, float? arrival, float distance)
    {
        var policy = world.Numbers as IPartyNavigation;
        var steered = member.SimulatedWalk?.AssignToOwner == true ||
            member is SimPlayer player && world.Party.IsBotDriven(player) &&
            (player.PlanSteeredArrival || policy?.UseSteeredArrival == true);
        var (sprint, delay) = arrival is not { } at ? (order.Sprint, 0f) : steered
            ? PlanArrival(distance, order.RequestedAt + at - world.Events.Elapsed - .5f, SteeredRunSpeed)
            : PlanArrival(distance, at - order.Time - MoveDeadlineSafetyMargin, RunSpeed);
        var deadline = policy?.CastDeadline(world.Party, member, order.CasterArrival, arrival);
        var sprintForCast = deadline.HasValue && distance >= 12f && !member.Casting.IsCasting;
        return new(sprint || sprintForCast, delay, steered, deadline);
    }

    private static void LogMovement(float time, PartyRole role, SimCharacter member, Vector2 local, Vector3 target,
        float distance, float speed, float delay)
    {
        DiagnosticLog.Info($"[AiManager] Move@{time:F1}: {role} ({member.Position.X:F1},{member.Position.Z:F1}) -> " +
            $"({target.X:F1},{target.Z:F1}) for ({local.X:F2},{local.Y:F2}) {distance:F1}y" +
            $"{(speed == SprintSpeed ? " sprinting" : "")}{(delay > 0f ? $", leaving in {delay:F2}s" : "")}.");
    }

    internal static float TravelSpeed(SimWorld world, SimCharacter member, float distance, bool sprint)
    {
        if (world.Numbers is IPartyNavigation policy && policy.TravelSpeed(world, member, distance, sprint) is { } speed)
            return speed;
        if (member.SimulatedWalk is { AssignToOwner: true } walk)
        {
            if (sprint && distance > .4f && !member.HasStatus(50)) walk.RequestSprint(world.Events.Elapsed);
            return sprint || member.HasStatus(50) ? SprintSpeed : RunSpeed;
        }
        if (sprint && member is ISimPartyMember seat) seat.UseSprint(distance / SprintSpeed + 1f);
        return sprint ? SprintSpeed : RunSpeed;
    }

    // Walk, leaving as late as still arrives in time; sprint now if walking can't make it.
    private static (bool Sprint, float Delay) PlanArrival(float dist, float available, float speed)
    {
        var slack = available - dist / speed;
        return slack >= 0f ? (false, slack) : (true, 0f);
    }

    public void Automarker(float time, Func<Dictionary<PartyRole, Sign>> mapping, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0, object? owner = null)
    {
        world.Events.Add(time, () =>
        {
            if (owner == null) world.Party.ClearAutomaticMarks();
            else world.Party.ClearOwnedMarks(owner);
            var marks = mapping();
            AnoMech.Core.DiagnosticLog.Info($"[AiManager] Automarker@{time:F1}: [{string.Join(", ", marks.Select(kv => $"{kv.Key}={kv.Value}"))}].");
            foreach (var (role, sign) in marks)
                if (world.Party.Get(role) is { } member && member.IsAlive())
                {
                    if (owner == null) world.Party.Mark(sign, member);
                    else world.Party.TryMarkUnassigned(sign, member, owner);
                }
        }, file, line);
    }

    private Vector3 Jitter(Vector3 target, float radius)
    {
        var rng = world.Stream("ai-jitter");
        var theta = rng.NextDouble() * 2.0 * Math.PI;
        var r = radius * MathF.Sqrt((float)rng.NextDouble());
        return new Vector3(
            target.X + r * MathF.Cos((float)theta),
            target.Y,
            target.Z + r * MathF.Sin((float)theta));
    }
}
