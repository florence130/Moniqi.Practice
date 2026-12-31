using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.EnemyActions;

internal sealed record EnemyDamageAbsorption(uint HealthDamage, Func<bool> IsCurrent,
    Func<Guid, bool> Commit, Action<Guid> Confirm, Action<Guid> Uncertain, uint? ShieldAbsorbed = null);

internal sealed class ConfirmedEnemyDamage
{
    private readonly SimWorld world;
    private readonly ActionActorSnapshot source, target;
    private readonly DamageEventContext context;
    private readonly uint amount;
    private readonly bool hasSnapshotHpFloor, resolveProtectionAtImpact;
    internal bool Immune { get; private set; }
    private readonly OwnedWorldCombatTransport? protection;
    private CombatDeathDamageQuote? deathQuote;
    private EnemyDamageAbsorption? absorption;
    internal bool Released { get; private set; }
    internal bool ImpactDue { get; set; }
    internal bool Applied { get; set; }
    internal uint HealthDamage => absorption?.HealthDamage ?? amount;
    internal uint? ConfirmedShieldAbsorbed { get; private set; }
    internal uint BeforePartyDefense { get; }
    internal uint? BeforeMitigation { get; init; }
    internal bool PiercesShields { get; init; }
    internal DamageKind Kind { get; }
    internal SimCharacter Target => target.Actor;

    internal ConfirmedEnemyDamage(SimWorld world, SimCharacter source, SimCharacter target, uint amount, DamageKind kind, bool resolveProtectionAtImpact = false, uint beforePartyDefense = 0, bool admitTankProtection = true)
    {
        this.world = world;
        this.source = ActionActorSnapshot.Capture(source) ?? throw new InvalidOperationException("Incoming source is unavailable.");
        this.target = ActionActorSnapshot.Capture(target) ?? throw new InvalidOperationException("Incoming recipient is unavailable.");
        context = world.DamageContext;
        this.amount = amount;
        BeforePartyDefense = beforePartyDefense;
        hasSnapshotHpFloor = admitTankProtection && this.target.Statuses.Any(IncomingDamage.GivesHpFloor);
        this.resolveProtectionAtImpact = resolveProtectionAtImpact;
        Immune = target.ResurrectionActionLocked || target.PracticeProtected ||
            admitTankProtection && RoomProtection(target)?.Mode == "immune";
        if (admitTankProtection && world.PrepareEnemyDamageAbsorption?.Target is OwnedWorldCombatTransport owned && owned.HasDeathProtection(target))
        {
            protection = owned;
            Immune |= IncomingDamage.HasSelfImmunity(target);
        }
        if (resolveProtectionAtImpact)
            protection = world.PrepareEnemyDamageAbsorption?.Target as OwnedWorldCombatTransport
                ?? throw new InvalidOperationException("Incoming death protection lost its encounter transport.");
        Kind = kind;
    }

    private static CombatDeathProtectionRule? RoomProtection(SimCharacter recipient)
    {
        foreach (var status in recipient.ActiveStatuses)
            if (status.ProtectionLease != null && status.RoomProviderLife == recipient.LifeRevision &&
                status.SourceObject.Id == recipient.GameObjectId.Id &&
                CombatDeathProtectionRule.ByStatus.TryGetValue(status.StatusId, out var rule)) return rule;
        return null;
    }

    // Multi-hit abilities can snapshot several packets before the first one changes HP.
    // Preserve the admitted floor against the HP actually present at each impact.
    internal uint DamageAtImpact(uint currentHp) => hasSnapshotHpFloor && HealthDamage >= currentHp
        ? (currentHp > 0 ? currentHp - 1 : 0) : HealthDamage;

