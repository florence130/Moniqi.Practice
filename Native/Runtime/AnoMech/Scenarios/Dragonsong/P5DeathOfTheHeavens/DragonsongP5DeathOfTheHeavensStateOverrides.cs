using System.Collections.Generic;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;

// User-forced rolls for DragonsongP5DeathOfTheHeavensState; null leaves a field randomized.
public sealed class DragonsongP5DeathOfTheHeavensStateOverrides
{
    public bool? GuerriqueEast { get; set; }
    public float? ThordanBearing { get; set; }
    public float? CleanseSouth { get; set; }
    public int? EyeCleanse { get; set; }
    public IReadOnlyList<PartyRole>? Dooms { get; set; }
    // All eight; must follow the game's rule (circles two Dooms, crosses two others).
    public IReadOnlyDictionary<PartyRole, PlaystationShape>? Shapes { get; set; }
}
