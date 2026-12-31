using System;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P4KefkaSays;

internal static class KefkaMovement
{
    internal static void ScheduleBomb(UmadP4KefkaSaysState state, SimWorld world, float? fullPhaseOffset = null)
    {
        var role = world.Party.PlayerRole;
        var first = Array.IndexOf(state.Wave1.List, role) % 4;
        var second = Array.IndexOf(state.Wave2.List, role) % 4;
        (float resolveTime, bool real)? bomb = (first, second) switch
        {
            (_, 0) => (96.28f, state.Wave2True),
            (_, 1) => (71.28f, state.Wave2True),
            (0, _) => (71.36f, state.Wave1True),
            (1, _) => (96.36f, state.Wave1True),
            _ => null
        };
        if (fullPhaseOffset == null)
            DiagnosticLog.Info($"[AccelerationBombDodge] role={role} w1={first} w2={second} bomb={(bomb is { } b ? $"resolve={b.resolveTime:F2} real={b.real}" : "none")}.");
        if (bomb is not ({ } resolveTime, false)) return;

        var at = fullPhaseOffset.GetValueOrDefault() + (resolveTime - 0.6f);
        world.Events.Add(at, () =>
        {
            var member = world.Party.Get(role);
            if (member == null || !member.IsAlive())
            {
                if (fullPhaseOffset == null)
                    DiagnosticLog.Info($"[AccelerationBombDodge] wiggle skipped (member null or dead) at scheduled t={at:F2}.");
                return;
            }
            if (fullPhaseOffset.HasValue && !world.Party.IsBotDriven(member)) return;
            if (fullPhaseOffset == null)
                DiagnosticLog.Info($"[AccelerationBombDodge] wiggle firing at t={at:F2} (resolve at {resolveTime:F2}) from ({member.Position.X:F1},{member.Position.Z:F1}).");
            var toDestination = (member.MoveDestination ?? member.Position) - member.Position;
            var step = toDestination.Length() > 0.05f ? Vector3.Normalize(toDestination) : Vector3.UnitX;
            member.MoveTo(member.Position + step * 0.3f, speed: 0.4f);
        });
    }

    internal static IAiMove StrayFlames(ChaosMystery inferno)
    {
        if (!inferno.SolutionIsChariot)
            return AiMove.All(new Vector2(0f, 0f));

        const float radius = 11f;
        var coords = new Vector2?[8];
        for (var i = 0; i < 8; i++)
        {
            var th = i * MathF.PI / 4f;
            coords[i] = new Vector2(MathF.Sin(th) * radius, MathF.Cos(th) * radius);
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    internal static IAiMove StraySprayAndMystery(ChaosMystery water, MysteryCast mystery) =>
        AiMove.All(water.SolutionIsChariot ? MysterySafeSpots.Far(mystery) : MysterySafeSpots.Near(mystery));

    private const float AntilightLocalX = 8f;
    internal static IAiMove FloodOfNaught(UmadP4KefkaSaysState state)
    {
        var coords = new Vector2?[8];
        for (var i = 0; i < 8; i++)
        {
            var role = state.Wave3[i];
            var rightSide = (i % 2 == 0) ^ state.Wounds[i] ^ (state.Antilights[0].Antilight == Antilight.White);
            var local = new Vector3(rightSide ? -AntilightLocalX : AntilightLocalX, 0f, 0f);
            var world = state.NeoExdeathDirection.Apply(local);
            coords[(int)role] = new Vector2(world.X, world.Z);
        }
        return AiMove.Create(coords).NaturalOrder();
    }
}
