#nullable enable
using System;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // Prepare from the accepted target and pre-press position. Replays return before this point.
    private bool TryPrepareManualMovement(CombatJobActionMetadata row, CombatActorToken primary,
        Vector3? ground, out Action? move)
    {
        move = null;
        var id = row.ActionId;
        float forward = id switch { 16010 => 10, 24401 or 34684 or 37008 => 15, 94 or 24402 => -15, _ => 0 };
        float retreat = id switch { 112 or 7493 => 10, 7515 => 15, _ => 0 };
        bool approach = id is 96 or 155 or 7386 or 7492 or 7506 or 16461 or 16480 or 24295 or
            25753 or 25777 or 25835 or 34646 or 36926 or 36934 or 36951;
        string? field = id switch { 24403 => "THRESHOLD", 7419 => "LEY_LINES", _ => null };
        if (forward == 0 && retreat == 0 && !approach && field == null && id != 2262) return true;
        if (field != null) ground = TryGetGroundCenter(field, out var center) ? center : null;
        if (transport is OwnedWorldCombatTransport owned &&
            (move = owned.PrepareManualMovement(source, localPlayer, primary, row, ground, forward, retreat, approach)) != null)
            return true;
        UnsupportedActionReason = "Movement requires an eligible caster and a reachable destination.";
        return false;
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal static bool ClearReturnPath(Vector3 start, Vector3 end, float range, ObstacleField obstacles, Func<Vector3, bool> outside)
    {
        var distance = Vector3.Distance(start, end);
        if (!float.IsFinite(distance) || distance > range || outside(start) || outside(end)) return false;
        var from = new Vector2(start.X, start.Z);
        var delta = new Vector2(end.X, end.Z) - from;
        var length = delta.Length();
        if (!obstacles.IsPathClear(from, Vector2.Zero, 0) ||
            length > .001f && !obstacles.IsPathClear(from, delta / length, length)) return false;
        for (var d = .5f; d < length; d += .5f)
            if (outside(Vector3.Lerp(start, end, d / length))) return false;
        return true;
    }

    internal Action? PrepareManualMovement(CombatActorToken source, bool local, CombatActorToken primary,
        CombatJobActionMetadata row, Vector3? ground, float forward, float retreat, bool approach)
    {
        if (!TryRead(source, out var state, out _) || state is not { Alive: true, Hostile: false, PartyMember: true } ||
            state.LocalPlayer != local) return null;
        var actor = Get(source).Actor;
        if (!actor.IsAlive() || actor.MovementLocked || actor.ActionsLocked || actor.IsForcedMoving ||
            actor.ActorControl.Confused || actor.ClientPosition is not { } displayed) return null;
        var start = actor.Position;
        var facing = actor.Rotation;
        var direction = new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
        var range = row.Range;
        Vector3 end;
        if (forward != 0)
        {
            end = start + direction * forward;
            range = MathF.Abs(forward);
        }
        else if (approach || retreat > 0)
        {
            if (primary == source || !TryRead(primary, out var target, out _) || target is not { Alive: true, Targetable: true } ||
                !(target.Hostile ? row.CanTargetHostile : row.CanTargetParty && target.PartyMember)) return null;
            var recipient = Get(primary).Actor;
            var contact = actor.HitboxRadius + recipient.HitboxRadius;
            if (recipient.ClientPosition is not { } visible || !(Vector3.Distance(displayed, visible) <= range + contact) ||
                !(Vector3.Distance(start, recipient.Position) <= range + contact)) return null;
            var offset = recipient.Position - start;
            offset.Y = 0;
            var distance = offset.Length();
            if (distance > .001f) direction = offset / distance;
            facing = MathF.Atan2(direction.X, direction.Z);
            // At contact an offensive closer still has to deal damage and spend its charge.
            if (approach && distance <= contact + .001f) return static () => { };
            end = start + direction * (approach ? distance - contact : -retreat);
            if (!approach) range = retreat;
        }
        else if (ground is { } point) end = world.Coordinates.ToLocal(point);
        else return null;
        // A chosen point must be in range from both positions, even during client prediction.
        var displayRange = ground.HasValue ? range : range + Vector3.Distance(start, displayed);
        if (!float.IsFinite(facing) || !ClearReturnPath(start, end, range + .001f, world.Obstacles, world.IsOutsideArena) ||
            displayed != start && !ClearReturnPath(displayed, end, displayRange + .001f,
                world.Obstacles, world.IsOutsideArena)) return null;
        return () =>
        {
            actor.StopMoving();
            actor.MoveBySkill(new Placement(end, facing), row.ActionId);
        };
    }
}
