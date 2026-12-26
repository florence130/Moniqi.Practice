using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed class CombatPassageChannel(SimWorld world)
{
    // The initial pulse uses the real channel status. 6MaK/6 +85.363
    // grants five seconds to each ally in range, including after the channel ends at +85.944.
    private sealed record PassageChannel(ActionActorSnapshot Source, float Radius, float Deadline, Vector3 Position, float Direction);
    private PassageChannel? passage;
    private SimStatus? passageStatus;
    private float nextPassagePulse;

    internal static bool PassageCovers(Vector3 source, float facing, Vector3 target, float radius, float hitbox)
    {
        var dx = target.X - source.X;
        var dz = target.Z - source.Z;
        var distance = MathF.Sqrt(dx * dx + dz * dz);
        if (distance > radius + hitbox) return false;
        if (distance <= hitbox) return true;
        // Rear sector approximation. Include recipients whose hitbox intersects its edge.
        var behind = -dx * MathF.Sin(facing) - dz * MathF.Cos(facing);
        var side = MathF.Abs(dx * MathF.Cos(facing) - dz * MathF.Sin(facing));
        return behind >= -hitbox && side * .5f - behind * .8660254f <= hitbox;
    }

    internal bool Active => passage != null;

    internal void BeginPassage(SimCharacter caster, float radius)
    {
        if (caster.Proxy?.ClassJob != 19 || radius <= 0 || ActionActorSnapshot.Capture(caster) is not { } life) return;
        if (caster is SimPartyNpc { AiEnabled: true })
        {
            var group = world.Party.ActiveMembers().Where(m => m != caster &&
                Vector3.Distance(m.Position, caster.Position) <= radius + m.HitboxRadius).ToArray();
            var best = group.Select(m => caster.Placement().Face(m.Position).Rotation + MathF.PI).Prepend(caster.Rotation)
                .OrderByDescending(facing => group.Count(m => PassageCovers(caster.Position, facing, m.Position, radius, m.HitboxRadius))).First();
            caster.TurnTo(best);
        }
        passage = new(life, radius, world.Events.Elapsed + 1.5f, caster.Position, caster.Rotation);
        passageStatus = null;
        nextPassagePulse = world.Events.Elapsed;
    }

    internal void UpdatePassage(float now)
    {
        if (passage is not { } channel) return;
        var caster = channel.Source.Actor;
        var provider = caster.FindStatus(1175, caster.GameObjectId);
        var moved = Vector3.DistanceSquared(caster.Position, channel.Position) > .01f ||
            MathF.Cos(caster.Rotation - channel.Direction) < .999f;
        if (!channel.Source.IsCurrent || moved ||
            (passageStatus != null ? !ReferenceEquals(provider, passageStatus) || !passageStatus.IsActive : now > channel.Deadline))
        {
            if (moved && channel.Source.IsCurrent && provider != null &&
                (passageStatus == null || ReferenceEquals(provider, passageStatus))) provider.Despawn();
            passage = null;
            return;
        }
        if (provider == null || now < nextPassagePulse) return;
        if (passageStatus == null && Natives.Data?.Action(7385)?.ReleaseTimeline is { } timeline &&
            caster.Proxy is IActionTimelineReadback read && read.TryReadActionTimeline(timeline.Id, out var playback) && !playback.Present)
            caster.PlayActionTimeline(timeline.Id);
        passageStatus = provider;
        nextPassagePulse = now + 3;
        foreach (var member in world.Party.ActiveMembers())
            if (member != caster && PassageCovers(caster.Position, caster.Rotation, member.Position, channel.Radius, member.HitboxRadius))
                member.AddStatus(1176, 5, 1, true, caster.GameObjectId);
    }
}
