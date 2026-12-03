using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrShieldBashTether
{
    private SimTether? tether;
    private bool attempted;

    public void Update(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        if (encounter.Phase != Rules.Phase.P1Knights) { Clear(); return; }
        var start = encounter.Timeline.FirstOrDefault(e => e.Group == "Heavensblaze" && e.Kind == "CastStart" && e.ActionId == 25306);
        if (start == null || encounter.Time < start.At) return;
        var end = encounter.Timeline.FirstOrDefault(e => e.Group == start.Group && e.Kind == "CastEnd" && e.ActorKey == start.ActorKey);
        if (end == null || encounter.Time >= end.At) { tether?.Despawn(); return; }
        if (attempted) return;
        attempted = true;
        // The existing profile assigns the charge to MT; its passable initial target is not reconstructed here.
        if (actors.GetValueOrDefault("SerAdelphel") is { IsActive: true, Dead: false, Health: > 0, BNpcBaseId: 0x3139 } source &&
            world.Party.Get(0) is { IsActive: true, Dead: false, Health: > 0 } target)
            tether = world.Tether(source, target, 84);
    }

    public void Clear()
    {
        tether?.Despawn();
        tether = null;
        attempted = false;
    }
}
