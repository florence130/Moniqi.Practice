using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;

namespace AnoMech.Scenarios.Dragonsong.P45Rescue;

public sealed class DragonsongP45RescueMoguAi : IScenarioAi<DragonsongP1PureOfHeartState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    public void Run(DragonsongP1PureOfHeartState state, SimWorld world)
    {
        new DragonsongP1PureOfHeartMoguAi(DragonsongFight.Of(world) == null ? 8f : 3.5f, new Vector3(-1, 0, 0)).Run(state, world);
        new AiManager(world).Move(40.5f, () => AiMove.All(new Vector2(-1, 0)), jitter: .1f, casterArrivalTime: 44f);
        if (DragonsongFight.Of(world) == null) return;
        for (var at = 11.2f; at <= 12.9f; at += .1f)
            world.Events.Add(at, () =>
            {
                if (world.Party.LimitBreak.FilledBars != 3 ||
                    DragonsongFight.Of(world)?.RescueRecipient is not { IsCurrent: true, Actor: SimEnemy ally }) return;
                if (!world.Party.UseLimitBreak(PartyRole.MainTank, null, ally))
                    world.Party.UseLimitBreak(PartyRole.OffTank, null, ally);
            });
    }
}
