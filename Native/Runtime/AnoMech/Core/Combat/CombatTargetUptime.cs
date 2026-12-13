using System;
using AnoMech.Core.Game;

namespace AnoMech.Core.Combat;

// Sample only confirmed party damage on this one target. A visibility change,
// heal or break in attacking ends the observation window.
internal sealed class CombatTargetUptime
{
    private const double Window = 3;
    private DamageEventContext? context;
    private long life;
    private double previousStart, currentStart, lastHit;
    private uint previousHealth, currentHealth, lastHealth;

    internal void Observe(DamageEventContext current, long revision, double now, uint before, uint after)
    {
        if (after >= before) return;
        if (context != current || life != revision || before != lastHealth || now < lastHit || now - lastHit > Window)
        {
            previousStart = currentStart = now;
            previousHealth = currentHealth = before;
        }
        else if (now - currentStart >= Window)
        {
            previousStart = currentStart;
            previousHealth = currentHealth;
            currentStart = now;
            currentHealth = before;
        }
        context = current;
        life = revision;
        lastHit = now;
        lastHealth = after;
    }

    internal double? Remaining(DamageEventContext current, long revision, double now, uint health, uint floor)
    {
        if (current != context || revision != life || health != lastHealth || health <= floor ||
            now < lastHit || now - lastHit > Window || lastHit - previousStart < Window || previousHealth <= health) return null;
        return (health - floor) * (now - previousStart) / (previousHealth - health);
    }
}
