#nullable enable
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private uint[] CurrentPartyJobs() => game.World.Party.AllMembers().Select(member => member.Proxy is { Exists: true } native ? (uint)native.ClassJob : 0).ToArray();

    private NpcCombatPreset? CurrentNpcPartyPreset(NpcCombatPreset baseline)
    {
        if (!DragonsongFight) return baseline;
        var jobs = CurrentPartyJobs();
        if (!jobs.Contains(baseline.JobId) || jobs.Any(job => CombatJobCatalog.Find(job) == null)) return null;
        return CombatConfiguredPartyAttributes.ComposeNpc(baseline, jobs);
    }
}
