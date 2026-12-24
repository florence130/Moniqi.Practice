using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.ActionLab;

internal sealed partial class ActionLabScenario
{
    private Vector3? returnPoint;
    private static bool Travels(uint action) => ForcedMove.Skill.Frames(action).Length != 0;

    private Vector3 GroundPoint(SimPlayer player, ActionMove move, Placement aim)
    {
        if (move.SheetId is 29551 or 41507 && returnPoint is { } saved) return saved;
        if (move.SheetId is 29094 or 29514 or 39215) return player.Position;
        var point = Aim == LabAim.Cursor ? Cursor : null;
        if (point == null && Aim == LabAim.Assist)
            point = Primary(move.Aim(aim), player)?.Position;
        var to = point ?? aim.MoveForward(Math.Min(10, move.Reach)).Position;
        var d = to - player.Position;
        if (d.Length() > move.Reach) to = player.Position + Vector3.Normalize(d) * move.Reach;
        return ClampToArena(to);
    }

    private static Vector3 ClampToArena(Vector3 point)
    {
        point.Y = 0;
        return point.Length() > Radius - .08f ? Vector3.Normalize(point) * (Radius - .08f) : point;
    }

    private SimEnemy? Primary(ActionArea area, SimPlayer player, bool dash = false)
    {
        float best = float.PositiveInfinity;
        SimEnemy? selected = null;
        foreach (var enemy in enemies)
        {
            if (!CombatAttackTarget.Available(enemy) || !area.Covers(enemy.Position, enemy.HitboxRadius)) continue;
            if (dash && Vector3.Distance(player.Position, enemy.Position) > area.Reach + enemy.HitboxRadius) continue;
            if (Aim == LabAim.Assist && enemy.GameObjectId.Id == SelectedTarget) return enemy;
            var pose = area.Pose;
            float angle = MathF.Abs(MathF.IEEERemainder(pose.Face(enemy.Position).Rotation - pose.Rotation, MathF.Tau));
            float score = angle + Vector3.Distance(player.Position, enemy.Position) * .018f;
            if (score < best) { best = score; selected = enemy; }
        }
        return selected;
    }

    private List<SimEnemy> SelectTargets(ActionSwing swing, SimPlayer player)
    {
        var selected = new List<SimEnemy>();
        var move = swing.Move;
        if (!move.Hostile && move.Potency == 0 && move.SheetId is not (29094 or 29266 or 29267 or 29412 or 29432 or 29514 or 29553 or 29673 or 29678 or 39215))
            return selected;
        var area = swing.Area(player.Position);
        if (move.SheetId == 29095 && effects.Earth is { } earth)
            area = move.Aim(new(earth, swing.Heading));
        var primary = move.Single || move.Splash > 0 && !move.Ground || move.SheetId == ActionLoadout.Kick
            ? enemies.Find(e => e.GameObjectId.Id == swing.Target && CombatAttackTarget.Available(e) &&
                area.Covers(e.Position, e.HitboxRadius))
            : Primary(area, player);
        if (move.SheetId == ActionLoadout.Kick)
        {
            if (primary == null) return selected;
            float distance = Vector3.Distance(player.Position, primary.Position);
            if (distance > move.Reach + primary.HitboxRadius) return selected;
            area = area with { Pose = area.Pose.Face(primary.Position), Reach = Math.Min(distance, move.Reach) };
        }
        if (move.Single)
        {
            if (primary != null) selected.Add(primary);
            return selected;
        }
        if (move.Splash > 0)
        {
            if (swing.Point == null && primary == null) return selected;
            var center = swing.Point ?? primary!.Position;
            area = new(new(center, swing.Heading), CastType.Circle, move.SheetId == 29234 ? 12 : move.Splash);
        }
        if (primary != null && (!move.SelfCentered || Book.Adventure && move.Potency > 0) &&
            area.Covers(primary.Position, primary.HitboxRadius)) selected.Add(primary);
        foreach (var enemy in enemies)
        {
            if (selected.Contains(enemy) || !CombatAttackTarget.Available(enemy)) continue;
            if (area.Covers(enemy.Position, enemy.HitboxRadius) || move.SheetId == 29097 &&
                (area with { Pose = area.Pose.AddToRotation(MathF.PI) }).Covers(enemy.Position, enemy.HitboxRadius))
                selected.Add(enemy);
        }
        return selected;
    }

    private static void Displace(uint action, SimPlayer player, List<SimEnemy> victims)
    {
        if (action is not (29094 or 29394)) return;
        foreach (var enemy in victims)
        {
            if (!CombatAttackTarget.Available(enemy) || enemy.SpawnConfig.BNpcBaseId == LabOpponent.Dummy) continue;
            var direction = enemy.Position - player.Position;
            direction.Y = 0;
            var length = direction.Length();
            if (length < .01f) continue;
            direction /= length;
            if (action == 29094)
            {
                float stop = player.HitboxRadius + enemy.HitboxRadius;
                if (length > stop) enemy.ApplyAttract(player.Position + direction * stop, 25);
            }
            else
            {
                float dot = Vector3.Dot(enemy.Position, direction);
                float edge = MathF.Sqrt(Math.Max(0, dot * dot + Radius * Radius - enemy.Position.LengthSquared())) - dot - .05f;
                if (edge > .05f) enemy.Push(player.Position, Math.Min(10, edge), .4f, keepInPractice: true);
            }
        }
    }

    private bool TryLanding(ActionSwing swing, SimPlayer player, SimEnemy? primary, out Vector3? landing)
    {
        landing = null;
        var id = swing.Move.SheetId;
        if (!Travels(id)) return true;
        var from = player.Position;
        var pose = new Placement(from, swing.Heading);
        Vector3 to;
        float range;
        if (id is 29494 or 29399 or 29700 or 29430 or 29550 or 39210 or 41506)
        {
            if (id is 29399 or 29700 && primary == null) return false;
            var distance = id switch { 29494 or 29700 => -15, 29399 => -10, 29430 => 10, _ => 15 };
            range = Math.Abs(distance);
            var dir = pose.MoveForward(Math.Sign(distance)).Position - from;
            float dot = from.X * dir.X + from.Z * dir.Z;
            var edge = MathF.Sqrt(Math.Max(0, dot * dot + Radius * Radius - from.LengthSquared())) - dot - .05f;
            to = from + dir * Math.Clamp(edge, 0, range);
        }
        else if (id is 29513 or 29551 or 41507)
        {
            if (swing.Point is not { } point) return false;
            range = Math.Max(1, Book.Row(id).Range);
            to = point;
        }
        else
        {
            if (primary == null) return false;
            var delta = primary.Position - from;
            delta.Y = 0;
            var contact = player.HitboxRadius + primary.HitboxRadius;
            var distance = delta.Length();
            if (distance <= contact + .001f) return true;
            range = swing.Move.Reach + contact;
            to = from + delta / distance * (distance - contact);
        }
        to = ClampToArena(to);
        if (!OwnedWorldCombatTransport.ClearReturnPath(from, to, range + .01f, world.Obstacles, world.IsOutsideArena)) return false;
        if (id is 29550 or 41506) returnPoint = from;
        if (id is 29551 or 41507) returnPoint = null;
        if (Vector3.DistanceSquared(from, to) > .01f) landing = to;
        return true;
    }
}
