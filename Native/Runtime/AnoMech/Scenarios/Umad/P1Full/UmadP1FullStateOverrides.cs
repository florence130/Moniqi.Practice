namespace AnoMech.Scenarios.Umad.P1Full;

public enum P1TankBusterTarget
{
    Mt = 0,
    St = 1,
}

public sealed class UmadP1FullStateOverrides
{
    public P1TankBusterTarget FirstViciousDestruction { get; set; } = P1TankBusterTarget.Mt;
    public P1TankBusterTarget FirstOverdrive { get; set; } = P1TankBusterTarget.St;
    public bool PropsBindDirector { get; set; } = true;
}
