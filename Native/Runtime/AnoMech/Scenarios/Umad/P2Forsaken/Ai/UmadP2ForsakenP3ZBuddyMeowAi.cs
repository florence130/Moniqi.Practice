using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P2Forsaken.Ai;

public sealed class UmadP2ForsakenP3ZBuddyMeowAi : IScenarioAi<UmadP2ForsakenState>
{
    public string Name => "[Old] p3Z Buddy Meow";
    public string? Group => "EU";

    public void Run(UmadP2ForsakenState state, SimWorld world)
        => new ForsakenMovement(state, ForsakenFormation.P3ZBuddyMeow).Run(world);
}
