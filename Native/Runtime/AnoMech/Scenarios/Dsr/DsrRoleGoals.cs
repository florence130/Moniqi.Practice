using System;
using System.Collections.Generic;
using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrRoleGoals
{
    internal sealed record Goal(Rules.Vec2 Position, float Weight = 100, float? Facing = null);
    internal sealed record PlanResult(Dictionary<int, Goal> Goals, int VowHolder = -1, int VowReceiver = -1,
        IReadOnlyDictionary<int, Rules.Hazard>? ContactOrbs = null);

    internal static PlanResult Plan(Rules.DsrEncounter e, int playerSlot = -1)
    {
        var goals = new Dictionary<int, Goal>();
        var contact = DsrContactOrbRoles.Plan(e, playerSlot);
        foreach (var (slot, point) in contact.Goals) goals[slot] = new(point, 2000);
        if (e.CurrentCast("SerAdelphel") is { Interruptible: true } && e.Actors.FirstOrDefault(actor => actor.Key == "SerAdelphel") is { } knight)
            foreach (var p in e.Party.Take(2)) goals[p.Slot] = new(knight.Position, 300);
        if (e.Phase == Rules.Phase.P1Knights && e.CurrentCast("SerCharibert") is { ActionId: 25309, TargetSlot: >= 0 } blaze &&
            e.Cues.LastOrDefault(cue => cue.Kind == "Resolve" && cue.ActionId == 25297) is { TargetSlot: >= 0 } bash)
            foreach (var p in e.Party.Where(p => p.Alive && p.Slot != bash.TargetSlot && p.Slot != playerSlot))
                goals[p.Slot] = new(e.Party[blaze.TargetSlot].Position, 200);
        if (e.Phase == Rules.Phase.P2Thordan)
            foreach (var prey in e.Party.Where(p => p.MeteorUntil > e.Time))
                goals[prey.Slot] = new(Rules.Vec2.Direction(Rules.Vec2.Angle(prey.Position) + .4f) * 18, 20000);
        if (e.Phase == Rules.Phase.P3Nidhogg)
        {
            var jump = e.Hazards.FirstOrDefault(h => !h.Resolved && h.ActionId is (26382 or 26383 or 26384) && h.Resolve - e.Time <= 8);
            var nextJump = e.Timeline.FirstOrDefault(t => t.Component == "P3DiveFromGrace" && t.Name.Contains("Jump") && t.At > e.Time && t.At - e.Time <= 3);
            if (jump != null || nextJump != null)
            {
                var wave = jump != null ? e.Party[jump.TargetSlot].JumpOrder : nextJump!.Name.Contains("2") ? 2 : 3;
                var group = e.Party.Where(p => p.JumpOrder == wave).OrderBy(p => p.Slot).ToArray();
                for (var i = 0; i < group.Length; i++)
                {
                    var p = group[i];
                    var index = group.Any(p => p.JumpDirection != 0) ? p.JumpDirection + 1 : i;
                    var point = index switch { 0 => new Rules.Vec2(7, 0), 2 => new Rules.Vec2(-7, 0), _ => new Rules.Vec2(0, 7) };
                    goals[p.Slot] = new(point, 200, MathF.PI / 2);
                }
                foreach (var p in e.Party.Where(p => p.JumpOrder != wave)) goals[p.Slot] = new(new(0, -7), 100);
            }
        }
        if (e.Phase == Rules.Phase.P4Eyes)
        {
            if (e.Time >= Rules.SoulRules.MarkAt && e.Time < Rules.SoulRules.GrantAt)
                foreach (var p in e.Party.Where(p => p.Alive && p.Slot != playerSlot))
                    goals[p.Slot] = new(Rules.SoulRules.AlphinaudPosition, 2000);
            var used = new HashSet<int>();
            foreach (var red in e.Party.Where(p => p.Alive && p.EyeColor == "Red" && e.RecentMirageTargets.Contains(p.Slot) && p.SwapLockedUntil <= e.Time))
            {
                var blue = e.Party.Where(p => p.Alive && p.EyeColor == "Blue" && !e.RecentMirageTargets.Contains(p.Slot) &&
                    p.SwapLockedUntil <= e.Time && !used.Contains(p.Slot)).OrderBy(p => Rules.Vec2.Distance(p.Position, red.Position)).FirstOrDefault();
                if (blue == null) continue;
                var meeting = red.Slot == playerSlot ? red.Position : blue.Slot == playerSlot ? blue.Position : (red.Position + blue.Position) / 2;
                goals[red.Slot] = new(meeting, 200); goals[blue.Slot] = new(meeting, 200); used.Add(blue.Slot);
            }
        }
        if (e.Phase is Rules.Phase.P1Knights or Rules.Phase.P5Thordan)
        {
            var pairs = e.Party.Where(p => p.Pair > p.Slot).OrderBy(p => p.Slot).ToArray();
            for (var pair = 0; pair < pairs.Length; pair++)
            {
                var p = pairs[pair]; var point = Rules.Vec2.Direction((p.ChainBearing >= 0 ? p.ChainBearing : pair) * MathF.PI / 4) * 18;
                goals[p.Slot] = new(point, 150); goals[p.Pair] = new(point * -1, 150);
            }
            var claimedPools = new HashSet<Rules.Hazard>();
            foreach (var p in e.Party.Where(p => p.Alive && p.Doom))
            {
                var pool = e.Hazards.Where(h => h.Label == "净化池" && !h.Consumed && !claimedPools.Contains(h))
                    .OrderBy(h => Rules.Vec2.Distance(p.Position, h.Origin)).FirstOrDefault();
                if (pool != null) { goals[p.Slot] = new(pool.Origin, 2000); claimedPools.Add(pool); }
            }
        }
        foreach (var (slot, point) in DsrWyrmsbreathRoles.Plan(e)) goals[slot] = new(point, 200);
        if (e.Phase == Rules.Phase.P6Dragons &&
            (e.Casts.Any(c => c.ActionId is 27969 or 27971) || e.Hazards.Any(h => !h.Resolved && h.ActionId is 27970 or 27972)))
            foreach (var p in e.Party) goals[p.Slot] = new(new(p.Slot % 2 == 0 ? -10 : 10, 0), 150);
        foreach (var (slot, point) in DsrWrothFlameRoles.Plan(e)) goals[slot] = new(point, 200);
        if (e.Phase == Rules.Phase.P6Dragons &&
            (e.Casts.Any(c => c.ActionId == 27974) || e.Hazards.Any(h => !h.Resolved && h.ActionId is 27974 or 27975)))
            foreach (var p in e.Party) goals[p.Slot] = new(e.Party[2].Position, 150);
        foreach (var (slot, point) in DsrHallowedPlumeRoles.Plan(e)) goals[slot] = new(point, 200);
        foreach (var p in e.Party)
            if (DsrCauterizeRoles.Lane(e, p) is { } lane)
                goals[p.Slot] = new(DsrCauterizeRoles.Position(lane, p), 200);
        if (e.Phase == Rules.Phase.P6Dragons && e.MortalVowHolder >= 0)
        {
            var next = e.Timeline.FirstOrDefault(t => t.Component == "P6MortalVow" && !t.Name.Contains("apply") && t.At > e.Time);
            if (next != null && next.At - e.Time <= 8 &&
                !e.Hazards.Any(h => !h.Resolved && h.ActionId is 29739 or 29740 && h.Resolve < next.At))
            {
                var order = e.MortalVowPasses switch { 0 => new[] { 0, 1 }, 1 => new[] { 1, 0 }, 2 => new[] { 4, 5 }, _ => new[] { 6, 7 } };
                var receiver = order.FirstOrDefault(slot => slot != e.MortalVowHolder && e.Party[slot].Alive && e.Party[slot].AtonementUntil <= e.Time, -1);
                if (receiver >= 0)
                {
                    var holder = e.MortalVowHolder;
                    var meeting = holder == playerSlot ? e.Party[holder].Position : receiver == playerSlot ? e.Party[receiver].Position :
                        (e.Party[holder].Position + e.Party[receiver].Position) / 2;
                    goals[holder] = new(meeting, 300); goals[receiver] = new(meeting, 300);
                    return new(goals, holder, receiver);
                }
            }
        }
        if (e.Phase == Rules.Phase.P7DragonKing)
        {
            var flares = e.Timeline.Where(t => t.Component == "P7GigaflaresEdge" && t.Name.StartsWith("Gigaflare ") && t.At > e.Time)
                .Take(2).ToArray();
            if (flares.Length > 0 && flares[0].At - e.Time <= 6)
            {
                var sources = flares.Where(t => t.At - flares[0].At <= 4.1f)
                    .Select(t => Rules.Vec2.Direction((t.Name.EndsWith("1") ? 0 : t.Name.EndsWith("2") ? 1 : 2) * 2.0944f) * 15).ToArray();
                var safe = new List<Rules.Vec2>();
                for (var x = -19; x <= 19; x++)
                    for (var y = -19; y <= 19; y++)
                    {
                        var point = new Rules.Vec2(x, y);
                        if (point.Length < 19 && sources.All(source => Rules.Vec2.Distance(point, source) > 20.5f)) safe.Add(point);
                    }
                if (safe.Count > 0)
                    foreach (var p in e.Party) goals[p.Slot] = new(safe.OrderBy(point => Rules.Vec2.Distance(point, p.Position)).First(), 200);
            }
        }
        return new(goals, ContactOrbs: contact.Assignments);
    }
}

