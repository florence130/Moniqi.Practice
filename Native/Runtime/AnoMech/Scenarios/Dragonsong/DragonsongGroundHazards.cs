using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

// A pool inherits the action's snapshot position, but its clocks start on confirmed release.
internal sealed class DragonsongGroundHazards
{
    private readonly Dictionary<Guid, Vector3> snapshots = [];
    private readonly List<(Vector3 At, float ArmsAt, float Radius, ushort Status, string Reason)> pools = [];
    private readonly DragonsongGroundEffects effects = new();
    private readonly DragonsongGroundDots dots = new();

    internal void Snapshot(ActionResolved hit)
    {
        if (hit.ExecutionId is { } id) snapshots[id] = DragonsongHelpers.Flat(hit.Origin.Position);
    }

    internal Vector3? Release(SimWorld world, ActionReleased release, uint model, float radius,
        float visualDelay, float contactDelay, ushort status, string reason)
    {
        if (!snapshots.Remove(release.ExecutionId, out var at) || release.Sequence == 0) return null;
        effects.Add(world, model, at, visualDelay);
        pools.Add((at, release.WorldTime + contactDelay, radius, status, reason));
        return at;
    }

    internal void Tick(SimWorld world)
    {
        if (pools.Count == 0) return;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (!member.IsAlive() || member.PracticeProtected) continue;
            var at = DragonsongHelpers.Flat(member.Position);
            foreach (var pool in pools)
                if (world.Events.Elapsed >= pool.ArmsAt && Vector3.DistanceSquared(at, pool.At) < pool.Radius * pool.Radius)
                    dots.Apply(world, member, pool.Status, pool.Reason);
        }
    }

    internal void ClearPools()
    {
        snapshots.Clear();
        pools.Clear();
        effects.Clear();
    }

    internal void Reset()
    {
        ClearPools();
        dots.Clear();
    }
}

// Practice approximates lethal environmental damage on the next three-second tick.
// A removed status, a new life or leaving the encounter cancels the pending tick.
internal sealed class DragonsongGroundDots
{
    private readonly List<SimStatus> applied = [];

    internal void Apply(SimWorld world, SimCharacter member, ushort id, string reason)
    {
        if (member.PracticeProtected || member.HasStatus(id) || ActionActorSnapshot.Capture(member) is not { } target ||
            member.AddStatus(id, 30f) is not { } status) return;
        applied.Add(status);
        var revision = status.Revision;
        var context = world.DamageContext;
        world.Events.Add(3f - world.Events.Elapsed % 3f, () =>
        {
            if (!target.IsCurrent || !status.IsActive || status.Revision != revision ||
                world.DamageContext != context || !world.Map.IsInInstance || !world.Party.AllMembers().Contains(member) ||
                !ReferenceEquals(member.FindStatus(id), status)) return;
            if (member.PracticeProtected) { status.Despawn(); return; }
            member.DieOfStatus(id, reason);
        });
    }

    internal void Clear()
    {
        foreach (var status in applied) status.Despawn();
        applied.Clear();
    }
}
