namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// The drill opens facing north by default. The holder can turn the boss before the first cast.
public sealed class DragonsongP7StateOverrides
{
    public bool? FirstUp { get; set; }
    // Ice (in) rather than Flames (out) at the first cycle's exaflares, towers and gigaflares.
    public bool[]? FirstIce { get; set; }
}
