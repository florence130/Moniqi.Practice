using System.Collections.Generic;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

// User-forced rolls for DragonsongP3DiveFromGraceState; null leaves a field randomized.
public sealed class DragonsongP3DiveFromGraceStateOverrides
{
    // All eight roles: first in line High Jump, Spineshatter, Elusive; then the two second in line;
    // then the three third in line.
    public IReadOnlyList<PartyRole>? JumpOrder { get; set; }
    // Second in line both arrows (forward, backward) rather than both High Jump.
    public bool? SecondArrows { get; set; }
    // Bit 0/1/2 selects arrows for number group 1/2/3; 1..6 are supported observed patterns.
    public int? ArrowGroups { get; set; }
    // A forced order applies to both bars unless the second is explicitly overridden.
    public bool? LashFirst { get; set; }
    public bool? SecondLashFirst { get; set; }
    // Soakers per intercardinal tower (north-east, south-east, south-west, north-west).
    public IReadOnlyList<int>? FourTowerCounts { get; set; }
    // First Drachenlance: 0 N, 1 E, 2 S, 3 W.
    public int? DrachenlanceCardinal { get; set; }
    // Intercardinal of the tethering drake (0 north-east .. 3 north-west).
    public int? TetheringDrake { get; set; }
}
