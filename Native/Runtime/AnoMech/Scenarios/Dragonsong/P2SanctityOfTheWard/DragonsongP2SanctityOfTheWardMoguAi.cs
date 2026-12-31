using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard.DragonsongP2SanctityOfTheWardState;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;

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
        var firstOffset = state.ChargesEarly ? 15f : 11.7f;
        var moveOn = state.ChargesEarly ? SphereAt(2) + 0.1f : SphereAt(4) + 0.1f;
        var turnAt = world.Events.Elapsed + moveOn;
        bool NearKnight(PartyRole role) => east[role] == (state.ZephirinBearing < 180);
        bool ChangedGroup(PartyRole role) => NearKnight(role) == StartsWithOffTank(role);
        world.Teaching.Explain(9.5f, 14f, "圣杖 · 分组与凝视", "一刀远离泽菲兰，二刀靠近泽菲兰。同组双点名由另一组近战补位。",
            role => (role == state.FirstSever ? "一刀，" : role == state.SecondSever ? "二刀，" :
                    ChangedGroup(role) ? "跨组补位，" : "留在本组，") +
                (NearKnight(role) ? "靠近泽菲兰。" : "远离泽菲兰。") +
                (state.Clockwise ? "顺时针" : "逆时针") + "绕球，背对双眼。",
            role => Bearing(state.SafeBearing(east[role], world.Events.Elapsed < turnAt ? firstOffset : 33.3f), RimSpot));

        ai.Move(0f, () => ByRole(role => new Vector3(StartsWithOffTank(role) ? 3 : -3, 0, .5f + (int)role / 2)), jitter: 0);
        ai.Move(9.5f, () => ByRole(role => Bearing(state.SafeBearing(east[role], firstOffset), RimSpot)), casterArrivalTime: SeverAt(0) - 1.5f);
        world.Events.Add(17.1f, () => FaceAwayFromGazes(world));
        ai.Move(moveOn, () => ByRole(role => Bearing(state.SafeBearing(east[role], 33.3f), RimSpot)), jitter: 0.2f);
        ai.Move(SphereAt(SpheresPerKnight - 1) + .05f,
            () => ByRole(role => DragonsongP2SanctityMeteorsMoguAi.LineupSpot(role)), jitter: 0, precise: true);
    }

    private static bool StartsWithOffTank(PartyRole role) => role is PartyRole.OffTank or PartyRole.ShieldHealer or PartyRole.MeleeDpsB or PartyRole.CasterDps;

    internal static IReadOnlyDictionary<PartyRole, bool> SeverSides(PartyRole first, PartyRole second, bool knightEast)
    {
        var east = Enum.GetValues<PartyRole>().ToDictionary(role => role, role => StartsWithOffTank(role) != knightEast);
        east[first] = !knightEast;
        east[second] = knightEast;
        if (StartsWithOffTank(first) == StartsWithOffTank(second))
            east[StartsWithOffTank(first) ? PartyRole.MeleeDpsA : PartyRole.MeleeDpsB] = StartsWithOffTank(first) != knightEast;
        return east;
    }

    // The facing that keeps both the eye and Thordan furthest out of the front 90°.
    internal void FaceAwayFromGazes(SimWorld world, bool refreshManaged = false)
    {
        var eye = Bearing(state.EyeBearing, 40f);
        var king = Bearing(state.ThordanBearing, ThordanRimRadius);
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
        {
            if (refreshManaged && !DragonsongHelpers.CanRefreshFacing(member)) continue;
            var p = DragonsongHelpers.Flat(member.Position);
            var best = Enumerable.Range(0, 72).Select(i => i * MathF.PI / 36f)
                .OrderByDescending(r => MathF.Min(Off(r, king - p), Off(r, eye - p))).First();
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
