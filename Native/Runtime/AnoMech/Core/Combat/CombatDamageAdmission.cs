#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public enum CombatDamageCategory { Direct, AutoAttack, Ground, PeriodicApplication, PeriodicTick, Pet }
public enum CombatDamageAdmissionState { Allowed, Denied, Unresolved }
public sealed record CombatDamageAdmissionDecision(CombatDamageAdmissionState State, string Reason,
    string PolicyKey = "unrestricted", object? PermitInstance = null, long PermitRevision = 0)
{
    public static readonly CombatDamageAdmissionDecision Allowed = new(CombatDamageAdmissionState.Allowed, "No encounter damage restriction.");
    public uint DamageDivisor { get; init; } = 1;

    public uint Adjust(uint amount) => DamageDivisor == 1 || amount == 0 ? amount : Math.Max(1u, amount / DamageDivisor);

    public CombatHitResult Adjust(CombatHitResult hit)
    {
        if (DamageDivisor == 1) return hit;
        var (amount, steps) = Adjust(hit.Amount, hit.Steps);
        return hit with { Amount = amount, Steps = steps! };
    }

    internal (uint Amount, IReadOnlyDictionary<string, decimal>? Steps) Adjust(uint amount,
        IReadOnlyDictionary<string, decimal>? original)
    {
        if (DamageDivisor == 1) return (amount, original);
        var steps = original == null ? new Dictionary<string, decimal>() : new Dictionary<string, decimal>(original);
        steps["beforeDutyReduction"] = amount;
        steps["dutyDamageDivisor"] = DamageDivisor;
        return (Adjust(amount), steps);
    }
}
public sealed record CombatDamageAdmissionQuote(CombatActorToken Source, CombatActorToken Target, uint ActionId,
    CombatDamageCategory Category, CombatDamageAdmissionDecision Decision);
public interface ICombatDamageAdmissionTransport
{
    CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source, CombatActorToken target, uint action, CombatDamageCategory category);
    bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote);
    uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote, uint amount, Guid execution);
}
public static class CombatDamageAdmission
{
    public static CombatDamageAdmissionQuote Quote(ICombatResolutionTransport transport, CombatActorToken source,
        CombatActorToken target, uint action, CombatDamageCategory category) => transport is ICombatDamageAdmissionTransport policy
        ? policy.QuoteDamage(source, target, action, category) : new(source, target, action, category, CombatDamageAdmissionDecision.Allowed);
    public static bool Current(ICombatResolutionTransport transport, CombatDamageAdmissionQuote quote) =>
        transport is not ICombatDamageAdmissionTransport policy || policy.DamageQuoteCurrent(quote);
    public static uint Apply(ICombatResolutionTransport transport, CombatDamageAdmissionQuote quote, uint amount, Guid execution)
    {
        if (quote.Decision.State != CombatDamageAdmissionState.Allowed || !Current(transport, quote))
            throw new InvalidOperationException("Damage admission changed before HP application.");
        return transport is ICombatDamageAdmissionTransport policy ? policy.ApplyAdmittedDamage(quote, amount, execution) :
            transport.ApplyDamage(quote.Source, quote.Target, amount, quote.ActionId, execution);
    }
}
public sealed partial class OwnedWorldCombatTransport : ICombatDamageAdmissionTransport
{
    internal bool ResolveSecondaryAreaAtRelease70 { get; init; }
    internal ICombatEncounter90? Encounter90 => JobSync.IsSynchronized() &&
        world.SimEvents.Listener is ICombatEncounter90 encounter && encounter.Sync == JobSync ? encounter : null;
    public Func<SimCharacter, SimCharacter, uint, CombatDamageCategory, CombatDamageAdmissionDecision>? DamageAdmissionPolicy { get; set; }
    public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source, CombatActorToken target, uint action, CombatDamageCategory category)
    {
        var from = Get(source); var to = Get(target);
        return new(source, target, action, category,
            DamageAdmissionPolicy?.Invoke(from.Actor, to.Actor, action, category) ?? CombatDamageAdmissionDecision.Allowed);
    }
    public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)
    {
        try { return QuoteDamage(quote.Source, quote.Target, quote.ActionId, quote.Category).Decision == quote.Decision; }
        catch { return false; }
    }
    public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote, uint amount, Guid execution)
        => ApplyAdmittedDamage(quote, amount, execution, false);

    internal uint ApplyResurrectionBypass(CombatResolutionPlan plan, Guid execution)
    {
        var request = plan.Request;
        if (request.Formula != CombatResolutionFormula.IncomingDamage || request.LethalProtection != CombatLethalProtectionApplicability.Bypass ||
            !ResurrectionImmune(request.Target) || Get(request.Target).Actor.LifeRevision != plan.Target.LifeRevision)
            throw new InvalidOperationException("The reviewed incoming hit lost its original resurrection owner.");
        ValidateResurrection(request.Target, resurrected[request.Target]);
        return ApplyAdmittedDamage(QuoteDamage(request.Source, request.Target, request.ActionId, CombatDamageCategory.Direct),
            plan.Amount, execution, true);
    }

    private uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote, uint amount, Guid execution, bool bypassResurrection)
    {
        if (quote.Decision.State != CombatDamageAdmissionState.Allowed || !DamageQuoteCurrent(quote))
            throw new InvalidOperationException("The admitted damage no longer belongs to the current policy and actor instances.");
        return Get(quote.Target).Actor.ApplyDamageCore(amount, quote.ActionId, null, Get(quote.Source).Actor, execution, bypassResurrection);
    }
}
