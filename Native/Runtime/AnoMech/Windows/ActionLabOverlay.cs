using System;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.ActionLab;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AnoMech.Windows;

// All vertices are in the simulated arena. Project short edges independently
// so an off-screen vertex cannot send a polygon through the camera.
internal static class ActionLabOverlay
{
    private const uint Mint = 0x00C3F47C, Ice = 0x00FFE77B, Gold = 0x0078D9FF, Red = 0x006168FF;
    private static uint Tint(uint rgb, float alpha) => rgb | ((uint)(255 * Math.Clamp(alpha, 0, 1)) << 24);

    internal static void Draw(Game game, ActionLabScenario run, SimPlayer player)
    {
        var draw = ImGui.GetBackgroundDrawList();
        var coordinates = game.World.Coordinates;
        var scale = ImGuiHelpers.GlobalScale;
        float now = run.Now;
        var at = player.Position;
        bool Screen(Vector3 p, out Vector2 pixel) => Plugin.GameGui.WorldToScreen(
            coordinates.ToGlobal(p + new Vector3(0, .08f, 0)), out pixel);
        void Line(Vector3 a, Vector3 b, uint color, float width)
        {
            if (Screen(a, out var start) && Screen(b, out var end)) draw.AddLine(start, end, color, width * scale);
        }
        void Arc(Vector3 center, float radius, float heading, float angle, uint color, float width, uint fill = 0)
        {
            bool visible = Screen(center, out var middle);
            int segments = Math.Clamp((int)Math.Ceiling(angle * radius * 2.8f), 12, 84);
            bool before = false;
            Vector2 previous = default;
            for (int i = 0; i <= segments; i++)
            {
                float a = heading + angle * (2f * i / segments - 1);
                var point = center + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * radius;
                bool projected = Screen(point, out var edge);
                if (projected && before)
                {
                    if (visible && fill != 0) draw.AddTriangleFilled(middle, previous, edge, fill);
                    draw.AddLine(previous, edge, color, width * scale);
                }
                before = projected;
                previous = edge;
            }
        }
        void Shape(ActionArea area, uint color, float width, uint fill = 0)
        {
            var pose = area.Pose;
            float reach = area.Reach;
            if (area.Shape is CastType.Rectangle or CastType.Rectangle2)
            {
                var left = pose.MoveRight(-area.HalfWidth);
                var right = pose.MoveRight(area.HalfWidth);
                int n = (int)MathF.Ceiling(reach / 2);
                for (int i = 0; i < n; i++)
                {
                    var a = left.MoveForward(i * reach / n).Position;
                    var b = right.MoveForward(i * reach / n).Position;
                    var c = left.MoveForward((i + 1) * reach / n).Position;
                    var d = right.MoveForward((i + 1) * reach / n).Position;
                    Line(a, c, color, width);
                    Line(b, d, color, width);
                    if (i == 0) Line(a, b, color, width);
                    if (i == n - 1) Line(c, d, color, width);
                    if (fill != 0 && Screen(a, out var pa) && Screen(b, out var pb) && Screen(c, out var pc) && Screen(d, out var pd))
                    {
                        draw.AddTriangleFilled(pa, pb, pc, fill);
                        draw.AddTriangleFilled(pb, pd, pc, fill);
                    }
                }
                return;
            }
            bool cone = area.Shape is CastType.Cone or CastType.Cone2;
            Arc(pose.Position, reach, pose.Rotation, cone ? area.HalfAngle : MathF.PI, color, width, fill);
            if (!cone) return;
            Line(pose.Position, pose.AddToRotation(-area.HalfAngle).MoveForward(reach).Position, color, width);
            Line(pose.Position, pose.AddToRotation(area.HalfAngle).MoveForward(reach).Position, color, width);
        }

        {
            Arc(Vector3.Zero, ActionLabScenario.Radius, 0, MathF.PI, Tint(Ice, .36f), 1.7f);
            var area = run.Preview(player, run.Kit.CounterRemaining(now) > 0 ? ActionButton.Heavy : ActionButton.Light);
            Shape(area, Tint(Mint, run.Kit.Windup != null ? .94f : .50f), 1.6f, Tint(Mint, .04f));
            foreach (var enemy in run.DamageTargets)
                if (CombatAttackTarget.Available(enemy) && area.Covers(enemy.Position, enemy.HitboxRadius))
                    Arc(enemy.Position, MathF.Max(.48f, enemy.HitboxRadius), 0, MathF.PI, Tint(Mint, .9f), 2);
            if (!player.IsForcedMoving && run.Kit.Steps > 0 && run.StepLanding(player) is { } landing)
            {
                Line(at, landing, Tint(Ice, .36f), 1.4f);
                Arc(landing, .38f, 0, MathF.PI, Tint(Ice, .83f), 1.7f);
            }
        }
        foreach (var foe in run.Opponents)
        {
            if (foe.Warning is not { } warning || !warning.Showing(now)) continue;
            float time = warning.End - now;
            bool hit = warning.Area.Covers(at);
            uint color = time <= ActionKit.EvadeSeconds && hit ? Gold : Red;
            Shape(warning.Area, Tint(color, hit ? .95f : .65f), hit ? 2.8f : 1.6f, Tint(color, hit ? .13f : .06f));
            if (!hit) continue;
            float progress = Math.Clamp(1 - time / (warning.End - warning.Start), 0, 1);
            Arc(at, 1.03f, MathF.PI * (1 + progress), MathF.PI * progress, Tint(color, .95f), 3);
        }
    }
}
