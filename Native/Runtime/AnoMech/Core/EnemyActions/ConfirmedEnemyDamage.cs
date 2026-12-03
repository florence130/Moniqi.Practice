using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.EnemyActions;

internal sealed record EnemyDamageAbsorption(uint HealthDamage, Func<bool> IsCurrent,
    Func<Guid, bool> Commit, Action<Guid> Confirm, Action<Guid> Uncertain);

internal sealed class ConfirmedEnemyDamage
{
    private readonly SimWorld world;
    private readonly ActionActorSnapshot source, target;
    private readonly DamageEventContext context;
    private readonly uint amount;
    private readonly bool hasSnapshotHpFloor;
    private readonly OwnedWorldCombatTransport? protection;
    private CombatDeathDamageQuote? deathQuote;
    private EnemyDamageAbsorption? absorption;
    internal bool Released { get; private set; }
    internal bool ImpactDue { get; set; }
    internal bool Applied { get; set; }
    internal uint HealthDamage => absorption?.HealthDamage ?? amount;
    internal uint BeforePartyDefense { get; }
    internal DamageKind Kind { get; }
    internal SimCharacter Target => target.Actor;

    internal ConfirmedEnemyDamage(SimWorld world, SimCharacter source, SimCharacter target, uint amount, DamageKind kind, bool resolveProtectionAtImpact = false, uint beforePartyDefense = 0)
    {
        this.world = world;
        this.source = ActionActorSnapshot.Capture(source) ?? throw new InvalidOperationException("Incoming source is unavailable.");
        this.target = ActionActorSnapshot.Capture(target) ?? throw new InvalidOperationException("Incoming recipient is unavailable.");
        context = world.DamageContext;
        this.amount = amount;
        BeforePartyDefense = beforePartyDefense;
        hasSnapshotHpFloor = target.ActiveStatusSnapshot.Any(s => IncomingDamage.GivesHpFloor(s.StatusId));
        if (resolveProtectionAtImpact)
            protection = world.PrepareEnemyDamageAbsorption?.Target as OwnedWorldCombatTransport
                ?? throw new InvalidOperationException("Incoming death protection lost its encounter transport.");
        Kind = kind;
    }

    // Multi-hit abilities can snapshot several packets before the first one changes HP.
    // Preserve the admitted floor against the HP actually present at each impact.
    internal uint DamageAtImpact(uint currentHp) => hasSnapshotHpFloor && HealthDamage >= currentHp
        ? (currentHp > 0 ? currentHp - 1 : 0) : HealthDamage;

    internal uint ApplyHealth(uint currentHp, uint action, Guid execution, SimCharacter? damageSource, out uint effective)
    {
        effective = DamageAtImpact(currentHp);
        if (protection != null && !target.Actor.PracticeProtected)
        {
            if (!source.IsCurrent || !protection.TryBind(source.Actor, out var attacker) ||
                !protection.TryBind(target.Actor, out var recipient))
                throw new InvalidOperationException("Impact lost its original source or recipient.");
            if (!protection.TryPrepareDeathDamage(recipient!, HealthDamage, CombatLethalProtectionApplicability.Eligible,
                    out deathQuote, out var reason)) throw new InvalidOperationException(reason);
            effective = deathQuote?.AppliedDamage ?? HealthDamage;
            if (deathQuote != null) return protection.ApplyDeathDamage(attacker!, action, execution, deathQuote);
        }
        return target.Actor.ApplyDamage(effective, action, "took " + effective + " damage", damageSource, execution);
    }

    internal void ConfirmDeathProtection(uint sequence, Guid execution)
    {
        if (deathQuote != null) protection!.ConfirmDeathDamage(deathQuote, sequence, execution);
    }

    internal bool Prepare()
    {
        if (Released || !source.IsCurrent || !TargetCurrent) return false;
        absorption = world.PrepareEnemyDamageAbsorption?.Invoke(target.Actor, amount);
        if (world.PrepareEnemyDamageAbsorption != null) return absorption?.IsCurrent() == true;
        bool Unshielded() => target.Proxy is ICombatShieldReadback read && read.ReadCombatShieldPercent() == 0
            && !target.Actor.ActiveStatuses.Any(s => Mitigation.ByStatusId.TryGetValue(s.StatusId, out var rule) && rule.IsShield);
        if (!Unshielded()) return false;
        absorption = new(amount, Unshielded, _ => Unshielded(), _ => { }, _ => { });
        return true;
    }

    internal bool Commit(Guid execution)
    {
        if (Released || absorption == null || !source.IsCurrent || !TargetCurrent || !absorption.IsCurrent()) return false;
        Released = absorption.Commit(execution);
        return Released;
    }

    internal bool TargetCurrent => target.IsCurrent && world.DamageContext == context && world.Map.IsInInstance
        && (world.Children.Contains(target.Actor) || world.Party.AllMembers().Contains(target.Actor));
    internal void Confirm(Guid execution) => absorption?.Confirm(execution);
    internal void Uncertain(Guid execution)
    {
        if (deathQuote != null) protection!.MarkDeathDamageUncertain(deathQuote, "Incoming HP settlement could not be confirmed.");
        absorption?.Uncertain(execution);
    }
}
