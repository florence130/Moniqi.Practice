using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

// A status tick refers to the action that applied the status. It has its own HP execution,
// without replaying the cast effect or borrowing another hit's shield settlement.
internal sealed class ConfirmedStatusDamage(DamageEventContext context, uint action, Guid application,
    uint sequence, byte targetIndex, ActionActorSnapshot source, ActionActorSnapshot recipient, long revision)
{
    private int lastTick = -1;

    // Only an explicit handoff between consecutive blocks may keep an existing
    // application. Its original release, source, recipient and ordinal survive.
    internal bool ContinueInto(SimWorld world, SimStatus status)
    {
        var next = world.DamageContext;
        if (next.RunEpoch != context.RunEpoch || next.Generation != context.Generation + 1 ||
            status.DamageOrigin != this || !status.IsActive || status.Revision != revision ||
            !source.IsCurrent || !recipient.IsCurrent || !world.Map.IsInInstance ||
            !world.Children.Contains(source.Actor) || !world.Party.AllMembers().Contains(recipient.Actor) ||
            !ReferenceEquals(recipient.Actor.FindStatus(status.StatusId, source.Actor.GameObjectId), status)) return false;
        context = next;
        return true;
    }

    internal void ApplyTick(SimWorld world, SimStatus status, int ordinal, uint amount, DamageKind kind, string cause)
    {
        if (ordinal <= lastTick || status.DamageOrigin != this || !status.IsActive || status.Revision != revision ||
            world.DamageContext != context || !world.Map.IsInInstance || !source.IsCurrent || !recipient.IsCurrent ||
            recipient.Actor.PracticeProtected || recipient.Actor.ResurrectionActionLocked) return;
        lastTick = ordinal;
        if (amount == 0) return;
        var damage = new ConfirmedEnemyDamage(world, source.Actor, recipient.Actor, amount, kind);
        var execution = Guid.NewGuid();
        var proxy = recipient.Proxy;
        uint before = proxy.Health, maximum = proxy.MaxHealth, after;
        try
        {
            if (world.PrepareEnemyDamageAbsorption == null)
            {
                world.ReportUnconfirmedHit(action, recipient.Actor, "Status tick lost its encounter transport");
                return;
            }
            if (!damage.TryPrepare(action) || !damage.TryCommit(execution, action)) return;
            var applied = damage.ApplyHealth(before, action, execution, source.Actor, out var effective, cause);
            if (applied != Math.Min(before, effective) || proxy.Health != before - applied || proxy.MaxHealth != maximum)
                throw new InvalidOperationException("Status damage could not confirm the recipient's health change.");
            after = proxy.Health;
            damage.ConfirmDeathProtection(sequence, execution);
            damage.Confirm(execution);
        }
        catch (InvalidOperationException error)
        {
            damage.Uncertain(execution);
            world.ReportUnconfirmedHit(action, recipient.Actor, error.Message);
            return;
        }
        if (damage.Immune) return;
        var hit = new EnemyDamageConfirmation(execution, action, sequence, targetIndex, context, world.Events.Elapsed,
            new(source.Actor, source.EntityId, source.GameObjectId), source.Proxy, source.LifeRevision,
            new(recipient.Actor, recipient.EntityId, recipient.GameObjectId), proxy, recipient.Actor.LifeRevision,
            before, after, maximum, damage.HealthDamage, false, kind, PeriodicApplication: application,
            ShieldAbsorbed: damage.ConfirmedShieldAbsorbed);
        if (hit.IsCurrent(world)) world.ConfirmEnemyDamage([hit]);
    }
}
