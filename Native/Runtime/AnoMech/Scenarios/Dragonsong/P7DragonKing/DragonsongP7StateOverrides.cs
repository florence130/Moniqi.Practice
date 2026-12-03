namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// User-forced rolls for DragonsongP7State's first cycle; null leaves a field randomized.
public sealed class DragonsongP7StateOverrides
{
    public bool? FirstUp { get; set; }
    // Ice (in) rather than Flames (out) at the first cycle's exaflares, towers and gigaflares.
    public bool[]? FirstIce { get; set; }
}
