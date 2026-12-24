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

// CN party finder, 子言姐姐 BV1ML4y1w7S6 (frames P5 02m22s-08m41s), the dive side read as 12:
// - tethered players cross: the -30° knight's to 5:15, the +30° knight's to 6:45; the blue marker
//   to 10; the five others along the east edge, 2 to 4;
// - off the twisters inward, then everyone to one of eight 45° spokes for Ascalon's Mercy Revealed
//   (the green marker on Ser Charibert's side, 18y out, where the dragons' lanes cross);
// - the Liquid Heaven target walks its pools up the east edge, the Altar Flare target its puddles
//   up the west edge, and everyone meets in Ser Grinnaux's 6y pocket; the two Thunderstruck stand on
//   its far side 9y apart, the rest on its near side.
// Then the tanks: the main tank takes Heavenly Heel, the off tank the three Mights north of the boss.
// UNVERIFIED: the guide places the idle five 15° apart and doesn't spread the proteans; here they
// take 45° spokes so no one stands in two cones. The routes are this AI's, read off the frames.
public sealed class DragonsongP5WrathOfTheHeavensAi : IScenarioAi<DragonsongP5WrathOfTheHeavensState>
{
    public string Name => "国服 · 子言";
    public string Group => "CN";

    private const float Edge = 19f;
    private const float Inner = 14f;

    private DragonsongP5WrathOfTheHeavensState state = null!;

    public void Run(DragonsongP5WrathOfTheHeavensState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        var d = state.DiveBearing;
        var g = state.GrinnauxBearing;
        var idle = Enum.GetValues<PartyRole>().Where(r => !state.Vulnerable(r)).ToList();

        // Stack south of the boss with the tank north, as the guide opens.
        ai.Move(0f, () => ByRole(role => role == PartyRole.MainTank ? Bearing(g, 4f) : Bearing(g + 180f, 5f)), casterArrivalTime: 4f);

        // Spread for the charges, the leap and Twisting Dive.
        var spread = new Dictionary<PartyRole, float>
        {
            [state.LeapTarget] = d + 300f,
            [state.SpiralTargets[0]] = d + 157.5f,
            [state.SpiralTargets[1]] = d + 202.5f,
        };
        for (var i = 0; i < idle.Count; i++) spread[idle[i]] = d + 60f + i * 15f;
        ai.Move(TethersAt + 0.2f, () => ByRole(role => Bearing(spread[role], Edge)), jitter: 0, precise: true, casterArrivalTime: SkywardLeapAt - 1.5f);
        // Off the twisters, straight in.
        ai.Move(TwisterSnapshotAt + 0.05f, () => ByRole(role => Bearing(spread[role], Inner)), jitter: 0, sprint: true, precise: true);

        // Proteans: one 45° spoke each.
        var greenHasAltar = state.GreenTarget == state.AltarTarget;
        var spoke = new Dictionary<PartyRole, (float Bearing, float R)>
        {
            [state.GreenTarget] = (g + 180f, 18f),
            [state.LiquidTarget] = (g + 135f, 15f),
        };
        if (!greenHasAltar) spoke[state.AltarTarget] = (g + 225f, 15f);
        var free = new[] { 0f, 45f, 90f, 225f, 270f, 315f }
            .Where(b => greenHasAltar || b != 225f).Select(b => g + b).ToArray();
        AssignNearbySpokes(spread, spoke, free);
        ai.Move(TwistersActiveAt - 0.1f, () => ByRole(role => Bearing(spoke[role].Bearing, spoke[role].R)),
            jitter: 0, sprint: true, precise: true);

        // The green bait stays south until both dragons have locked their lanes.
        var pocket = PocketSpots(g);
        ai.Move(ProteansAt + 0.07f, () => ByRole(role => role == state.GreenTarget || role == state.LiquidTarget || role == state.AltarTarget ? null : pocket[role]));
        if (!greenHasAltar)
            ai.Move(CauterizeCastAt + 0.1f, () => ByRole(role => role == state.GreenTarget ? pocket[role] : null));
        float[] liquidRoute = [115f, 95f, 75f, 55f];
        for (var i = 0; i < liquidRoute.Length; i++)
        {
            var b = g + liquidRoute[i];
            ai.Move(LiquidHeavenAt[i] + 0.03f, () => ByRole(role => role == state.LiquidTarget ? Bearing(b, 18f) : null), jitter: 0.2f);
        }
        ai.Move(LiquidHeavenAt[^1] + 0.03f, () => ByRole(role => role == state.LiquidTarget ? pocket[role] : null));
        // A green Altar target leaves later and has farther to run. Cut in
        // along the west side so the fourth puddle still clears the pocket.
        float[] altarRoute = greenHasAltar ? [220f, 246f, 278f] : [250f, 275f, 300f];
        for (var i = 0; i < altarRoute.Length; i++)
        {
            var at = greenHasAltar && i == 0 ? CauterizeCastAt + .1f : AltarFlareCastAt[i] + .03f;
            var next = Bearing(g + altarRoute[i], greenHasAltar ? 15f : 18f);
            ai.Move(at, () => ByRole(role => role == state.AltarTarget ? next : null), jitter: 0.2f);
        }
        ai.Move(AltarFlareCastAt[^1] + 0.03f, () => ByRole(role => role == state.AltarTarget ? pocket[role] : null));

        // Boss back, facing south: the main tank in front for the swings and Heavenly Heel, the off tank
        // beside it, everyone else behind him; as Heel lands the tanks swap in place (FFLogs: the off tank
        // takes the three Mights where the main tank stood, the boss never turns).
        ai.Move(ReappearAt + 0.6f, () => DragonsongP5Finale.Spots(swapped: false), casterArrivalTime: ReappearAt + 6f);
        foreach (var offset in new[] { 4.1f, 6.1f })
                ai.Move(HeavenlyHeelCastAt + offset, () => DragonsongP5Finale.Spots(DragonsongFight.Of(world)?.HeelMightHolder != PartyRole.MainTank), sprint: true);
    }

