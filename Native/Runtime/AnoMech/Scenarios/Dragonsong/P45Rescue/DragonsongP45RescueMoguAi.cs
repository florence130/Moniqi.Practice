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
        new DragonsongP1PureOfHeartMoguAi(new Vector3(-1, 0, 0)).Run(state, world);
        world.Teaching.Explain(8f, 8f, "救援 · 战女神之枪", "保护奥尔什方，随后按牢狱顺序引导光翼闪。",
            role => role switch
            {
                PartyRole.MainTank => "奥尔什方接近场中时开坦克三级极限技保护他。",
                PartyRole.RegenHealer or PartyRole.ShieldHealer => "直接选中奥尔什方，单体治疗他，同时照顾全队。",
                _ => "在牢狱内集合，留爆发打战女神之枪。"
            });
        world.Teaching.Explain(40.5f, 4.5f, "救援 · 击破长枪", "保护奥尔什方。",
            _ => "等自己的刻印落地后向场中集合，集中攻击战女神之枪。");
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
