using System.Collections.Generic;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;

// User-forced rolls for DragonsongP5WrathOfTheHeavensState; null leaves a field randomized.
public sealed class DragonsongP5WrathOfTheHeavensStateOverrides
{
    // Side Vedrfolnir dives from: 0 N, 1 E, 2 S, 3 W.
    public int? DiveCardinal { get; set; }
    public bool? GrinnauxOnDiveSide { get; set; }
    public PartyRole? LeapTarget { get; set; }
    public IReadOnlyList<PartyRole>? SpiralTargets { get; set; }
    public IReadOnlyList<PartyRole>? Thunderstruck { get; set; }
    public PartyRole? GreenTarget { get; set; }
    public PartyRole? LiquidTarget { get; set; }
    public PartyRole? AltarTarget { get; set; }
}