    private static void AssignNearbySpokes(Dictionary<PartyRole, float> spread,
        Dictionary<PartyRole, (float Bearing, float R)> spoke, float[] free)
    {
        var roles = spread.Keys.Where(r => !spoke.ContainsKey(r)).OrderBy(r => spread[r]).ToArray();
        var best = new float[roles.Length];
        var bestCost = float.PositiveInfinity;
        void Assign(int index, float cost)
        {
            if (cost >= bestCost) return;
            if (index == roles.Length)
            {
                bestCost = cost;
                free.CopyTo(best, 0);
                return;
            }
            for (var i = index; i < free.Length; ++i)
            {
                var turn = MathF.IEEERemainder(free[i] - spread[roles[index]], 360);
                (free[index], free[i]) = (free[i], free[index]);
                Assign(index + 1, cost + turn * turn);
                (free[index], free[i]) = (free[i], free[index]);
            }
        }
        Assign(0, 0);
        for (var i = 0; i < roles.Length; ++i) spoke[roles[i]] = (best[i], Inner);
    }

    // In Ser Grinnaux's frame (him 9y north): the Thunderstruck two 5y out on his far side, 8y apart, the
    // rest on his near side. The Altar Flare target comes in from the west edge and the Liquid Heaven
    // target from the east, each 2.5s before Empty Dimension, so each takes a spot on its own side.
    private Dictionary<PartyRole, Vector3> PocketSpots(float g)
    {
        Vector3 Rot(Vector3 p) => Bearing(g + MathF.Atan2(p.X, -p.Z) * 180f / MathF.PI, p.Length());
        int Side(PartyRole r) => r == state.AltarTarget ? 0 : r == state.LiquidTarget ? 2 : 1;
        var spots = new Dictionary<PartyRole, Vector3>();
        var thunder = state.Thunderstruck.OrderBy(Side).ThenBy(r => r).ToList();
        spots[thunder[0]] = Rot(new Vector3(-4f, 0, -12f));
        spots[thunder[1]] = Rot(new Vector3(4f, 0, -12f));
        var west = new List<Vector3> { new(-2, 0, -5.5f), new(-1, 0, -4) };
        var east = new List<Vector3> { new(2, 0, -5.5f), new(1, 0, -4) };
        var middle = new List<Vector3> { new(0, 0, -5), new(0, 0, -6.5f) };
        Vector3 Take(List<Vector3> first)
        {
            var from = first.Count > 0 ? first : middle.Count > 0 ? middle : west.Count > 0 ? west : east;
            var p = from[0];
            from.RemoveAt(0);
            return p;
        }
        foreach (var role in Enum.GetValues<PartyRole>().Where(r => !spots.ContainsKey(r)).OrderBy(r => Side(r) == 1))
            spots[role] = Rot(Take(Side(role) switch { 0 => west, 2 => east, _ => middle }));
        return spots;
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