    internal uint ApplyHealth(uint currentHp, uint action, Guid execution, SimCharacter? damageSource, out uint effective, string? explanation = null)
    {
        // An immune snapshot has already prevented the entire hit before shield consumption.
        if (Immune || target.Actor.ResurrectionActionLocked || target.Actor.PracticeProtected)
        { Immune = true; effective = 0; return 0; }
        effective = DamageAtImpact(currentHp);
        if (protection != null && !target.Actor.PracticeProtected)
        {
            if ((resolveProtectionAtImpact && !source.IsCurrent) || !protection.TryBind(source.Actor, out var attacker) ||
                !protection.TryBind(target.Actor, out var recipient))
                throw new InvalidOperationException("Impact lost its original source or recipient.");
            if (!protection.TryPrepareDeathDamage(recipient!, HealthDamage, CombatLethalProtectionApplicability.Eligible,
                    out deathQuote, out var reason)) throw new InvalidOperationException(reason);
            effective = deathQuote?.AppliedDamage ?? HealthDamage;
            if (deathQuote != null)
            {
                Immune = deathQuote.Immune;
                return protection.ApplyDeathDamage(attacker!, action, execution, deathQuote);
            }
            // Only a remote lease lacks a local job to quote the protection
            // active at impact. Snapshot-only hits retain their existing rule.
            if (resolveProtectionAtImpact && RoomProtection(target.Actor) is { } remote)
            {
                if (remote.Mode == "immune") { Immune = true; effective = 0; return 0; }
                if (remote.Mode is "floor" or "living-dead" && effective >= currentHp)
                    effective = currentHp > 0 ? currentHp - 1 : 0;
            }
        }
        if (currentHp != 0 && effective >= currentHp && world.Numbers?.ConsumeLethalProtection(target.Actor) == true)
            effective = currentHp - 1;
        return target.Actor.ApplyDamage(effective, action, explanation ?? $"受到 {effective} 点伤害", damageSource, execution);
    }

    internal void ConfirmDeathProtection(uint sequence, Guid execution)
    {
        if (deathQuote != null) protection!.ConfirmDeathDamage(deathQuote, sequence, execution);
    }

    internal bool TryPrepare(uint action)
    {
        try
        {
            if (Prepare()) return true;
            world.ReportUnconfirmedHit(action, Target, "Original recipient or shield layers unavailable");
        }
        catch (InvalidOperationException error) { world.ReportUnconfirmedHit(action, Target, error.Message); }
        return false;
    }

    internal bool TryCommit(Guid execution, uint action)
    {
        try
        {
            if (Commit(execution)) return true;
            world.ReportUnconfirmedHit(action, Target, "Shield release no longer confirmed");
        }
        catch (InvalidOperationException error) { world.ReportUnconfirmedHit(action, Target, error.Message); }
        if (commitAttempted) Uncertain(execution);
        return false;
    }

    internal bool Prepare()
    {
        if (Released || !source.IsCurrent || !TargetCurrent) return false;
        if (Immune || PiercesShields)
        {
            absorption = new(Immune ? 0 : amount, () => true, _ => true, _ => { }, _ => { }, ShieldAbsorbed: 0);
            return true;
        }
        absorption = world.PrepareEnemyDamageAbsorption?.Invoke(target.Actor, amount);
        if (world.PrepareEnemyDamageAbsorption != null) return absorption?.IsCurrent() == true;
        bool Unshielded() => target.Proxy is ICombatShieldReadback read && read.ReadCombatShieldPercent() == 0
            && !target.Actor.ActiveStatuses.Any(s => Mitigation.ByStatusId.TryGetValue(s.StatusId, out var rule) && rule.IsShield);
        if (!Unshielded()) return false;
        absorption = new(amount, Unshielded, _ => Unshielded(), _ => { }, _ => { });
        return true;
    }

    private bool commitAttempted;
    internal bool Commit(Guid execution)
    {
        if (commitAttempted || absorption == null || !source.IsCurrent || !TargetCurrent || !absorption.IsCurrent()) return false;
        commitAttempted = true;
        Released = absorption.Commit(execution);
        return Released;
    }

    internal bool TargetCurrent => target.IsCurrent && world.DamageContext == context && world.Map.IsInInstance
        && (world.Children.Contains(target.Actor) || world.Party.AllMembers().Contains(target.Actor));
    internal void Confirm(Guid execution)
    {
        absorption?.Confirm(execution);
        if (Released && !Immune) ConfirmedShieldAbsorbed = absorption?.ShieldAbsorbed;
    }
    internal void Uncertain(Guid execution)
    {
        if (deathQuote != null) protection!.MarkDeathDamageUncertain(deathQuote, "Incoming HP settlement could not be confirmed.");
        try { absorption?.Uncertain(execution); }
        catch (InvalidOperationException error)
        {
            DiagnosticLog.Warn("[EnemyAction] Unable to retire unconfirmed shield consumption: " + error.Message);
        }
    }
}
