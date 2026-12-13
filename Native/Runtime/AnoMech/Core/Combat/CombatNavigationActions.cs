using System;
using System.Numerics;
using AnoMech.Core.Game.Geometry;

namespace AnoMech.Core.Combat;

internal static class CombatNavigationActions
{
    internal static double? DragoonJumpLock(string key) => key switch
    {
        "HIGH_JUMP" or "DRAGONFIRE_DIVE" => .8,
        "STARDIVER" => 1.5,
        _ => null,
    };

    internal static bool DragoonJumpCrossesDeparture(string key, float? departure, float now) =>
        departure is { } at && DragoonJumpLock(key) is { } duration && at - now <= duration + .2;

    internal static bool IsDirectionalDash(uint action) => action is 16010 or 24401 or 24402;

    internal static bool IsTargetedGapCloser(uint action) =>
        action is 95 or 96 or 7386 or 7492 or 7506 or 16154 or 16461 or 16472 or 16480 or
            25753 or 25754 or 25762 or 25777 or 25835 or 34646 or 36926 or 36934 or 36951;

    internal static bool BlocksTargetedGapCloser(uint action, bool meleeOrTank, Vector3 actorPosition, float actorRadius,
        Vector3 targetPosition, float targetRadius, Vector3? moveDestination, bool forcedOrMechanicOwned, float? departureAt, float now)
    {
        if (!IsTargetedGapCloser(action)) return false;
        if (forcedOrMechanicOwned || departureAt is { } dep && dep - now <= 2.2f) return true;
        const float meleeReach = 3.2f;
        if (moveDestination is { } goal)
            return Vector3.Distance(goal, targetPosition) - actorRadius - targetRadius > meleeReach;
        return meleeOrTank && Vector3.Distance(actorPosition, targetPosition) - actorRadius - targetRadius > meleeReach;
    }

    // A recorded button has no bearing. Use a dash only along a current walk order
    // with room for the full displacement from both observed transforms.
    internal static float? DashFacing(uint action, Vector3 position, Vector3? destination, ObstacleField obstacles, Func<Vector3, bool>? outside = null, Vector3? clientPosition = null, float? clientFacing = null)
    {
        float distance = action == 16010 ? 10 : 15;
        if (!IsDirectionalDash(action) || destination is not { } goal) return null;
        var start = new Vector2(position.X, position.Z);
        var offset = new Vector2(goal.X, goal.Z) - start;
        if (offset.LengthSquared() < (distance - .25f) * (distance - .25f)) return null;
        var direction = Vector2.Normalize(offset);
        bool ClearFrom(Vector3 origin, Vector2 heading) => outside?.Invoke(origin) != true &&
            outside?.Invoke(origin + new Vector3(heading.X, 0, heading.Y) * distance) != true &&
            obstacles.IsPathClear(new Vector2(origin.X, origin.Z), heading, distance);
        if (!ClearFrom(position, direction)) return null;
        if (clientPosition is { } client)
        {
            if (!ClearFrom(client, direction)) return null;
            if (clientFacing is { } angle)
            {
                var actual = new Vector2(MathF.Sin(angle), MathF.Cos(angle)) * (action == 24402 ? -1 : 1);
                // Turning the model takes several frames. Require its current heading to reach
                // the route within one unit, even when both endpoints would be inside the arena.
                if (!float.IsFinite(angle) || Vector2.Distance(actual, direction) * distance > 1 || !ClearFrom(client, actual)) return null;
            }
        }
        return action == 24402 ? MathF.Atan2(-direction.X, -direction.Y) : MathF.Atan2(direction.X, direction.Y);
    }
}
