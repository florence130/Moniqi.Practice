using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

public sealed class UmadP2ForsakenZP6SouthAdjustAi : IScenarioAi<UmadP2ForsakenState>
{
    public string Name => "[Old] zP6 South adjust";
    public string? Group => "EU";

    public void Run(UmadP2ForsakenState state, SimWorld world)
        => new ForsakenMovement(state, ForsakenFormation.ZP6SouthAdjust).Run(world);
}
