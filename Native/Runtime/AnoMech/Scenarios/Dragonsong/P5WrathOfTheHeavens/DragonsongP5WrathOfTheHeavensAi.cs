using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens.DragonsongP5WrathOfTheHeavensState;

namespace AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;

public sealed class DragonsongP5WrathOfTheHeavensAi : IScenarioAi<DragonsongP5WrathOfTheHeavensState>
{
    public string Name => "国服 · 子言";
    public string Group => "CN";

    private const float Edge = 19f;
    private const float Inner = 14f;

    public void Run(DragonsongP5WrathOfTheHeavensState state, SimWorld world)
    {
        var ai = new AiManager(world);
        var d = state.DiveBearing;
        var g = state.GrinnauxBearing;
        var idle = Enum.GetValues<PartyRole>().Where(r => !state.Vulnerable(r)).ToList();

        ai.Move(0f, () => ByRole(role => role == PartyRole.MainTank ? Bearing(g, 4f) : Bearing(g + 180f, 5f)), casterArrivalTime: 4f);

        var spread = new Dictionary<PartyRole, float>
        {
            [state.LeapTarget] = d + 300f,
            [state.SpiralTargets[0]] = d + 157.5f,
            [state.SpiralTargets[1]] = d + 202.5f,
        };
        for (var i = 0; i < idle.Count; i++) spread[idle[i]] = d + 60f + i * 15f;
        ai.Move(TethersAt + 0.2f, () => ByRole(role => Bearing(spread[role], Edge)), jitter: 0, precise: true, casterArrivalTime: SkywardLeapAt - 1.5f);
        ai.Move(TwisterSnapshotAt + 0.05f, () => ByRole(role => Bearing(spread[role], Inner)), jitter: 0, sprint: true, precise: true);

        var revealed = RevealedSpots(state, idle);
        ai.Move(TwistersActiveAt - .1f, () => ByRole(role => revealed[role]), jitter: 0, sprint: true, precise: true);

        var firesAt = LiquidHeavenAt[0] + .03f;
        world.Events.Add(firesAt, () => ChaseFires(world, ai, state, firesAt));

        ai.Move(ReappearAt + 0.6f, () => DragonsongP5Finale.Spots(swapped: false), casterArrivalTime: ReappearAt + 6f);
        foreach (var offset in new[] { 4.1f, 6.1f })
            ai.Move(HeavenlyHeelCastAt + offset, () => DragonsongP5Finale.Spots(DragonsongFight.Of(world)?.HeelMightHolder != PartyRole.MainTank), sprint: true);
    }

    private static Dictionary<PartyRole, Vector3> RevealedSpots(DragonsongP5WrathOfTheHeavensState state, List<PartyRole> idle)
    {
        var g = state.GrinnauxBearing;
        var sameSide = state.DiveBearing == g;
        var spots = new Dictionary<PartyRole, Vector3> { [state.GreenTarget] = Bearing(g + 180, 18) };
        var order = idle.Where(r => r != state.GreenTarget).Concat(state.SpiralTargets).Append(state.LeapTarget);
        var angle = sameSide ? 0 : -135;
        foreach (var role in order)
        {
            if (angle == 180) angle += 45;
            var distance = Math.Abs(angle) switch { 0 => 19f, 45 or 315 => 18.5f, _ => 16f };
            spots[role] = Bearing(g + angle, distance);
            angle += 45;
        }
        return spots;
    }

    private static void ChaseFires(SimWorld world, AiManager ai, DragonsongP5WrathOfTheHeavensState state, float now)
    {
        var g = state.GrinnauxBearing;
        var liquidSide = state.DiveBearing == g ? 1 : -1;
        var pocket = PocketSpots(state, liquidSide);
        var green = state.GreenTarget;
        var liquid = state.LiquidTarget;
        var altar = state.AltarTarget;
        ai.Move(0, () => ByRole(r => r == green || r == liquid || r == altar ? null : pocket[r]), jitter: 0, precise: true);
        if (green != altar)
            ai.Move(CauterizeCastAt + .1f - now, () => ByRole(r => r == green ? pocket[r] : null), jitter: 0, precise: true);

        int StartingAngle(PartyRole role)
        {
            var p = world.Party.Get(role)?.Position ?? Vector3.Zero;
            var bearing = MathF.Atan2(p.X, -p.Z) * 180f / MathF.PI;
            return (int)MathF.Round(MathF.Abs(MathF.IEEERemainder(bearing - g, 360)) / 45f) * 45;
        }

        void Chase(PartyRole role, int side, float[] drops, (float Angle, float Radius)[] route)
        {
            for (var i = 0; i < route.Length; i++)
            {
                var at = i == 0 && role == green ? CauterizeCastAt + .1f : drops[i] + .03f;
                var next = Bearing(g + side * route[i].Angle, route[i].Radius);
                ai.Move(at - now, () => ByRole(r => r == role ? next : null), jitter: 0, precise: true);
            }
            ai.Move(drops[^1] + .03f - now, () => ByRole(r => r == role ? pocket[r] : null), jitter: 0, sprint: true, precise: true);
        }

        Chase(liquid, liquidSide, LiquidHeavenAt, StartingAngle(liquid) switch
        {
            0 => [(20, 19), (40, 18.5f), (60, 18), (80, 16)],
            45 => [(61, 18.5f), (76, 18.5f), (91, 18.5f), (104, 14.25f)],
            90 => [(70, 18), (50, 18.5f), (30, 19), (10, 19)],
            _ => [(115, 18), (95, 18), (75, 18), (55, 18)],
        });
        Chase(altar, -liquidSide, AltarFlareCastAt, StartingAngle(altar) switch
        {
            45 => [(70, 18), (94, 17), (106, 14)],
            90 => [(67, 18), (50, 18.5f), (34, 18.5f)],
            180 => [(140, 15), (114, 15), (82, 15)],
            _ => [(110, 18), (85, 18), (60, 18)],
        });
    }

    private static Dictionary<PartyRole, Vector3> PocketSpots(DragonsongP5WrathOfTheHeavensState state, int liquidSide)
    {
        var north = Bearing(state.GrinnauxBearing, 1);
        var side = Bearing(state.GrinnauxBearing + 90, liquidSide);
        var spots = new Dictionary<PartyRole, Vector3>
        {
            [state.Thunderstruck[0]] = north * 9.8f - side * 4.25f,
            [state.Thunderstruck[1]] = north * 9.8f + side * 4.25f,
            [state.LiquidTarget] = north * 5.15f + side * 1.6f,
            [state.AltarTarget] = north * 5.15f - side * 1.6f,
        };
        Vector3[] middle = [north * 5, north * 6.15f, north * 4 + side, north * 4 - side];
        var i = 0;
        foreach (var role in Enum.GetValues<PartyRole>())
            if (!spots.ContainsKey(role)) spots[role] = middle[i++];
        return spots;
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
