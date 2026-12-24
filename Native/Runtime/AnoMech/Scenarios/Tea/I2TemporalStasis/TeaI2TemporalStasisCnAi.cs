using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.I2TemporalStasis;

// 鱼子酱 P3. The long tether uses fixed TH west / DPS east, independent of spawn proximity.
public sealed class TeaI2TemporalStasisCnAi : IScenarioAi<TeaI2TemporalStasisState>
{
    public string Name => "CN 鱼子酱";
    public string Group => "国服";

    internal static Vector2 Spot(PartyRole role, StasisDebuff debuff, bool justiceEast)
    {
        var side = role.IsDps() ? 1 : -1;
        var justice = justiceEast ? 1 : -1;
        return debuff switch
        {
            StasisDebuff.HouseArrest => new(6f, 1.75f * side),
            StasisDebuff.None => new(-6f, 1.75f * side),
            StasisDebuff.AggravatedAssault => new(justice * 18.35f, side * .75f),
            _ => new(side * (side == justice ? 18.75f : 13.8f), 0f),
        };
    }

    public void Run(TeaI2TemporalStasisState state, SimWorld world)
    {
        var moves = new AiManager(world);
        moves.Move(.3f, () => Positions(false), jitter: .15f, precise: true);
        moves.Move(8.1f, () => Positions(true), jitter: 0f, precise: true);
        IAiMove Positions(bool assigned)
        {
            var slots = new Vector2?[8];
            foreach (var role in PerRole.All)
            {
                if (world.Party.Get(role) is not { } member) continue;
                var debuff = member.ShowsStatus(StatusId.HouseArrest) ? StasisDebuff.HouseArrest :
                    member.ShowsStatus(StatusId.RestrainingOrder) ? StasisDebuff.RestrainingOrder :
                    member.ShowsStatus(StatusId.AggravatedAssault) ? StasisDebuff.AggravatedAssault : StasisDebuff.None;
                slots[(int)role] = assigned ? Spot(role, debuff, state.Objects.BruteJustice?.Position.X > 0) :
                    new Vector2(((int)role % 4 - 1.5f) * 1.2f, role.IsDps() ? 2f : 0f);
            }
            return AiMove.Create(slots).NaturalOrder();
        }
    }
}
