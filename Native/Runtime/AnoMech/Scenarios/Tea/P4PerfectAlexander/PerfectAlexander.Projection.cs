using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    private const ushort FateStatus = 2195;
    private readonly SimEnemy?[] shadows = new SimEnemy?[8];
    private readonly SimEnemy?[] projections = new SimEnemy?[4];
    private readonly List<SimTether> links = [];

    private void Project(int[] roles, float duration, Func<int, Vector2> positions)
    {
        ClearProjection();
        orders = roles;
        for (var role = 0; role < roles.Length; role++)
        {
            if (Seat(roles[role]) is not { } owner) continue;
            var point = positions(role);
            if (Spawn(BNpcBaseId.FateProjection, HelperName, point) is not { } shadow) return;
            shadows[role] = shadow;
            if (owner.HasStatus(StatusId.EnigmaCodex)) links.Add(World.Tether(owner, shadow, TetherId.FateProjection, duration));
        }
    }

    private void ProjectBoss(int index, Vector2 point) => projections[index] =
        Spawn(BNpcBaseId.PerfectAlexander, HelperName, point, rotation: Heading(point, Vector2.Zero));

    private void Preview(int role, TeaSkill skill)
    {
        if (shadows[role] is { IsActive: true } shadow) Helper(Flat(shadow))?.Cast((uint)skill, shadow);
    }

    private void ClearShadows()
    {
        foreach (var link in links) if (link.IsActive) link.Despawn();
        links.Clear();
        RemoveActors(shadows);
    }

    private void ClearProjection()
    {
        ClearShadows();
        RemoveActors(projections);
    }

    private static void RemoveActors(SimEnemy?[] actors)
    {
        foreach (var actor in actors) if (actor is { IsActive: true }) actor.Despawn();
        Array.Clear(actors);
    }

    private void ResumeCombat(float at)
    {
        At(at, () =>
        {
            ClearProjection();
            boss.SetTargetable(true);
        });
        Move(at, DefaultPosition);
    }
}
