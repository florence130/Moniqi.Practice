using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    // FRU100 Passage v1. The initial pulse uses the real channel status. 6MaK/6 +85.363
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

    private void BeginPassage(SimCharacter caster, float radius)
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

    private void UpdatePassage(float now)
    {
        if (passage is not { } channel) return;
        var caster = channel.Source.Actor;
        var provider = caster.FindStatus(1175, caster.GameObjectId);
        if (!channel.Source.IsCurrent || Vector3.DistanceSquared(caster.Position, channel.Position) > .01f ||
            MathF.Cos(caster.Rotation - channel.Direction) < .999f ||
            (passageStatus != null ? !ReferenceEquals(provider, passageStatus) || !passageStatus.IsActive : now > channel.Deadline))
        {
            passage = null;
            return;
        }
        if (provider == null || now < nextPassagePulse) return;
        passageStatus = provider;
        nextPassagePulse = now + 3;
        foreach (var member in world.Party.ActiveMembers())
            if (member != caster && PassageCovers(caster.Position, caster.Rotation, member.Position, channel.Radius, member.HitboxRadius))
                member.AddStatus(1176, 5, 1, true, caster.GameObjectId);
    }
}
