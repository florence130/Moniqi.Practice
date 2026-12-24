using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P5;

internal sealed class TopP5Ai : IScenarioAi<TopP5>
{
    public string Name => "Standard · 太阳射线换坦";

    internal static void PrepareOpening(SimWorld world) =>
        new AiManager(world).Move(7, RaySpots, _ => 13, jitter: .1f, arrivalTime: 13, precise: true);

    public void Run(TopP5 state, SimWorld world)
    {
        var ai = new AiManager(world);
        foreach (var at in TopP5.RayTimes)
        {
            ai.Move(at - 2.5f, RaySpots, jitter: .1f);
            world.Events.Add(at + 1, state.PracticeSwap);
        }
        ai.Move(TopP5.BlindFaithAt - 2, () => AiMove.All(new(0, 1)), _ => TopP5.BlindFaithAt + 1,
            jitter: .3f, arrivalTime: TopP5.BlindFaithAt + 1);
    }

    internal static SimCharacter? OtherTank(SimParty party, SimCharacter tank) =>
        party.Get(tank == party.Get(PartyRole.MainTank) ? PartyRole.OffTank : PartyRole.MainTank);

    internal static bool TakeOpeningRay(SimParty party, SimCharacter? holder, SimCharacter source) =>
        source.Proxy?.ClassJob == 19 && holder?.Proxy?.ClassJob == 21 &&
        party.Get(PartyRole.MainTank) == holder && party.Get(PartyRole.OffTank) == source &&
        party.IsBotDriven(holder) && party.IsBotDriven(source) && holder.IsAlive() && source.IsAlive();

    private static IAiMove RaySpots() => AiMove.Create(
        new(-3.8f, -5), new(3.8f, -5), new(-1, 4), new(1, 4),
        new(-1, 3), new(1, 3), new(-1, 5), new(1, 5)).NaturalOrder();
}
