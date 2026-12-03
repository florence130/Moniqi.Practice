using System.Collections.Generic;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// User-forced rolls for DragonsongP6State; null leaves a field randomized.
public sealed class DragonsongP6StateOverrides
{
    public IReadOnlyDictionary<PartyRole, bool>? Tethers1 { get; set; }
    public IReadOnlyDictionary<PartyRole, bool>? Tethers2 { get; set; }
    public DragonGlow? Glow1 { get; set; }
    public DragonGlow? Glow2 { get; set; }
    public PartyRole? VowFirst { get; set; }
    public bool? Wings1Left { get; set; }
    public bool? Wings1Far { get; set; }
    public bool? Wings2Left { get; set; }
    public bool? Wings2Far { get; set; }
    public int? CauterizeLane { get; set; }
    public int? CauterizeFrom { get; set; }
    public int? WrothLane { get; set; }
    public int? WrothFrom { get; set; }
    public int? FinalNidhoggSide { get; set; }
    public int? OrbLayout { get; set; }
    public PartyRole? AkhMornTarget { get; set; }
    public IReadOnlyList<PartyRole>? Spreading { get; set; }
    public IReadOnlyList<PartyRole>? Entangled { get; set; }
    public bool? Tail1 { get; set; }
    public bool? Tail2 { get; set; }
}
