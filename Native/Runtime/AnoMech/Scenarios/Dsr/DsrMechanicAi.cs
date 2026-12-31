using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

public sealed class DsrMechanicAi : IScenarioAi
{
    private float plannedAt = float.NegativeInfinity;
    private Rules.Phase plannedPhase;
    private int plannedHazards = -1;
    private Rules.Vec2[]? cachedGoals;
    private object? lastPlan;
    private readonly DsrNpcActions actions = new();
    internal object? Snapshot => lastPlan;
    internal void ClearSnapshot() => lastPlan = null;
    internal const string StrategyName = "Role-based mechanic practice (not full-duty validated)";
    public string Name => StrategyName;
    public void Update(Rules.DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<int, Vector3>? combatGoals = null, bool sourceOwnsRequiredActions = false)
    {
        if (!sourceOwnsRequiredActions) actions.TryInterrupt(encounter, world);
        if (encounter.Phase == Rules.Phase.P4Rescue && !encounter.LimitBreakUsed && world.Party.LimitBreak.FilledBars == 3)
        {
            var rescue = encounter.Timeline.FirstOrDefault(e => e.Component == "P4Haurchefant");
            if (rescue != null && encounter.Time >= rescue.At - .8f && encounter.Time <= rescue.At)
                foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
                    if (world.Party.UseLimitBreak(role, () => encounter.TankLimitBreak((int)role))) break;
        }
        if (cachedGoals == null || plannedPhase != encounter.Phase || encounter.Time < plannedAt ||
            encounter.Time - plannedAt >= 0.15f || plannedHazards != encounter.Hazards.Count)
        {
            cachedGoals = Plan(encounter, world.Party.Player != null ? (int)world.Party.PlayerRole : -1, combatGoals, out lastPlan);
            plannedAt = encounter.Time;
            plannedPhase = encounter.Phase;
            plannedHazards = encounter.Hazards.Count;
        }
        var goals = cachedGoals;
        var roles = DsrRoleGoals.Plan(encounter, world.Party.Player != null ? (int)world.Party.PlayerRole : -1);
        for (int slot = 0; slot < 8; slot++)
        {
            if (world.Party.Get(slot) is not SimPartyNpc { AiEnabled: true } bot) continue;
            if (encounter.Party[slot].PyreticUntil > encounter.Time || encounter.Party[slot].StatusStacks.ContainsKey(3480))
            { bot.StopMoving(); continue; }
            var goal = goals[slot];
            bot.MoveTo(new Vector3(goal.X, 0, goal.Y));
            if (roles.Goals.TryGetValue(slot, out var role) && role.Facing is { } facing) bot.TurnTo(facing);
            var gaze = encounter.Hazards.FirstOrDefault(h => h.Shape == Rules.Shape.Gaze && !h.Resolved && h.Resolve - encounter.Time < 2);
            if (gaze != null) bot.TurnTo(Rules.Vec2.Angle(encounter.Party[slot].Position - gaze.Origin));
        }
    }

    public static Rules.Vec2[] Plan(Rules.DsrEncounter encounter, int playerSlot = -1, IReadOnlyDictionary<int, Vector3>? combatGoals = null)
        => Plan(encounter, playerSlot, combatGoals, out _);

