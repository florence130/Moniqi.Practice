#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatRoleResistanceRule(uint ActionId, ushort StatusId, string Resource);

public static class CombatRoleResistance
{
    public const string Profile80 = "cn-2026.10.06-owned-role-resistance80-v1";
    public const string Profile90 = "cn-2026.10.06-owned-role-resistance90-v1";
    public const string Profile100 = "cn-2026.10.06-owned-role-resistance100-v1";
    internal static string? ProfileFor(int level) => level switch { 80 => Profile80, 90 => Profile90, 100 => Profile100, _ => null };
    public const double Duration = 6;
    public static CombatRoleResistanceRule? For(string job, int level)
        => ProfileFor(level) == null ? null : job switch
        {
            "PLD" or "WAR" or "DRK" or "GNB" or "MNK" or "DRG" or "NIN" or "SAM" or "RPR" or "VPR" or "BRD" or "MCH" or "DNC"
                => new(7548, 1209, "ARMS_LENGTH"),
            "WHM" or "SCH" or "AST" or "SGE" or "BLM" or "SMN" or "RDM" or "PCT"
                => new(7559, 160, "SURECAST"),
            _ => null,
        };
}

public interface ICombatRoleResistanceTransport
{
    void SynchronizeRoleResistance(CombatActorToken provider, string job, CombatJobConfirmedGrant? grant);
}

public sealed partial class CombatJobModelBridge
{
    private readonly string? roleResistanceProfile;
    public bool RoleResistanceEnabled => roleResistanceProfile != null;

    private void PrepareRoleResistance(CombatJobModelAction action, IReadOnlyList<CombatActorToken> targets, bool healing)
    {
        if (!RoleResistanceEnabled || CombatRoleResistance.For(job, profile.Level) is not { } rule || action.ActionId != rule.ActionId) return;
        if (!healing || targets.Count != 1 || targets[0] != source ||
            metadata(action.ActionId) is not { HasTargetPermissions: true, CanTargetSelf: true, CanTargetHostile: false, Range: 0, CastType: 1 })
            throw new InvalidOperationException("Role resistance requires its original owned single-self input.");
    }

    private void SynchronizeRoleResistance()
    {
        if (RoleResistanceEnabled && transport is ICombatRoleResistanceTransport utility &&
            CombatRoleResistance.For(job, profile.Level) is { } rule)
            utility.SynchronizeRoleResistance(source, job, ConfirmedGrants().SingleOrDefault(g => g.SourceKey == rule.Resource));
    }
}

public sealed partial class OwnedWorldCombatTransport : ICombatRoleResistanceTransport
{
    private sealed record RoleResistanceGrant(string Job, CombatJobConfirmedGrant Grant, SimStatus? Status, long Revision, long LifeRevision, double Expires);
    private readonly Dictionary<CombatActorToken, RoleResistanceGrant> roleResistanceGrants = [];
    private readonly object roleResistanceOwner = new();

    public void SynchronizeRoleResistance(CombatActorToken provider, string job, CombatJobConfirmedGrant? grant)
    {
        if (grant == null) { ClearRoleResistance(provider); return; }
        var rule = CombatRoleResistance.For(job, grant.SourceLevel);
        if (rule == null || !TryRead(provider, out var owner, out _) || owner is not { Alive: true, Hostile: false } ||
            Get(provider).Proxy.ClassJob != CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId ||
            grant.ActionId != rule.ActionId || grant.StatusId != rule.StatusId || grant.SourceKey != rule.Resource || grant.Scope != "self" ||
            grant.Recipients.Count != 1 || grant.Recipients[0] != provider || grant.Stacks != 1 ||
            !double.IsFinite(grant.Remaining) || grant.Remaining <= 0 || grant.Remaining > CombatRoleResistance.Duration + .001 ||
            string.IsNullOrWhiteSpace(grant.Sequence) || grant.Revision <= 0)
            throw new InvalidOperationException("Role resistance requires its exact confirmed self grant and native job.");
        if (roleResistanceGrants.TryGetValue(provider, out var previous) &&
            previous.Grant.Sequence == grant.Sequence && previous.Grant.Revision == grant.Revision)
        {
            if (previous.Job != job || previous.Grant.SourceLevel != grant.SourceLevel)
                throw new InvalidOperationException("Role resistance changed its original provider profile.");
            roleResistanceGrants[provider] = previous with { Grant = grant };
            return;
        }
        var actor = Get(provider).Actor;
        var status = modelStatuses.TryGetValue((provider, provider, rule.Resource), out var tracked) ? tracked.Status : null;
        roleResistanceGrants[provider] = new(job, grant, status, status?.Revision ?? -1, actor.LifeRevision, world.Events.Elapsed + grant.Remaining);
        actor.RegisterKnockbackImmunity(roleResistanceOwner, () => HasOwnedRoleResistance(provider));
    }

    private bool HasOwnedRoleResistance(CombatActorToken provider)
    {
        if (!Ready || !IsFrameworkThread || !roleResistanceGrants.TryGetValue(provider, out var record) ||
            world.Events.Elapsed >= record.Expires ||
            CombatRoleResistance.For(record.Job, record.Grant.SourceLevel) is not { } rule || record.Status is not { } status ||
            !TryRead(provider, out var owner, out _) || owner is not { Alive: true, Hostile: false } ||
            Get(provider).Actor.LifeRevision != record.LifeRevision ||
            Get(provider).Proxy.ClassJob != CombatJobCatalog.Jobs.Single(j => j.Key == record.Job).JobId ||
            !status.IsActive || status.Revision != record.Revision || status.Stacks != 1 ||
            !float.IsFinite(status.RemainingTime) || status.RemainingTime <= 0 || status.RemainingTime > CombatRoleResistance.Duration + .001 ||
            !ReferenceEquals(Get(provider).Actor.FindStatus(rule.StatusId, Get(provider).Actor.GameObjectId), status) ||
            !modelStatuses.TryGetValue((provider, provider, rule.Resource), out var tracked) || !ReferenceEquals(tracked.Status, status) ||
            Get(provider).Proxy is not ICombatStatusReadback reader || reader.ReadCombatStatuses() is not { } native) return false;
        return native.Count(s => s.StatusId == rule.StatusId) == 1 && native.Count(s => s.StatusId == rule.StatusId &&
            s.SourceEntityId == provider.EntityId && s.Param == 1 && float.IsFinite(s.RemainingTime) && s.RemainingTime > 0 &&
            s.RemainingTime <= CombatRoleResistance.Duration + .001) == 1;
    }

    private bool HasOwnedRoleArmsLength(CombatActorToken provider)
        => roleResistanceGrants.TryGetValue(provider, out var grant) && grant.Grant.ActionId == 7548 && HasOwnedRoleResistance(provider);

    private void ClearRoleResistance(CombatActorToken provider)
    {
        roleResistanceGrants.Remove(provider);
        if (bindings.TryGetValue(provider.InstanceId, out var binding) && binding.Token == provider)
            binding.Actor.UnregisterKnockbackImmunity(roleResistanceOwner);
    }
}
