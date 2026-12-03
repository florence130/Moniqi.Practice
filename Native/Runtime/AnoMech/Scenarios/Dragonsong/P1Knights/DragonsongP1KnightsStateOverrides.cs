using System.Collections.Generic;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

// User-forced rolls for DragonsongP1KnightsState; null leaves a field randomized.
public sealed class DragonsongP1KnightsStateOverrides
{
    public PartyRole? ShieldBashFirstHolder { get; set; }
    public PartyRole? HeavensblazeTarget { get; set; }
    // Exactly four roles; the other four take the second slash.
    public IReadOnlyList<PartyRole>? FirstSlashMarked { get; set; }
    // Cardinal Ser Adelphel appears at for Shining Blade: 0 N, 1 E, 2 S, 3 W.
    public int? AdelphelCardinal { get; set; }
    public bool? FirstChargeClockwise { get; set; }
    // All eight roles, two per shape.
    public IReadOnlyDictionary<PartyRole, PlaystationShape>? Playstation { get; set; }
    public bool? FullDimension { get; set; }
}
