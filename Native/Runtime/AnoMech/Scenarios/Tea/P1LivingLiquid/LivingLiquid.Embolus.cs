using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    // The launch snapshots the boss once. Speed and collision margins are
    // simulation estimates, independent of the party's movement strategy.
    private const float OrbSpeed = 1.6f;
    private readonly List<Embolus> orbs = [];
    private readonly record struct Embolus(SimEnemy Actor, Vector2 Axis);

    private void LaunchOrbs()
    {
        var aim = Flat(liquid);
        foreach (var source in World.Stream("tea.embolus").Shuffle(tornadoes).Take(2))
        {
            var origin = Flat(source);
            source.Cast((uint)TeaSkill.Pressurize);
            if (Spawn(BNpcBaseId.Embolus, BNpcNameId.Embolus, origin) is not { } orb) return;
            var axis = Within(aim, origin, .01f) ? Vector2.UnitX : Vector2.Normalize(aim - origin);
            orb.MoveTo(Xz(origin + axis * 42), OrbSpeed);
            orbs.Add(new(orb, axis));
        }
    }

    private void AdvanceOrbs()
    {
        for (var i = orbs.Count - 1; i >= 0; --i)
        {
            var orb = orbs[i].Actor;
            var at = Flat(orb);
            if (TouchesOrb(at))
            {
                orb.Cast(TeaHits.Hit(TeaSkill.Outburst, Severity.Lethal));
                At(Time + 1, () => orb.Despawn());
            }
            else if (at.LengthSquared() >= 20 * 20) orb.Despawn();
            else continue;
            orbs.RemoveAt(i);
        }
    }

    private bool TouchesOrb(Vector2 at)
    {
        if (Within(at, Flat(liquid), 4.5f) || hand != null && Within(at, Flat(hand), 2.6f)) return true;
        for (var seat = 0; seat < 8; seat++)
            if (Seat(seat) is { } member && Within(at, Flat(member), 1.25f)) return true;
        return false;
    }
}
