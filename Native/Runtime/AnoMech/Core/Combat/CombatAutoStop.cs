using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// One decision per confirmed boss life. Offense resumes once, even if a burst
// immediately afterwards makes another pause look possible.
internal sealed class CombatAutoStop
{
    private SimEnemy? boss;
    private DamageEventContext? context;
    private long life;
    private double? rate;
    private bool resumed;
    private double previousTime;
    private uint previousHealth;
    private double averageStart;
    private uint averageHealth;
    private bool following;
    private double expires;

    internal static bool Enabled => Plugin.Game?.Mode is SessionMode.Host or SessionMode.Peer &&
        Plugin.Multiplayer is { InSession: true } room
        ? room.Session.AiBonuses?.autoStop == true : Plugin.Config?.AiAutoStop == true;

    internal bool Holding(SimWorld world) => Enabled && boss != null && boss.LifeRevision == life &&
        world.DamageContext == context && CombatAttackTarget.Available(boss) &&
        (following ? world.Events.Elapsed < expires : rate.HasValue);

    internal SimEnemy? HeldBoss(SimWorld world) => Holding(world) ? boss : null;

    internal void Clear()
    {
        boss = null;
        rate = null;
        following = resumed = false;
        expires = 0;
    }

    internal void Follow(SimWorld world, SimEnemy? target)
    {
        Clear();
        if (target == null || !Enabled || !CombatAttackTarget.Available(target)) return;
        boss = target;
        life = target.LifeRevision;
        context = world.DamageContext;
        following = true;
        expires = world.Events.Elapsed + 1.5;
    }

    // A threshold phase continues until its scripted check, even at one HP.
    // The encounter has already confirmed success and refreshes the hold every tick.
    internal void UntilPhaseCheck(SimWorld world, SimEnemy target) => Follow(world, target);

    internal void Update(SimWorld world, SimEnemy? target, double? remaining)
    {
        if (!Enabled || target == null || !CombatAttackTarget.Available(target) ||
            remaining is not > 0 || !double.IsFinite(remaining.Value) || remaining > 600 ||
            target.MaxHealth == 0 || target.Health <= target.HealthFloor)
        {
            Clear();
            return;
        }
        var now = world.Events.Elapsed;
        var health = target.Health - target.HealthFloor;
        if (boss != target || context != world.DamageContext || life != target.LifeRevision ||
            now < previousTime || health > previousHealth || following)
        {
            Clear();
            boss = target;
            life = target.LifeRevision;
            context = world.DamageContext;
            averageStart = now;
            averageHealth = health;
        }
        previousTime = now;
        previousHealth = health;
        if (resumed) return;
        var estimate = target.EstimatedTargetableSeconds(world.DamageContext, now);
        var fullParty = world.Party.ActiveMembers().Count() == 8;
        if (rate is { } heldRate)
        {
            if (!fullParty || remaining <= ResumeLead(health / heldRate))
            {
                rate = null;
                resumed = true;
            }
            return;
        }
        if (!fullParty || health > target.MaxHealth * .04 || estimate is not > 0 || averageHealth <= health) return;
        var kill = Math.Max(estimate.Value, health * (double)(now - averageStart) / (averageHealth - health));
        if (!double.IsFinite(kill) || remaining <= ResumeLead(kill) + 1.5) return;
        rate = health / kill;
    }

    internal static double ResumeLead(double kill) => 3.5 + 1.45 * kill;
}
