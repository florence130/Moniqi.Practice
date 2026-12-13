using System;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

// A status tick refers to the action that applied the status. It has its own HP execution,
// without replaying the cast effect or borrowing another hit's shield settlement.
internal sealed class ConfirmedStatusDamage(DamageEventContext context, uint action, Guid application,
    uint sequence, byte targetIndex, ActionActorSnapshot source, ActionActorSnapshot recipient, long revision)
{
    private int lastTick = -1;

    internal void ApplyTick(SimWorld world, SimStatus status, int ordinal, uint amount, DamageKind kind, string cause)
    {
        if (ordinal <= lastTick || status.DamageOrigin != this || !status.IsActive || status.Revision != revision ||
            world.DamageContext != context || !world.Map.IsInInstance || !source.IsCurrent || !recipient.IsCurrent ||
            recipient.Actor.PracticeProtected) return;
        lastTick = ordinal;
        if (amount == 0) return;
        var shield = world.PrepareEnemyDamageAbsorption?.Invoke(recipient.Actor, amount);
        var execution = Guid.NewGuid();
        if (shield == null || !shield.IsCurrent() || !shield.Commit(execution))
        {
            world.Fail("Status damage could not confirm the recipient's shield layers.", freeze: true);
            return;
        }
        var proxy = recipient.Proxy;
        uint before = proxy.Health, maximum = proxy.MaxHealth;
        var applied = recipient.Actor.ApplyDamage(shield.HealthDamage, action, cause, source.Actor, execution);
        uint after = proxy.Health;
        if (applied != Math.Min(before, shield.HealthDamage) || after != before - applied || proxy.MaxHealth != maximum)
        {
            shield.Uncertain(execution);
            world.Fail("Status damage could not confirm the recipient's health change.", freeze: true);
            return;
        }
        shield.Confirm(execution);
        var hit = new EnemyDamageConfirmation(execution, action, sequence, targetIndex, context, world.Events.Elapsed,
            new(source.Actor, source.EntityId, source.GameObjectId), source.Proxy, source.LifeRevision,
            new(recipient.Actor, recipient.EntityId, recipient.GameObjectId), proxy, recipient.Actor.LifeRevision,
            before, after, maximum, shield.HealthDamage, false, kind, PeriodicApplication: application);
        if (hit.IsCurrent(world)) world.ConfirmEnemyDamage([hit]);
    }
}
