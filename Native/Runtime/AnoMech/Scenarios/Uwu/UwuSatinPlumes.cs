using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu;

internal sealed class UwuSatinPlumes
{
    private static readonly EnemyAction Tumult = new(ActionId.ThermalTumult)
    {
        Timing = new() { DamageDelay = .62f },
        Effects = [EnemyActionEffects.ApplyImpactStatus(StatusId.Sleep, 30)],
    };
    private readonly SimWorld world;
    private readonly List<SimEnemy> birds = [];
    private readonly HashSet<SimEnemy> missed = [];
    private readonly HashSet<SimEnemy> defeated = [];
    internal IReadOnlyList<SimEnemy> Birds => birds;
    internal bool Cleared => defeated.Count == 4 && missed.Count == 0;

    internal UwuSatinPlumes(SimWorld world)
    {
        this.world = world;
        var targets = world.Party.FilledSlots().Where(p => p.Item1.IsDps()).Select(p => p.Item2).ToList();
        var rng = world.Stream("uwu.opening.satin");
        // UNVERIFIED: exact spawn coordinates and the delay before pursuing the marked players.
        foreach (var point in new Vector3[] { new(0, 0, 17), new(17, 0, 0), new(0, 0, -17), new(-17, 0, 0) })
        {
            var bird = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SatinPlume, BNpcNameId.SatinPlume,
                Level: 70, Placement: new(point, 0), Targetable: true, MaxHealth: 35827))
                ?? throw new InvalidOperationException("Unable to spawn Satin Plume");
            birds.Add(bird);
            if (targets.Count == 0) continue;
            int index = rng.Next(targets.Count);
            var marked = targets[index];
            targets.RemoveAt(index);
            bird.SetTarget(marked, follow: false);
            world.Events.Add(3.6f, () => { if (bird.IsAlive() && marked.IsAlive()) bird.Follow(marked); });
        }
        world.Events.Add(MathF.Max(0, 40.36f - world.Events.Elapsed), CastSurvivors);
    }

    private void CastSurvivors()
    {
        bool any = false;
        foreach (var bird in birds.Where(b => b.IsAlive() && b.Health > 0))
        {
            bird.Cast(Tumult);
            any = true;
        }
        if (any) world.Events.Add(7.13f, CastSurvivors);
    }

    internal void OnDamageApplied(DamageApplied hit)
    {
        if (hit.ActualDelta > 0 && hit.HealthAfter == 0 && hit.ActionId != 0 && hit.Source?.Actor is ISimPartyMember &&
            hit.Target.Actor is SimEnemy bird && birds.Contains(bird)) defeated.Add(bird);
    }

    internal void OnActionReleased(ActionReleased action)
    {
        if (action.Action == Tumult && action.Caster is SimEnemy bird && birds.Contains(bird) && missed.Add(bird))
            world.Fail("柔羽未及时击倒，已释放热流。");
    }
}
