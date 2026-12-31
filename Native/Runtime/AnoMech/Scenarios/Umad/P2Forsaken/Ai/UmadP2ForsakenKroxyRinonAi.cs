using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

public sealed class UmadP2ForsakenKroxyRinonAi : IScenarioAi<UmadP2ForsakenState>
{
    public string Name => "Kroxy-Rinon 341 (melee flex)";
    public string? Group => "NA";

    public void Run(UmadP2ForsakenState state, SimWorld world)
        => new ForsakenMovement(state, ForsakenFormation.KroxyRinon).Run(world);
}
