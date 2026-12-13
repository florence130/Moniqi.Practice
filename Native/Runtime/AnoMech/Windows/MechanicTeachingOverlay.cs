using System;
using System.Numerics;
using AnoMech.Core.Game;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Windows;

internal static class MechanicTeachingOverlay
{

    internal static void Draw()
    {
        var game = Plugin.Game;
        if (game?.Mode is not (SessionMode.Local or SessionMode.Host) || !MechanicTeaching.CanPresent(game) ||
            game.World.Teaching.Read() is not { } frame || game.Player is not { } player) return;
        var draw = ImGui.GetBackgroundDrawList();
        const uint gold = 0xFF36DAFF;
        if (frame.hasPoint)
        {
            var center = game.World.Coordinates.ToGlobal(new Vector3(frame.x, player.Position.Y + .08f, frame.z));
            var radius = 1.15f + .15f * MathF.Sin(game.World.Events.Elapsed * 4f);
            Vector2? previous = null;
            for (var i = 0; i <= 32; i++)
            {
                var angle = i * MathF.Tau / 32f;
                var edge = center + new Vector3(MathF.Cos(angle) * radius, 0, MathF.Sin(angle) * radius);
                if (!Plugin.GameGui.WorldToScreen(edge, out var screen)) { previous = null; continue; }
                if (previous is { } from) draw.AddLine(from, screen, gold, 3f);
                previous = screen;
            }
        }
    }
}
