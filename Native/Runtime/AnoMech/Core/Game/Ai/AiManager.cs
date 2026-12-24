using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;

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

    private readonly List<(float At, Func<SimCharacter, bool> Applies)> immediateMoves = [];

    private readonly List<(float At, Func<SimCharacter, bool> Applies)> scheduledMoves = [];
    public float NextScheduledMoveIn(SimCharacter member)
    {
        var now=world.Events.Elapsed;
        var next=scheduledMoves.Where(m=>m.At>now&&m.Applies(member)).Select(m=>m.At).DefaultIfEmpty(float.MaxValue).Min();
        if (member.PlannedDepartureAt is { } departure) next=Math.Min(next,Math.Max(now,departure));
        return next==float.MaxValue?float.MaxValue:next-now;
    }

    // Read-only cast forecast; actual movement still executes at its original time.
    public float NextImmediateMoveIn(SimCharacter member)
    {
        var now = world.Events.Elapsed;
        var next = float.MaxValue;
        foreach (var move in immediateMoves)
            if (move.At > now && move.At < next && move.Applies(member)) next = move.At;
        return next == float.MaxValue ? float.MaxValue : next - now;
    }

    public AiManager(SimWorld world)
    {
        this.world = world;
    }

    private bool UsesCasterArrival(SimCharacter member, DragonsongFight? fight) =>
        fight is { SourceOwnsActions: true } && (fight.HasFinalRaidPlan90 || fight.SourceOwnsP1Support) &&
        member is SimPartyNpc npc &&
        world.Party.SwapJobSeat(npc.Role) is PartyRole.CasterDps or PartyRole.RegenHealer or PartyRole.ShieldHealer;

    /// <summary>Schedule bots movement</summary> 
    /// <param name="arrivalTime">If not empty, this is expected arrival time for bots. They will sprint if there is not enough time to walk, and they will leave as late as possible otherwise</param>
    /// <param name="sprint">Ignored if arrivalTime is set. Sprint towards target instead of walking</param>
    public void Move(float time, Func<IAiMove> positions, float jitter = DefaultJitter, float? arrivalTime = null, bool sprint = false, bool precise = false, Func<SimCharacter, bool>? useArrivalTime = null, float? casterArrivalTime = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Move(time, positions, null, jitter, arrivalTime, sprint, precise, useArrivalTime, casterArrivalTime, file, line);

    // A per-member snapshot deadline on the same clock as arrivalTime. A selected member gets
    // the order as soon as the window opens and may spend the remaining travel slack on a cast.
    internal void Move(float time, Func<IAiMove> positions, Func<SimCharacter, float?>? castWindowEnd, float jitter = DefaultJitter,
        float? arrivalTime = null, bool sprint = false, bool precise = false, Func<SimCharacter, bool>? useArrivalTime = null,
        float? casterArrivalTime = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var requestedAt = world.Events.Elapsed;
        scheduledMoves.Add((requestedAt + time, member =>
            Enumerable.Range(0,8).Any(slot=>world.Party.Get(slot)==member && positions()[slot] is{} spot &&
                Vector2.Distance(new(member.Position.X,member.Position.Z),spot)+jitter>(precise?.05f:.4f))));
        immediateMoves.Add((world.Events.Elapsed + time, member =>
            (arrivalTime == null || useArrivalTime?.Invoke(member) == false) &&
            (!casterArrivalTime.HasValue || !UsesCasterArrival(member, DragonsongFight.Of(world))) &&
            Enumerable.Range(0, 8).Any(slot => world.Party.Get(slot) == member && positions()[slot] is { } spot &&
                Vector2.Distance(new(member.Position.X, member.Position.Z), spot) + jitter > (precise ? .05f : .4f))));
        world.Events.Add(time, () =>
        {
            var move = positions();
            for (int i = 0; i < 8; i++)
            {
                if (move[i] is not { } local) continue;
                var member = world.Party.Get(i);
                if (member == null || !member.IsAlive()) continue;
                var scheduledArrival = useArrivalTime?.Invoke(member) == false ? null : arrivalTime;
                var planned = new Vector3(local.X, 0f, local.Y);
                if (member is SimPlayer controlled) world.Teaching.Point(controlled.Role, planned, requestedAt + scheduledArrival);
                var target = Jitter(planned, jitter);
                var partyMember = member as ISimPartyMember;
                var role = partyMember?.Role.ToString() ?? $"slot{i}";
                var dist = Vector2.Distance(new Vector2(member.Position.X, member.Position.Z), new Vector2(target.X, target.Z));
                var fight = DragonsongFight.Of(world);
                var steered = member.SimulatedWalk?.AssignToOwner == true || member is SimPlayer player && world.Party.IsBotDriven(player) &&
                    (player.PlanSteeredArrival || fight is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } or
                        { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true });
                var (sprinting, delay) = scheduledArrival is { } arrival
                    ? steered ? PlanArrival(dist, requestedAt + arrival - world.Events.Elapsed - .5f, SteeredRunSpeed)
                        : PlanArrival(dist, arrival - time - MoveDeadlineSafetyMargin, RunSpeed)
                    : (sprint, 0f);
                var caster = UsesCasterArrival(member, fight);
                var casterDeadline = caster ? casterArrivalTime : null;
                // Iaijutsu can already be casting when Thordan's opening stack is assigned.
                // Only an explicitly timed move may wait for the stationary part of the cast.
                if (casterArrivalTime.HasValue && member is SimPartyNpc { ClassJob: 34, Casting.IsCasting: true } &&
                    fight is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true })
                    casterDeadline = casterArrivalTime;
                if (caster && fight is { SourceOwnsActions: true, HasFinalRaidPlan90: true }) casterDeadline ??= scheduledArrival;
                // On a known safe reposition, Sprint can free enough travel time for another spell.
                var requestSprint = sprinting || casterDeadline.HasValue && dist >= 12f && !member.Casting.IsCasting;
                var speed = TravelSpeed(world, member, dist, requestSprint);
                member.CastMoveDeadline = null;
                member.CastMovePauseRemaining = 0;
                float? safeUntil = scheduledArrival is { } latest && castWindowEnd?.Invoke(member) is { } end
                    ? requestedAt + MathF.Min(end, latest) : null;
                if (casterDeadline.HasValue || safeUntil.HasValue) delay = 0;
                // `for`: the spot before the jitter, which each client rolls on its own stream.
                AnoMech.Core.DiagnosticLog.Info($"[AiManager] Move@{time:F1}: {role} ({member.Position.X:F1},{member.Position.Z:F1}) -> ({target.X:F1},{target.Z:F1}) for ({local.X:F2},{local.Y:F2}) {dist:F1}y{(speed == SprintSpeed ? " sprinting" : "")}{(delay > 0f ? $", leaving in {delay:F2}s" : "")}.");
                void Walk()
                {
                    // Cast admission uses PlannedDepartureAt; a mechanic's departure cannot wait for a later cast.
                    member.PlannedDepartureAt = null;
                    if (precise) member.MovePreciselyTo(target, speed);
                    else member.MoveTo(target, speed);
                    // A bounded move may start while the previous offensive cast is still running.
                    // Preserve only the remaining stationary portion when its travel deadline permits it.
                    var remaining = (safeUntil - world.Events.Elapsed) ?? (casterDeadline - time);
                    if (remaining is not { } duration || member.MoveDestination == null) return;
                    member.CastMoveDeadline = safeUntil ?? (world.Events.Elapsed + casterDeadline - time);
                    // A cast can outlast Sprint. Only promise the speed available through the deadline.
                    member.CastMoveSpeed = steered && safeUntil.HasValue ? SteeredRunSpeed :
                        member.LimitSprintSpeed && member.FindStatus(50)?.RemainingTime < duration ? RunSpeed : speed;
                    var castRemaining = safeUntil.HasValue ? world.Party.CastRemainingForNavigation(member)
                        : member.Casting.IsCasting ? member.Casting.Total * (1 - member.Casting.Progress) : 0f;
                    if (castRemaining <= 0) return;
                    if (safeUntil.HasValue && Combat.CombatCastMovement.CanWalkDuringCast(member) &&
                        !world.Party.IsUsingLimitBreak(member) && !UserActions.LimitBreakHandler.IsLimitBreak(member.Casting.ActionId)) return;
                    member.TryPauseNavigationForCast(world.Events.Elapsed, castRemaining);
                }
                if (delay > 0f)
                {
                    member.PlannedDepartureAt = world.Events.Elapsed + delay;
                    world.Events.Add(delay, Walk, file, line);
                }
                else Walk();
            }
        }, file, line);
    }

    internal static float TravelSpeed(SimWorld world, SimCharacter member, float distance, bool sprint)
    {
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } fight)
            return fight.NavigationSpeed(world, member, distance, sprint);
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
            if (owner == null) world.Party.ClearMarks();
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
