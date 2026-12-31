using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

public sealed class UmadP2ForsakenYanAi : IScenarioAi<UmadP2ForsakenState>
{
    public string Name => "Yan";
    public string? Group => "JP";

    public void Run(UmadP2ForsakenState state, SimWorld world)
        => new ForsakenMovement(state, ForsakenFormation.Yan).Run(world);
}
