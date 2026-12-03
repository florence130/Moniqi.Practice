using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrVisualHitEffect(Func<IEnumerable<SimCharacter>> targets) : IEnemyActionEffect
{
    public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
    {
        foreach (var target in targets().Distinct()) ctx.MarkHit(target);
    }

    internal static int[] HitSlots(DsrEncounter encounter, Cue cue)
    {
        if (cue.ResolvedHitSlots != null) return cue.ResolvedHitSlots;
        if (cue.Kind == "Raidwide" || cue.Kind == "CastStart" && cue.ActionId is 25300 or 25316 or 25542 or 26377 or 26813 or 29156 or 29752)
            return encounter.Party.Where(p => p.Alive).Select(p => p.Slot).ToArray();
        if (cue.Kind == "Resolve" || cue.AssociatedHazard != null)
        {
            var hazard = cue.AssociatedHazard ?? encounter.Hazards.FirstOrDefault(h => h.ActionId == cue.ActionId && h.TargetSlot == cue.TargetSlot &&
                Vec2.Distance(h.Origin, cue.Position) < .01f && Math.Abs(h.Resolve - cue.At) < .1f);
            if (hazard != null)
            {
                if (hazard.ResolvedHitSlots != null) return hazard.ResolvedHitSlots;
                return encounter.Party.Where(p => p.Alive && hazard.Contains(p.Position) && (hazard.ExemptMask & (1 << p.Slot)) == 0 &&
                    (hazard.Shape != Shape.Gaze || Vec2.Dot(Vec2.Direction(p.Facing), (hazard.Origin - p.Position).Normalized) > 0))
                    .Select(p => p.Slot).ToArray();
            }
        }
        return cue.TargetSlot is >= 0 and < 8 ? [cue.TargetSlot] : [];
    }
}
