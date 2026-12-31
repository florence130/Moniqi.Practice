using System;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P4KefkaSays;

public sealed class UmadP4KefkaSaysAi(UmadP4KefkaSaysAi.GazeLayout gazeLayout) : IScenarioAi<UmadP4KefkaSaysState>
{
    public enum GazeLayout { CentreLane, SupportsNorthDpsSouth }

    public string Name => gazeLayout switch
    {
        GazeLayout.SupportsNorthDpsSouth => "Kefka Says, gazes: supports N / DPS S",
        _ => "Kefka Says",
    };

    public void Run(UmadP4KefkaSaysState state, SimWorld world)
    {
        var ai = new AiManager(world);

        ai.Move(2f, () => AiMove.All(Vector2.Zero), jitter: 2f, arrivalTime: 9f);
        ai.Move(11.6f, () => AiMove.All(MysterySafeSpots.Near(state.Mystery[0])), jitter: 0.8f, arrivalTime: 15.4f);
        ai.Move(26.4f, () => AiMove.All(MysterySafeSpots.Near(state.Mystery[1])), jitter: 0.8f, arrivalTime: 30.3f);
        ai.Move(41.5f, () => AiMove.All(MysterySafeSpots.Near(state.Mystery[2])), jitter: 0.8f, arrivalTime: 45.4f);

        ai.Move(57.6f, () => KefkaMovement.FloodOfNaught(state), jitter: 2.5f, arrivalTime: 62.2f);
        ai.Move(63, () => KefkaElements.Standalone.Arrange(state.ElemRoles[0], state.ElemTrue[0]), arrivalTime: 70.5f);
        ScheduleWave1Gaze(ai, state, world);

        ai.Move(81f, () => AiMove.All(Vector2.Zero), jitter: 1f, arrivalTime: 86.5f);
        ai.Move(88f, () => KefkaMovement.StrayFlames(state.InfernoMystery), jitter: 0.5f, arrivalTime: 92f);

        ai.Move(92.5f, () => KefkaElements.Standalone.Arrange(state.ElemRoles[1], state.ElemTrue[1], state.Mystery[3]), arrivalTime: 96.0f);

        ScheduleWave2Gaze(ai, state, world);

        ai.Move(106f, () => AiMove.All(Vector2.Zero), jitter: 0.8f, arrivalTime: 109.5f);
        ai.Move(111f, () => KefkaMovement.StraySprayAndMystery(state.TsunamiMystery, state.Mystery[4]), jitter: 0.3f, arrivalTime: 114.5f);

        KefkaMovement.ScheduleBomb(state, world);
    }

    private void ScheduleWave1Gaze(AiManager ai, UmadP4KefkaSaysState state, SimWorld world)
    {
        if (gazeLayout == GazeLayout.SupportsNorthDpsSouth)
        {
            ai.Move(72, () => SupportsNorthAlongThunderEdge(state.Wave1, state.Mystery[3], 0f), jitter: 0, arrivalTime: 76f);
            ai.Move(78.5f, () => SupportsNorthAlongThunderEdge(state.Wave1, state.Mystery[3], GazeFacingStep(state.Wave1True)), jitter: 0);
            return;
        }
        ai.Move(72, () => ResolveGaze(state.Wave1, state.Mystery[3]), jitter: 0, arrivalTime: 76f);
        ai.Move(78.5f, () => ResolveGazeLook(world, state.Mystery[3], state.Wave1True), jitter: 0);
    }

    private void ScheduleWave2Gaze(AiManager ai, UmadP4KefkaSaysState state, SimWorld world)
    {
        if (gazeLayout == GazeLayout.SupportsNorthDpsSouth)
        {
            ai.Move(98f, () => SupportsNorthAroundBoss(state.Wave2, 0f), jitter: 0, arrivalTime: 101.5f);
            ai.Move(102.5f, () => SupportsNorthAroundBoss(state.Wave2, GazeFacingStep(state.Wave2True)), jitter: 0);
            return;
        }
        ai.Move(98f, () => ResolveGazeCentre(state.Wave2), jitter: 0, arrivalTime: 101.5f);
        ai.Move(102.5f, () => ResolveGazeCentreLook(world, state.Wave2True), jitter: 0);
    }

    private const float ThunderEdgeInset = 1.25f;
    private const float ThunderEdgeProbe = 2f;
    private const float GazeHolderAlongEdge = 2.2f;
    private static readonly float[] NonGazeAlongEdge = [7.5f, 8.7f, 9.9f];
    private static readonly Vector2[] NorthNonGazeAroundBoss = [new(-1.3f, -7.5f), new(1.3f, -7.5f), new(0f, -9f)];
    private const float FacingStep = 0.6f;

    private static float GazeFacingStep(bool lookAway) => lookAway ? FacingStep : -FacingStep;

