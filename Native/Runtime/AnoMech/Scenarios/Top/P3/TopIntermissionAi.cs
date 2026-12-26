using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P3;

internal sealed class TopIntermissionAi : IScenarioAi<TopIntermissionState>
{
    public string Name => "莫古力 · 转场";

    internal static Dictionary<PartyRole, Sign> Signs(TopIntermissionState state)
    {
        var result = new Dictionary<PartyRole, Sign>();
        void Assign(SniperTarget target, Sign first)
        {
            var index = 0;
            foreach (var role in TopMoogleAi.Priority.Where(r => state.Assignment(r) == target))
                result.Add(role, first + index++);
        }
        Assign(SniperTarget.Spread, Sign.Attack1);
        Assign(SniperTarget.Stack, Sign.Bind1);
        Assign(SniperTarget.Partner, Sign.Ignore1);
        return result;
    }

    public void Run(TopIntermissionState state, SimWorld world) => Schedule(state, world, true);

    internal void Schedule(TopIntermissionState state, SimWorld world, bool moveParty)
    {
        var ai = new AiManager(world);
        var marks = Signs(state);
        ai.Automarker(TopIntermission.AssignAt + .05f, () => marks, owner: state);
        if (!moveParty) return;
        // Pass through the band that has just resolved. The last inwards
        // movement clears the second triple of fists and sets the two pairs.
        ai.Move(TopIntermission.AssignAt + .1f, () => Spots(marks, 14, false), jitter: 0, precise: true);
        ai.Move(16.75f, () => Spots(marks, 9, false), jitter: 0, precise: true);
        ai.Move(20.9f, () => Spots(marks, 19.25f, false), jitter: 0, precise: true);
        ai.Move(26.9f, () => Spots(marks, 17, true), jitter: 0, precise: true);
        // After the last arm and snipers, regroup on the outside of the
        // live 6y pool. Only cross its boundary once the pool has retired.
        ai.Move(TopIntermission.SnipersAt + 1.5f, () => Spots(marks, 7, true), jitter: 0, precise: true);
        ai.Move(TopIntermission.PoolEndsAt + .1f, () => AiMove.All(Vector2.Zero), jitter: 0, precise: true);
    }

    private static IAiMove Spots(Dictionary<PartyRole, Sign> marks, float radius, bool finish)
    {
        var seats = new Vector2?[8];
        foreach (var (role, sign) in marks)
        {
            var side = sign is Sign.Attack1 or Sign.Attack2 or Sign.Bind1 or Sign.Ignore1 ? -1 : 1;
            var angle = sign switch
            {
                Sign.Attack1 or Sign.Attack4 => finish ? 77 : 105,
                Sign.Attack2 or Sign.Attack3 => finish ? 163 : 135,
                _ => finish ? 43 : 15,
            };
            var radians = angle * MathF.PI / 180;
            seats[(int)role] = new Vector2(side * MathF.Sin(radians), -MathF.Cos(radians)) * radius;
        }
        return AiMove.Create(seats).NaturalOrder();
    }
}
