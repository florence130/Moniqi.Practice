using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// The fragment is a friendly NPC. Normal player hit resolution never applies a party damage roll to it.
internal sealed class FruFragmentHits(SimWorld world, SimEnemy fragment, FruMechanicActors actors, FruDamageReceipts receipts)
{
    private sealed record Hit(uint Action, ActionActorSnapshot Source, ActionActorSnapshot Target, DamageEventContext Context,
        uint Amount, float Delay);
    private readonly Dictionary<Guid, Hit> snapshots = [];

    internal void Snapshot(ActionResolved e, bool ownedCaster)
    {
        if (!ownedCaster || e.ExecutionId is not { } id || !e.NpcHits.Contains(fragment) ||
            ActionActorSnapshot.Capture(e.Caster) is not { } source || ActionActorSnapshot.Capture(fragment) is not { } target) return;
        (uint amount, float delay) = e.Action.ActionId switch
        {
            40227 or 40228 => (16118u, 1.47f), 40239 or 40298 => (16118u, 1.06f),
            40252 or 40253 => (16118u, .62f), 40299 => (16118u, .67f), 40332 => (16118u, 1.65f),
            40281 => (6044u, .76f),
            40190 => (69578u, .64f), 40215 => (83535u, .8f), 40216 => (84084u, .8f),
            40238 => (84447u, .7f), 40271 => (46696u, .55f), 40274 => (45227u, .62f),
            40277 => (88725u, .85f), 40303 => (79562u, .78f), 40305 => (9999999u, .89f), _ => (0u, 0f)
        };
        if (amount != 0) snapshots.TryAdd(id, new(e.Action.ActionId, source, target, world.DamageContext, amount, delay));
    }

    internal void Release(ActionReleased e)
    {
        if (!snapshots.TryGetValue(e.ExecutionId, out var hit) || e.Sequence == 0 || e.Action.ActionId != hit.Action ||
            !ReferenceEquals(hit.Source.Actor, e.Caster)) return;
        snapshots.Remove(e.ExecutionId);
        actors.At(Math.Max(0, e.WorldTime + hit.Delay - world.Events.Elapsed), () =>
        {
            if (hit.Context != world.DamageContext || !hit.Source.IsCurrent || !hit.Target.IsCurrent) return;
            receipts.ExpectFragmentHit(e.ExecutionId, (SimEnemy)e.Caster, hit.Action);
            fragment.ApplyDamage(hit.Amount, hit.Action, source: e.Caster, executionId: e.ExecutionId);
        });
    }
}
