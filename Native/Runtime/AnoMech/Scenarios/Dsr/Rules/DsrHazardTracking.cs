using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private void TickHazards()
    {
        // Resolution appends new hazards. They start tracking on the next tick.
        var count = Hazards.Count;
        for (var i = 0; i < count; i++)
        {
            var hazard = Hazards[i];
            if (hazard.Resolved)
            {
                CheckLingeringArea(hazard);
                continue;
            }
            if (wrothDeadTargets.Contains(hazard) || SuppressPinnedDeadTarget(hazard))
            {
                hazard.Resolved = true;
                continue;
            }
            if (hazard.ContactOrb)
            {
                TickEyeOrb(hazard);
                continue;
            }
            if (!TrackStrengthSource(hazard) || !TrackHazardTarget(hazard) || Time < hazard.Resolve)
                continue;
            hazard.Resolved = true;
            ResolveHazard(hazard);
        }
    }

    private void CheckLingeringArea(Hazard hazard)
    {
        if (hazard.Label == "净化池" || Time < hazard.PersistentFrom || Time >= hazard.PersistentUntil)
            return;
        foreach (var member in Party)
            if (member.Alive && hazard.Contains(member.Position))
                Fail(member.Slot, hazard.Label + "：进入残留危险区");
    }

    private bool TrackHazardTarget(Hazard hazard)
    {
        if (hazard.FollowNearestActor != "" && FindActor(hazard.FollowNearestActor) is { } source)
        {
            var target = Party.Where(p => p.Alive && (hazard.NearestAllowedMask & (1 << p.Slot)) != 0)
                .OrderBy(p => (hazard.NearestFarthest ? -1 : 1) * Vec2.Distance(p.Position, source.Position))
                .ThenBy(p => p.Slot)
                .ElementAtOrDefault(hazard.NearestRank);
            if (target == null)
            {
                hazard.Resolved = true;
                return false;
            }
            hazard.TargetSlot = target.Slot;
            hazard.Origin = source.Position;
        }
        if (hazard.FollowActorTarget != "")
            hazard.TargetSlot = FindActor(hazard.FollowActorTarget)?.TargetSlot ?? hazard.TargetSlot;
        if (hazard.FollowTarget && hazard.TargetSlot >= 0)
            hazard.Origin = Party[hazard.TargetSlot].Position;
        if (hazard.FollowFacing && hazard.TargetSlot >= 0)
            hazard.Facing = Vec2.Angle(Party[hazard.TargetSlot].Position - hazard.Origin);
        if (hazard.AllowOppositeBreath)
            hazard.ExemptMask = OppositeBreathExemption(hazard);
        return true;
    }

    private int OppositeBreathExemption(Hazard hazard)
    {
        var partner = Hazards.Where(other => other.ActionId is 27958 or 27959 && other.ActionId != hazard.ActionId &&
                other.Resolve == hazard.Resolve && other.TargetSlot >= 0 && Party[other.TargetSlot].Alive)
            .MinBy(other => Vec2.Distance(Party[other.TargetSlot].Position, Party[hazard.TargetSlot].Position));
        return partner == null ? 0 : 1 << partner.TargetSlot;
    }

    private void TryCleanseDooms()
    {
        foreach (var pool in Hazards)
        {
            if (pool.Label != "净化池" || pool.Consumed || Time < pool.ReadyAt)
                continue;
            var member = Party.FirstOrDefault(p => p.Alive && p.Doom && pool.Contains(p.Position));
            if (member == null)
                continue;
            ObserveStatus(member.Slot, 2976, 0, 0);
            member.Status = "死宣已净化";
            pool.Consumed = true;
            pool.Resolved = true;
            pool.PersistentUntil = Time;
        }
    }
}
