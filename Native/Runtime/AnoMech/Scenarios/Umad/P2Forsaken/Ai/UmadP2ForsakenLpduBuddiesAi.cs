using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

public sealed class UmadP2ForsakenLpduBuddiesAi : IScenarioAi<UmadP2ForsakenState>
{
    public string Name => "[LPDU] Buddies";
    public string? Group => "EU";

    public void Run(UmadP2ForsakenState state, SimWorld world)
        => new ForsakenMovement(state, ForsakenFormation.LpduBuddies).Run(world);
}