    private static Rules.Vec2[] Plan(Rules.DsrEncounter encounter, int playerSlot, IReadOnlyDictionary<int, Vector3>? combatGoals, out object snapshot)
    {
        var roles = DsrRoleGoals.Plan(encounter, playerSlot);
        var goals = encounter.Party.Select(p => p.Slot != playerSlot && p.Alive && p.PyreticUntil <= encounter.Time && !p.StatusStacks.ContainsKey(3480) && roles.Goals.TryGetValue(p.Slot, out var role) ? role.Position : p.Position).ToArray();
        var pending = encounter.Hazards.Where(h => !h.Resolved && h.Resolve >= encounter.Time - 0.05f && h.Resolve - encounter.Time <= 6)
            .OrderBy(h => h.Resolve).ToArray();
        var nextResolve = pending.FirstOrDefault()?.Resolve ?? encounter.Time;
        var hazards = pending.Where(h => h.Resolve <= nextResolve + 0.5f)
            .Concat(encounter.Hazards.Where(h => !h.Resolved && h.ContactOrb || h.Resolved && h.PersistentFrom <= encounter.Time && h.PersistentUntil > encounter.Time)).Distinct().ToArray();
        var routes = encounter.Party.Select(member => new DsrHazardRoutes(encounter, hazards, member.Position)).ToArray();
        var assignments = new Dictionary<int, Rules.Hazard>();
        foreach (var hazard in hazards.Where(h => !h.Resolved && !h.ContactOrb && (h.Shape is Rules.Shape.Tower or Rules.Shape.Stack))
                     .OrderBy(h => EligibleCount(encounter, h)))
        {
            var candidates = encounter.Party.Where(p => Eligible(p, hazard) && !assignments.ContainsKey(p.Slot))
                .OrderBy(p => p.Slot == hazard.TargetSlot ? -1 : Rules.Vec2.Distance(p.Position, hazard.Origin))
                .Take(hazard.RequiredCount).ToArray();
            foreach (var member in candidates)
            {
                if (member.Slot != playerSlot && member.PyreticUntil <= encounter.Time && !member.StatusStacks.ContainsKey(3480))
                    goals[member.Slot] = hazard.FollowTarget && hazard.TargetSlot >= 0 ? goals[hazard.TargetSlot] : hazard.Origin;
                assignments.Add(member.Slot, hazard);
            }
        }
        for (int iteration = 0; iteration < 3; iteration++)
        for (int slot = 0; slot < goals.Length; slot++)
        {
            var member = encounter.Party[slot];
            if (slot == playerSlot || !member.Alive || member.PyreticUntil > encounter.Time || member.StatusStacks.ContainsKey(3480)) continue;
            var cauterizeLane = DsrCauterizeRoles.Lane(encounter, member);
            var points = Candidates(encounter, hazards, member.Position);
            if (roles.Goals.TryGetValue(slot, out var preferred)) points.Add(preferred.Position);
            Rules.Vec2? combatPoint = combatGoals != null && combatGoals.TryGetValue(slot, out var destination)
                ? new Rules.Vec2(destination.X, destination.Z) : null;
            if (combatPoint is { } attackPoint && InsideArena(encounter, attackPoint)) points.Add(attackPoint);
            float Cost(Rules.Vec2 point)
            {
                if (!routes[slot].TryGet(point, out var route)) return float.PositiveInfinity;
                float cost = route.Distance;
                if (combatPoint is { } attackGoal) cost += Rules.Vec2.Distance(point, attackGoal) * 2;
                if (preferred != null) cost += Rules.Vec2.Distance(point, preferred.Position) * preferred.Weight;
                if (member.Pair >= 0 && member.Pair < goals.Length && member.Pair != playerSlot &&
                    encounter.Party[member.Pair].Alive)
                {
                    Rules.Vec2 Landing(Rules.PartyMember actor, Rules.Vec2 position)
                    {

                        var knockback = hazards.FirstOrDefault(h => !h.Resolved && h.Shape == Rules.Shape.Knockback);
                        return knockback == null || encounter.BlocksKnockback(actor, knockback) ? position : position + (position - knockback.Origin).Normalized * knockback.KnockbackDistance;
                    }
                    var separation = Rules.Vec2.Distance(Landing(member, point), Landing(encounter.Party[member.Pair], goals[member.Pair]));
                    cost += MathF.Max(0, Rules.BurningChainRules.PracticeBreakDistance - separation) * 150;
                }
                if (roles.VowHolder >= 0 && slot != roles.VowHolder && slot != roles.VowReceiver &&
                    Rules.Vec2.Distance(point, goals[roles.VowHolder]) <= 6) cost += 30000;
                if (DsrCauterizeRoles.WrongSide(encounter, member, point)) cost += 20000;
                if (cauterizeLane != null && !cauterizeLane.Contains(point)) cost += 40000;
                if (!InsideArena(encounter, point)) cost += 100000;
                if (assignments.TryGetValue(slot, out var own))
                {
                    var origin = own.FollowTarget && own.TargetSlot >= 0 ? goals[own.TargetSlot] : own.Origin;
                    if (own.TargetSlot != slot && Rules.Vec2.Distance(point, origin) > MathF.Max(0.25f, own.Radius - 0.6f)) cost += 50000;
                }
                foreach (var h in hazards)
                {
                    if (h.ContactOrb && roles.ContactOrbs?.GetValueOrDefault(slot) == h)
                    {
                        if (encounter.Time < h.ReadyAt && Rules.Vec2.Distance(point, h.Origin) <=
                            Rules.EyeOrbRules.ContactRadius(h.GildedOrb, encounter.Time - h.Start) + .3f) cost += 10000;
                        continue;
                    }
                    if (ReferenceEquals(h, cauterizeLane)) continue;
                    if (h.ActionId is 27958 or 27959 && h.TargetSlot == slot)
                    {
                        if (Rules.Vec2.Distance(point, h.Origin) < 20) cost += 10000;
                        continue;
                    }
                    if (h.ActionId == 27965 && h.FollowTarget && h.TargetSlot == slot) continue;
                    if (h.ActionId is 27961 or 27962 && slot < 2 && assignments.TryGetValue(slot, out var shared) && shared.ActionId is 27961 or 27962) continue;
                    if (h.ActionId == 27945 && h.FollowTarget && h.TargetSlot == slot) continue;
                    if (h.Label == "净化池") continue;
                    if (h.Shape == Rules.Shape.Gaze) continue;
                    if (h.Shape == Rules.Shape.Knockback)
                    {
                        if (!encounter.BlocksKnockback(member, h) &&
                            (!routes[slot].Clear(point, point + (point - h.Origin).Normalized * h.KnockbackDistance) ||
                             (point - h.Origin).Length < .5f)) cost += 30000;
                        continue;
                    }
                    if ((h.Shape is Rules.Shape.Tower or Rules.Shape.Stack) && assignments.TryGetValue(slot, out var assigned) && ReferenceEquals(assigned, h)) continue;
                    if (h.AllowOppositeBreath ? DsrWyrmsbreathRoles.OppositePartner(encounter, h, goals) == slot : (h.ExemptMask & (1 << slot)) != 0) continue;
                    if (h.Shape == Rules.Shape.Spread && h.TargetSlot == slot)
                    {
                        for (int other = 0; other < goals.Length; other++)
                            if (other != slot && encounter.Party[other].Alive && Rules.Vec2.Distance(point, goals[other]) < h.Radius + 0.6f) cost += 10000;
                        continue;
                    }
                    var centre = h.FollowTarget && h.TargetSlot >= 0 ? goals[h.TargetSlot] : h.Origin;
                    if (h.ActionId is 27958 or 27959 && h.TargetSlot >= 0)
                    {
                        var offset = point - h.Origin;
                        if (offset.Length <= h.Radius && Rules.Vec2.Dot(offset.Normalized, (goals[h.TargetSlot] - h.Origin).Normalized) >= MathF.Cos(h.HalfAngle)) cost += 10000;
                    }
                    else if (h.Contains(point + h.Origin - centre)) cost += 10000;
                    if (!h.Resolved && h.Shape == Rules.Shape.Cross)
                    {
                        var offset = point - member.Position;
                        var snapshot = member.Position + offset.Normalized * MathF.Min(offset.Length,
                            MathF.Max(0, h.Resolve - encounter.Time) * encounter.MoveSpeed);
                        if (h.Contains(snapshot)) cost += 10000;
                    }
                    if ((!routes[slot].Active || h.Shape != Rules.Shape.Circle) && h.Resolved && h.PersistentUntil > encounter.Time && !h.Contains(member.Position + h.Origin - centre))
                    {
                        var steps = Math.Max(1, (int)MathF.Ceiling(Rules.Vec2.Distance(point, member.Position) / .25f));
                        for (var step = 1; step <= steps; step++)
                            if (h.Contains(member.Position + (point - member.Position) * ((float)step / steps) + h.Origin - centre))
                            { cost += 10000; break; }
                    }
                }
                return cost;
            }
            goals[slot] = points.OrderBy(Cost).First();
        }
        snapshot = new
        {
            encounter.Time, PlayerSlot = playerSlot,
            Members = encounter.Party.Select(member => new
            {
                member.Slot, Position = Point(member.Position),
                Preferred = roles.Goals.TryGetValue(member.Slot, out var preferred) ? Point(preferred.Position) : null,
                Destination = Point(goals[member.Slot]),
                RouteActive = routes[member.Slot].Active,
                Route = routes[member.Slot].TryGet(goals[member.Slot], out var route)
                    ? new { route.Distance, Waypoint = Point(route.Waypoint) } : null,
                CombatGoal = combatGoals != null && combatGoals.TryGetValue(member.Slot, out var combat)
                    ? Point(new Rules.Vec2(combat.X, combat.Z)) : null
            }).ToArray()
        };
        for (int slot = 0; slot < goals.Length; slot++)
            if (slot != playerSlot && encounter.Party[slot].Alive && routes[slot].TryGet(goals[slot], out var route))
                goals[slot] = route.Waypoint;
        return goals;

        static object Point(Rules.Vec2 point) => new { point.X, Z = point.Y };
    }