    private static IAiMove SupportsNorthAlongThunderEdge(RoleList wave, MysteryCast thunder, float outwardStep)
    {
        var rot = ThrummingThunder.BaseRotation * thunder.LightningOrientation;
        var lane = new Vector2(MathF.Sin(rot), MathF.Cos(rot));
        var north = lane.Y > 0f ? -lane : lane;
        var across = new Vector2(north.Y, -north.X);
        var safeSide = MysterySafeSpots.LineClearance(across * ThunderEdgeProbe, thunder) > MysterySafeSpots.LineClearance(-across * ThunderEdgeProbe, thunder) ? across : -across;
        var edge = safeSide * ThunderEdgeInset;

        var coords = new Vector2?[8];
        coords[(int)wave[0]] = edge + north * (GazeHolderAlongEdge + outwardStep);
        coords[(int)wave[4]] = edge - north * (GazeHolderAlongEdge + outwardStep);
        for (var k = 0; k < NonGazeAlongEdge.Length; k++)
        {
            coords[(int)wave[1 + k]] = edge + north * (NonGazeAlongEdge[k] + outwardStep);
            coords[(int)wave[5 + k]] = edge - north * (NonGazeAlongEdge[k] + outwardStep);
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static IAiMove SupportsNorthAroundBoss(RoleList wave, float outwardStep)
    {
        var coords = new Vector2?[8];
        coords[(int)wave[0]] = StepFromBoss(new Vector2(0f, -GazePairOffset), outwardStep);
        coords[(int)wave[4]] = StepFromBoss(new Vector2(0f, GazePairOffset), outwardStep);
        for (var k = 0; k < NorthNonGazeAroundBoss.Length; k++)
        {
            coords[(int)wave[1 + k]] = StepFromBoss(NorthNonGazeAroundBoss[k], outwardStep);
            coords[(int)wave[5 + k]] = StepFromBoss(-NorthNonGazeAroundBoss[k], outwardStep);
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static Vector2 StepFromBoss(Vector2 p, float outwardStep) => p + Vector2.Normalize(p) * outwardStep;

    private static IAiMove ResolveGaze(RoleList wave, MysteryCast thunder)
    {
        var rot = ThrummingThunder.BaseRotation * thunder.LightningOrientation;
        var lane = new Vector2(MathF.Sin(rot), MathF.Cos(rot));
        var safeSpot = MysterySafeSpots.Thunder(thunder);
        var pairCentre = safeSpot * 0.5f;

        var coords = new Vector2?[8];
        coords[(int)wave[0]] = pairCentre + lane * 0.5f;
        coords[(int)wave[4]] = pairCentre - lane * 0.5f;

        int[] others = [1, 2, 3, 5, 6, 7];
        for (var k = 0; k < others.Length; k++)
        {
            var along = (k - (others.Length - 1) / 2f) * 1.5f;
            coords[(int)wave[others[k]]] = safeSpot + lane * along;
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static IAiMove ResolveGazeLook(SimWorld world, MysteryCast thunder, bool lookAway)
    {
        var scale = lookAway ? 1.2f : 0.8f;
        var coords = new Vector2?[8];
        for (var i = 0; i < 8; i++)
        {
            var member = world.Party.Get(i);
            if (member == null || !member.IsAlive()) continue;
            var p = new Vector2(member.Position.X, member.Position.Z);
            coords[i] = ThunderSafeNudge(p, scale, thunder);
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static Vector2 ThunderSafeNudge(Vector2 p, float scale, MysteryCast thunder)
    {
        for (var t = 1f; t > 0f; t -= 0.2f)
        {
            var q = p * (1f + (scale - 1f) * t);
            if (MysterySafeSpots.LineClearance(q, thunder) > 1f) return q;
        }
        return p;
    }

    private const float GazePairOffset = 2f;
    private const float GazeRingRadius = 6f;

    private static IAiMove ResolveGazeCentre(RoleList wave)
    {
        var coords = new Vector2?[8];
        coords[(int)wave[0]] = new Vector2(0f, -GazePairOffset);
        coords[(int)wave[4]] = new Vector2(0f, GazePairOffset);

        int[] others = [1, 2, 3, 5, 6, 7];
        for (var k = 0; k < others.Length; k++)
        {
            var th = (k + 0.5f) * (MathF.PI / 3f);
            coords[(int)wave[others[k]]] = new Vector2(MathF.Sin(th), MathF.Cos(th)) * GazeRingRadius;
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static IAiMove ResolveGazeCentreLook(SimWorld world, bool lookAway)
    {
        var scale = lookAway ? 1.2f : 0.8f;
        var coords = new Vector2?[8];
        for (var i = 0; i < 8; i++)
        {
            var member = world.Party.Get(i);
            if (member == null || !member.IsAlive()) continue;
            coords[i] = new Vector2(member.Position.X, member.Position.Z) * scale;
        }
        return AiMove.Create(coords).NaturalOrder();
    }
}
