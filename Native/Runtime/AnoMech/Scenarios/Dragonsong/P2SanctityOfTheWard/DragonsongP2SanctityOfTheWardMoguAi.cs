using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard.DragonsongP2SanctityOfTheWardState;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;

// CN party-finder Mogu (莫古力) 二运 swords (frames P2 08m22s-10m33s): the two halves split by role,
// Sever targets fixed by a role-partner swap; each half waits on the rim beside Ser Zephirin's
// diagonal and runs on with the charges ("先顺/逆三个小晶块就位，再顺/逆时针跑"), facing away from
// both the eye and Thordan for the gazes. The spots are BossMod's (15°/11.7° then 33.3° off
// Zephirin's diagonal, the way the charges turn), which the guide's crystal counts approximate.
public sealed class DragonsongP2SanctityOfTheWardMoguAi : IScenarioAi<DragonsongP2SanctityOfTheWardState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private const float RimSpot = 20f;

    private DragonsongP2SanctityOfTheWardState state = null!;

    public void Run(DragonsongP2SanctityOfTheWardState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        var east = state.EastGroup();
        world.Teaching.Explain(9.5f, 13f, "至圣 · 分组与凝视", "两组各一名斩击目标，其他人参与分摊。", role =>
            (role == state.FirstSever || role == state.SecondSever ? "你是斩击目标，" : "你参与分摊，") +
            (east[role] ? "去东组。" : "去西组。") + "面向避开凝视，再绕开光球。");
        var firstOffset = state.ChargesEarly ? 15f : 11.7f;
        var moveOn = state.ChargesEarly ? SphereAt(2) + 0.1f : SphereAt(4) + 0.1f;

        // Before the markers: the default halves beside the middle (08m22s).
        ai.Move(0f, () => ByRole(role => new Vector3(Default(role) ? 3 : -3, 0, .5f + (int)role / 2)), jitter: 0);
        ai.Move(9.5f, () => ByRole(role => Bearing(state.SafeBearing(east[role], firstOffset), RimSpot)), casterArrivalTime: SeverAt(0) - 1.5f);
        world.Events.Add(17.1f, () => FaceAwayFromGazes(world));
        ai.Move(moveOn, () => ByRole(role => Bearing(state.SafeBearing(east[role], 33.3f), RimSpot)), jitter: 0.2f);
    }

    private static bool Default(PartyRole role) => role is PartyRole.OffTank or PartyRole.ShieldHealer or PartyRole.MeleeDpsB or PartyRole.CasterDps;

    // The facing that keeps both the eye and Thordan furthest out of the front 90°.
    internal void FaceAwayFromGazes(SimWorld world, bool refreshManaged = false)
    {
        var eye = Bearing(state.EyeBearing, 40f);
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
        {
            if (refreshManaged && !DragonsongHelpers.CanRefreshFacing(member)) continue;
            var p = DragonsongHelpers.Flat(member.Position);
            var best = Enumerable.Range(0, 72).Select(i => i * MathF.PI / 36f)
                .OrderByDescending(r => MathF.Min(Off(r, Vector3.Zero - p), Off(r, eye - p))).First();
            member.TurnTo(best);
        }
    }

    // Angle between facing `rotation` and the direction `toward`.
    private static float Off(float rotation, Vector3 toward)
    {
        var facing = new Vector2(MathF.Sin(rotation), MathF.Cos(rotation));
        var to = Vector2.Normalize(new Vector2(toward.X, toward.Z));
        return MathF.Acos(Math.Clamp(Vector2.Dot(facing, to), -1f, 1f));
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
