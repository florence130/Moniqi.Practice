#nullable enable
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private uint[] CurrentPartyJobs() => game.World.Party.AllMembers().Select(member => member.Proxy is { Exists: true } native ? (uint)native.ClassJob : 0).ToArray();

    private NpcCombatPreset? CurrentNpcPartyPreset(NpcCombatPreset baseline)
    {
        if (!PlayerDragonsong) return baseline;
        return DragonsongPlayerPreset(baseline, null, CurrentPartyJobs());
    }
}
