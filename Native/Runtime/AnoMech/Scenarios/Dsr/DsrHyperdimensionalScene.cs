using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrHyperdimensionalScene
{
    private sealed class Owner(float resolve, int action)
    {
        internal readonly float Resolve = resolve;
        internal readonly int Action = action;
        internal SimEnemy? Actor;
        internal bool Consumed;
    }

    private readonly List<Owner> owners = [];
    private readonly List<object> attempts = [];
    private bool prepared;

    internal void Update(DsrEncounter encounter, SimWorld world)
    {
        if (encounter.Phase != Rules.Phase.P1Knights || !encounter.SourcePureHeart)
        {
            if (prepared) Clear();
            return;
        }
        if (!prepared && encounter.Cues.Any(cue => cue.Kind == "CastStart" && cue.ActionId == 25302))
        {
            prepared = true;
            var origin = encounter.FindActor("SerGrinnaux")?.Position ?? new Vec2();
            foreach (var wave in encounter.Timeline.Where(entry => entry.Component == "HyperdimensionalSlash" && entry.Kind == "Mechanic"))
                foreach (var action in new[] { 25303, 25303, 25303, 25303, 25582 })
                {
                    var owner = new Owner(wave.At, action);
                    owners.Add(owner);
                    if (encounter.Time >= wave.At) continue;
                    owner.Actor = world.SpawnEnemy(new EnemySpawnConfig(0x233C, Level: 90,
                        Targetable: false, EnemyList: EnemyListMode.Never, Engaged: false,
                        Visibility: SpawnVisibility.InvisibleHelper,
                        Placement: new Placement(new Vector3(origin.X, 0, origin.Y), 0)));
                    if (owner.Actor == null) world.Fail("DSR Hyperdimensional helper allocation failed", true);
                }
        }
        foreach (var owner in owners)
            if (encounter.Time >= owner.Resolve + 1.5f) Retire(owner);
    }

    internal bool Present(Cue cue, DsrEncounter encounter, EnemyAction action)
    {
        if (encounter.Phase != Rules.Phase.P1Knights || !encounter.SourcePureHeart || cue.Kind != "Resolve" ||
            cue.ActionId is not (25303 or 25582)) return false;
        var owner = owners.FirstOrDefault(owner => !owner.Consumed && owner.Action == cue.ActionId &&
            MathF.Abs(owner.Resolve - (cue.AssociatedHazard?.Resolve ?? cue.At)) < .001f);
        if (owner == null) return true;
        owner.Consumed = true;
        var ready = owner.Actor is { IsActive: true, Dead: false, Health: > 0, Proxy.Exists: true };
        attempts.Add(new { cue.ActionId, cue.At, owner.Resolve, SourceEntityId = owner.Actor?.EntityId ?? 0,
            ReadyAtOriginalCue = ready });
        if (ready)
        {
            var actor = owner.Actor!;
            actor.SetPosition(new Placement(new Vector3(cue.Position.X, 0, cue.Position.Y), cue.Facing));
            actor.TryResolveAndReleaseNow(action, actor);
        }
        return true;
    }

    internal object Capture() => new
    {
        Scope = "Source-profile helper preparation from the existing visual cast; not a measured retail spawn clock.",
        Prepared = prepared,
        Actors = owners.Select(owner => new { owner.Resolve, ActionId = owner.Action, owner.Consumed,
            EntityId = owner.Actor?.EntityId ?? 0, Active = owner.Actor?.IsActive ?? false,
            NativeExists = owner.Actor?.Proxy?.Exists ?? false }).ToArray(),
        Attempts = attempts.ToArray()
    };

    private static void Retire(Owner owner)
    {
        if (owner.Actor is not { IsActive: true } actor) return;
        actor.CancelCast(CastCancelReason.Silent);
        actor.Despawn();
    }

    internal void Clear()
    {
        foreach (var owner in owners) Retire(owner);
        owners.Clear(); attempts.Clear(); prepared = false;
    }
}