    private static bool Eligible(Rules.PartyMember member, Rules.Hazard hazard)
        => member.Alive && (hazard.AllowedMask & (1 << member.Slot)) != 0 && (!hazard.TankOnly || member.Slot < 2)
           && (hazard.ActionId != 27972 || member.Slot % 2 == 0) && (hazard.ActionId != 27970 || member.Slot % 2 == 1)
           && (hazard.RequiredEyeColor.Length == 0 || hazard.RequiredEyeColor == member.EyeColor);

    private static int EligibleCount(Rules.DsrEncounter encounter, Rules.Hazard hazard)
        => encounter.Party.Count(p => Eligible(p, hazard));

    private static bool InsideArena(Rules.DsrEncounter encounter, Rules.Vec2 point)
        => encounter.IsSquare
            ? MathF.Max(MathF.Abs(point.X), MathF.Abs(point.Y)) <= encounter.ArenaRadius - 1
            : point.Length <= encounter.ArenaRadius - 1;

    private static List<Rules.Vec2> Candidates(Rules.DsrEncounter encounter, Rules.Hazard[] hazards, Rules.Vec2 current)
    {
        var points = new List<Rules.Vec2> { current };
        for (int x = -20; x <= 20; x += 2)
        for (int z = -20; z <= 20; z += 2)
        {
            var point = new Rules.Vec2(x, z);
            if (InsideArena(encounter, point)) points.Add(point);
        }
        foreach (var hazard in hazards)
        {
            points.Add(hazard.Origin);
            if (!hazard.Resolved && hazard.Shape == Rules.Shape.Knockback)
                for (int i = 0; i < 64; i++)
                    points.Add(hazard.Origin + Rules.Vec2.Direction(i * MathF.Tau / 64) * 2);
            for (int i = 0; i < 16; i++)
            {
                var direction = Rules.Vec2.Direction(i * MathF.Tau / 16);
                points.Add(hazard.Origin + direction * MathF.Max(0, hazard.Radius - 0.7f));
                points.Add(hazard.Origin + direction * (hazard.Radius + 0.7f));
                if (hazard.InnerRadius > 0) points.Add(hazard.Origin + direction * (hazard.InnerRadius - 0.7f));
            }
        }
        return points;
    }
}

