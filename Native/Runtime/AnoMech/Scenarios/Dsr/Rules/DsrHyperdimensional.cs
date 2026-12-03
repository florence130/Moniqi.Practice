using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private int[] sourceFirstSlashTargets = [];
    private int[] sourceSecondSlashTargets = [];
    private int sourceFirstSlashConeTarget = -1, sourceSecondSlashConeTarget = -1;
    private float sourceSlashMarkAt, sourceFirstSlashAt, sourceSecondSlashAt;

    public IReadOnlyList<int> SourceHyperdimensionalMarkedSlots =>
        !SourcePureHeart || Phase != Phase.P1Knights ? Array.Empty<int>() :
        Time >= sourceSlashMarkAt && Time < sourceFirstSlashAt ? sourceFirstSlashTargets :
        Time >= sourceFirstSlashAt + .8f && Time < sourceSecondSlashAt ? sourceSecondSlashTargets : Array.Empty<int>();

    private void ClearSourceHyperdimensional()
    {
        sourceFirstSlashTargets = []; sourceSecondSlashTargets = [];
        sourceFirstSlashConeTarget = sourceSecondSlashConeTarget = -1;
        sourceSlashMarkAt = sourceFirstSlashAt = sourceSecondSlashAt = float.PositiveInfinity;
    }

    private void PrepareSourceHyperdimensional()
    {
        if (!SourcePureHeart || Phase != Phase.P1Knights || sourceFirstSlashTargets.Length != 0) return;
        var cast = Timeline.FirstOrDefault(entry => entry.ActionId == 25302 && entry.Kind == "CastStart");
        if (cast == null || Time < cast.At) return;
        var waves = Timeline.Where(entry => entry.Component == "HyperdimensionalSlash" && entry.Kind == "Mechanic")
            .OrderBy(entry => entry.At).ToArray();
        if (waves.Length != 2) return;
        sourceSlashMarkAt = cast.At;
        sourceFirstSlashAt = waves[0].At; sourceSecondSlashAt = waves[1].At;
        var stream = random.Fork("DSR.P1.SourceHyperdimensional");
        sourceFirstSlashTargets = stream.Shuffle(Enumerable.Range(0, 8)).Take(4).ToArray();
        sourceSecondSlashTargets = Enumerable.Range(0, 8).Except(sourceFirstSlashTargets).ToArray();
        sourceFirstSlashConeTarget = sourceSecondSlashTargets[stream.Next(sourceSecondSlashTargets.Length)];
        sourceSecondSlashConeTarget = sourceFirstSlashTargets[stream.Next(sourceFirstSlashTargets.Length)];
    }

    private int[] HyperdimensionalTargets(float resolve)
    {
        var originalTargets = Shuffle(Enumerable.Range(0, 8)).Take(4).ToArray();
        if (!SourcePureHeart) return originalTargets;
        return Math.Abs(resolve - sourceFirstSlashAt) < .001f ? sourceFirstSlashTargets : sourceSecondSlashTargets;
    }

    private int HyperdimensionalConeTarget(float resolve, int[] marked)
    {
        if (!SourcePureHeart) return Enumerable.Range(0, 8).First(slot => !marked.Contains(slot));
        return Math.Abs(resolve - sourceFirstSlashAt) < .001f ? sourceFirstSlashConeTarget : sourceSecondSlashConeTarget;
    }

    private bool ResolveSourceHyperdimensional(Hazard hazard, PartyMember[] inside)
    {
        if (!SourcePureHeart || Phase != Phase.P1Knights || hazard.ActionId is not (25303 or 25582)) return false;
        if (hazard.ActionId == 25582)
        {
            if (inside.Length != hazard.RequiredCount)
                Fail(-1, "超维斩扇形分摊：人数错误（" + inside.Length + "/" + hazard.RequiredCount + "）");
            foreach (var member in inside)
                if ((hazard.AllowedMask & (1 << member.Slot)) == 0) Fail(member.Slot, "超维斩：激光点名者重复承接扇形");
        }
        else
            foreach (var member in inside)
                if (member.Slot != hazard.TargetSlot) Fail(member.Slot, "超维斩：承接他人激光");
        return true;
    }
}
