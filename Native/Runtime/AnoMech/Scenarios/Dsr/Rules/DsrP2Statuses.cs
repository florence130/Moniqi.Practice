using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dsr.Rules;

internal sealed class DsrP2Statuses
{
    internal const ushort SlashingResistanceDown = 3130;
    internal const float HeavenlyHeelDuration = 15f;
    internal const string ExternalOwnerCoverageGap = "P2 Heavenly Heel status 3130 is delegated to the external incoming response owner; its native status delivery remains unverified.";
    private readonly Dictionary<SimStatus, long> statuses = new();

    internal void Prepare(DsrProfileSet profile, DsrEncounter encounter, Cue cue, EnemyActionContext context)
    {
        if (profile != DsrProfileSet.PinnedDevelopment || encounter.Phase != Phase.P2Thordan ||
            cue.Kind != "CastStart" || cue.ActionId != 25543 || context.Action.ActionId != 25543) return;
        if (context.ExternalResponse != null)
        {
            if (!encounter.CoverageGaps.Contains(ExternalOwnerCoverageGap)) encounter.CoverageGaps.Add(ExternalOwnerCoverageGap);
            return;
        }
        if (context.Target is not { IsActive: true, Dead: false, Health: > 0 } target ||
            !context.Hits.Contains(target) || context.IsKilled(target)) return;
        context.AddStatus(target, SlashingResistanceDown, HeavenlyHeelDuration);
        if (target.FindStatus(SlashingResistanceDown) is { IsActive: true } status) statuses[status] = status.Revision;
    }

    internal void Clear()
    {
        foreach (var (status, revision) in statuses)
            if (status.IsActive && status.Revision == revision) status.Despawn();
        statuses.Clear();
    }
}
