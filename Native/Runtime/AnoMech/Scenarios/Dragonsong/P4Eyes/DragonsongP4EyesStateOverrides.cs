using System.Collections.Generic;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

// User-forced rolls for DragonsongP4EyesState; null leaves a field randomized.
public sealed class DragonsongP4EyesStateOverrides
{
    // Exactly four roles start red (Clawbound).
    public IReadOnlyList<PartyRole>? InitialRed { get; set; }
    // Per dive, the two reds (indices 0..3 in party order) the drakes pick.
    public IReadOnlyList<(int A, int B)>? DivePicks { get; set; }
}
