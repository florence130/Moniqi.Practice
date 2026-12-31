using System.Linq;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

public sealed class UmadP3BlackHoleAi(UmadP3BlackHoleAi.TetherOrder tetherOrder) : IScenarioAi<UmadP3BlackHoleState>
{
    public enum TetherOrder { DpsSupportAccretion, SupportDpsAccretion }

    public string Name => tetherOrder switch
    {
        TetherOrder.SupportDpsAccretion => "Black Hole: S>D>A",
        _ => "Black Hole: D>S>A",
    };

    private static readonly int[] SupportsBeforeDps = [4, 5, 6, 3, 0, 1, 2, 7];

    public void Run(UmadP3BlackHoleState state, SimWorld world)
    {
        var roles = tetherOrder == TetherOrder.SupportDpsAccretion
            ? new RoleList(state.Roles.Party, SupportsBeforeDps.Select(index => state.Roles[index]).ToArray())
            : state.Roles;
        var tanks = new BlackHolePracticeTanks(state, world);
        new BlackHoleTimeline(state, world, roles, tanks, fullStage: false).Schedule();
    }
}
