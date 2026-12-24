#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public static class CombatDsrTemperanceRules
{
    internal const string Profile80 = "cn-80-temperance-v1";
    public const string Profile90 = "cn-2026.10.06-dsr90-temperance-world-aura-v1";
    internal const string Profile100 = "fru-100-temperance-v1";
    public const string TimingEvidence = "Simulation: world origin 0, period 3s. Retail refresh phase UNVERIFIED; source application .62s/duration20s and recipient TTL5s retained.";
    public const uint Action = 16536;
    public const ushort ProviderStatus = 1872, RecipientStatus = 1873;
    public const double ProviderDuration = 20, RecipientDuration = 5, Period = 3;
    public const float Radius = 50;
    public static double NextPulse(double now) => (Math.Floor(now / Period) + 1) * Period;
}

public interface ICombatDsrTemperanceTransport
{
    double TemperanceWorldTime { get; }
    bool BeginDsrTemperance(CombatActorToken source, CombatJobConfirmedGrant grant, uint nativeReceipt,
        IReadOnlyList<CombatActorToken> party, Func<bool> ownerCurrent);
    bool DsrTemperanceCovers(CombatActorToken source, string sequence, double untilWorldTime,
        IReadOnlyList<uint> requiredEntities);
    object DsrTemperanceSnapshot(CombatActorToken source);
    void ClearDsrTemperance(CombatActorToken source);
}

public sealed partial class OwnedWorldCombatTransport : ICombatDsrTemperanceTransport
{
    private sealed record TemperanceRecipient(SimStatus Status, long StatusRevision, double Expires);
    private sealed class TemperanceAura(CombatActorToken source, CombatJobConfirmedGrant grant, uint receipt,
        CombatActorToken[] party, double applied, double expires, Func<bool> current, ActionActorSnapshot owner)
    {
        public CombatActorToken Source { get; } = source;
        public string Sequence { get; } = grant.Sequence;
        public long Revision { get; } = grant.Revision;
        public uint Receipt { get; } = receipt;
        public CombatActorToken[] Party { get; } = party;
        public double Applied { get; } = applied;
        public double Expires { get; } = expires;
        public Func<bool> Current { get; } = current;
        public ActionActorSnapshot Owner { get; } = owner;
        public readonly Dictionary<CombatActorToken, ActionActorSnapshot> Lives = [];
        public readonly Dictionary<CombatActorToken, object> LifeCleanupOwners = [];
        public SimStatus? Provider;
        public long ProviderRevision;
        public readonly Dictionary<CombatActorToken, TemperanceRecipient> Recipients = [];
        public readonly HashSet<CombatActorToken> RetiredRecipients = [];
        public bool Retired, RenewalStopped;
        public string Reason = "Original confirmed application; modeled world-anchored aura";
        public double? LastPulse;
    }
    private readonly Dictionary<(CombatActorToken, string), TemperanceAura> dsrTemperanceAuras = [];
    public double TemperanceWorldTime => world.Events.Elapsed;

    private bool TemperanceActor(CombatActorToken token, out CombatActorState? actor)
        => TryRead(token, out actor, out _) && actor is { Alive: true, PartyMember: true, Hostile: false };
    private bool TemperanceOwner(TemperanceAura aura)
        => !aura.Retired && aura.Owner.IsCurrent && aura.Current() && TemperanceActor(aura.Source, out _) && Get(aura.Source).Proxy.ClassJob == 24;
    private bool TemperanceStatus(TemperanceAura aura, CombatActorToken target, SimStatus? status, long revision, ushort id)
    {
        if (status is not { IsActive: true } || status.Revision != revision || status.StatusId != id || status.RemainingTime <= 0 ||
            !TemperanceActor(aura.Source, out _) || !TemperanceActor(target, out _) || !ReferenceEquals(Get(target).Actor.FindStatus(id, Get(aura.Source).Actor.GameObjectId), status) ||
            Get(target).Proxy is not ICombatStatusReadback read || read.ReadCombatStatuses() is not { } rows) return false;
        return rows.Count(r => r.StatusId == id && r.SourceEntityId == aura.Source.EntityId && r.Param == 1 && r.RemainingTime > 0) == 1;
    }
    private bool TemperanceInRange(TemperanceAura aura, CombatActorToken target)
        => TemperanceActor(aura.Source, out var from) && TemperanceActor(target, out var to) &&
            Vector3.Distance(from!.Position, to!.Position) <= CombatDsrTemperanceRules.Radius + from.HitboxRadius + to.HitboxRadius;

    public bool BeginDsrTemperance(CombatActorToken source, CombatJobConfirmedGrant grant, uint nativeReceipt,
        IReadOnlyList<CombatActorToken> party, Func<bool> ownerCurrent)
    {
        bool supported = (grant.Profile, grant.SourceLevel) switch
        {
            (CombatDsrTemperanceRules.Profile80, 80) => UsesLevel80Rules,
            (CombatDsrTemperanceRules.Profile90, 90) => true,
            (CombatDsrTemperanceRules.Profile100, 100) => UsesLevel100Rules,
            _ => false
        };
        if (!Ready || !IsFrameworkThread || !supported ||
            grant.SourceKey != "TEMPERANCE" || grant.ActionId != CombatDsrTemperanceRules.Action || grant.StatusId != CombatDsrTemperanceRules.ProviderStatus ||
            grant.Scope != "self" || grant.Recipients.Count != 1 || grant.Recipients[0] != source ||
            grant.Stacks != 1 || grant.Revision <= 0 || string.IsNullOrEmpty(grant.Sequence) || nativeReceipt == 0 ||
            !double.IsFinite(grant.Remaining) || grant.Remaining is <= 0 or > CombatDsrTemperanceRules.ProviderDuration + .001 ||
            !ownerCurrent() || !TemperanceActor(source, out _) || Get(source).Proxy.ClassJob != 24 ||
            ActionActorSnapshot.Capture(Get(source).Actor) is not { } owner ||
            party.Count is < 1 or > 8 || party.Distinct().Count() != party.Count || !party.Contains(source)) return false;
        var key = (source, grant.Sequence);
        if (dsrTemperanceAuras.TryGetValue(key, out var existing))
            return !existing.Retired && existing.Revision == grant.Revision && existing.Receipt == nativeReceipt && existing.Party.SequenceEqual(party);
        if (dsrTemperanceAuras.Count >= 256 || dsrTemperanceAuras.Values.Any(a => a.Source == source && !a.Retired && a.Expires > TemperanceWorldTime)) return false;
        var expires = TemperanceWorldTime + grant.Remaining;
        var aura = new TemperanceAura(source, grant, nativeReceipt, party.ToArray(), expires - CombatDsrTemperanceRules.ProviderDuration, expires, ownerCurrent, owner);
        dsrTemperanceAuras.Add(key, aura); // Failed/retired grants cannot later be replayed.
        try
        {
            owner.Actor.RegisterLifeCleanup(aura, () => RetireTemperance(aura, "Original source life ended"));
            foreach (var target in aura.Party)
            {
                if (!TemperanceActor(target, out _) || ActionActorSnapshot.Capture(Get(target).Actor) is not { } life)
                { aura.RetiredRecipients.Add(target); continue; }
                aura.Lives.Add(target, life);
                if (target == source) continue;
                var cleanup = new object(); aura.LifeCleanupOwners.Add(target, cleanup);
                life.Actor.RegisterLifeCleanup(cleanup, () =>
                {
                    aura.RetiredRecipients.Add(target);
                    if (aura.Recipients.Remove(target, out var lease) && lease.Status.Revision == lease.StatusRevision) lease.Status.Despawn();
                });
            }
            if (Get(source).Actor.FindStatus(CombatDsrTemperanceRules.ProviderStatus, Get(source).Actor.GameObjectId) != null)
            { RetireTemperance(aura, "An existing provider state is not owned by this original grant"); return false; }
            if (!CanAttachGroundFieldStatus(source, source, CombatDsrTemperanceRules.ProviderStatus, out var reason) ||
                !AddGroundFieldStatus(source, source, CombatDsrTemperanceRules.ProviderStatus, (float)grant.Remaining))
            { RetireTemperance(aura, "Provider native status rejected: " + reason); return false; }
            aura.Provider = Get(source).Actor.FindStatus(CombatDsrTemperanceRules.ProviderStatus, Get(source).Actor.GameObjectId);
            aura.ProviderRevision = aura.Provider?.Revision ?? -1;
            if (!TemperanceStatus(aura, source, aura.Provider, aura.ProviderRevision, CombatDsrTemperanceRules.ProviderStatus))
            { RetireTemperance(aura, "Provider native readback missing"); return false; }
            RefreshTemperanceRecipients(aura, aura.Applied);
            ScheduleTemperancePulse(aura, CombatDsrTemperanceRules.NextPulse(TemperanceWorldTime));
            world.Events.AddUnowned((float)Math.Max(0, expires + CombatDsrTemperanceRules.RecipientDuration - TemperanceWorldTime),
                () => RetireTemperance(aura, "Original owner timer and all five-second recipient tails expired"));
            return !aura.Retired;
        }
        catch (Exception error) { RetireTemperance(aura, "Native aura application uncertain: " + error.Message); return false; }
    }

    private void ScheduleTemperancePulse(TemperanceAura aura, double pulse)
    {
        if (aura.Retired || aura.RenewalStopped || pulse >= aura.Expires) return;
        world.Events.AddUnowned((float)Math.Max(0, pulse - TemperanceWorldTime), () =>
        {
            if (!TemperanceOwner(aura)) { RetireTemperance(aura, "Original source/run/life/input ended"); return; }
            if (TemperanceWorldTime >= aura.Expires) return; // No catch-up refresh after the source actually expired.
            if (!TemperanceStatus(aura, aura.Source, aura.Provider, aura.ProviderRevision, CombatDsrTemperanceRules.ProviderStatus))
            { aura.RenewalStopped = true; aura.Reason = "Actual provider status ended; existing recipient leases keep only their own tails"; return; }
            try
            {
                RefreshTemperanceRecipients(aura, pulse);
                // A delayed frame samples only the due pulse. Never invent historical positions
                // or replay every missed tick; next time still lies on the same world grid.
                ScheduleTemperancePulse(aura, CombatDsrTemperanceRules.NextPulse(TemperanceWorldTime));
            }
            catch (Exception error) { RetireTemperance(aura, "Native refresh uncertain: " + error.Message); }
        });
    }

    private void RefreshTemperanceRecipients(TemperanceAura aura, double pulse)
    {
        var expiry = pulse + CombatDsrTemperanceRules.RecipientDuration;
        if (expiry <= TemperanceWorldTime) return;
        aura.LastPulse = pulse;
        foreach (var target in aura.Party)
        {
            if (aura.RetiredRecipients.Contains(target)) continue;
            if (!aura.Lives.TryGetValue(target, out var life) || !life.IsCurrent || !TemperanceActor(target, out _))
            { aura.RetiredRecipients.Add(target); aura.Recipients.Remove(target); continue; }
            if (!TemperanceInRange(aura, target)) continue; // Leaving does not erase the observed five-second tail.
            var existing = Get(target).Actor.FindStatus(CombatDsrTemperanceRules.RecipientStatus, Get(aura.Source).Actor.GameObjectId);
            if (existing != null && (!aura.Recipients.TryGetValue(target, out var previous) ||
                !ReferenceEquals(existing, previous.Status) || existing.Revision != previous.StatusRevision))
            {
                aura.RetiredRecipients.Add(target);
                aura.Reason = "Recipient status was externally replaced or revised: " + target.EntityId;
                continue;
            }
            if (!CanAttachGroundFieldStatus(aura.Source, target, CombatDsrTemperanceRules.RecipientStatus, out var reason) ||
                !AddGroundFieldStatus(aura.Source, target, CombatDsrTemperanceRules.RecipientStatus, (float)(expiry - TemperanceWorldTime)))
            { aura.Reason = "Recipient native status rejected: " + target.EntityId + ": " + reason; continue; }
            var status = Get(target).Actor.FindStatus(CombatDsrTemperanceRules.RecipientStatus, Get(aura.Source).Actor.GameObjectId);
            var revision = status?.Revision ?? -1;
            if (!TemperanceStatus(aura, target, status, revision, CombatDsrTemperanceRules.RecipientStatus))
                throw new InvalidOperationException("Recipient status did not survive native readback");
            aura.Recipients[target] = new(status!, revision, expiry);
        }
    }

    private void RetireTemperance(TemperanceAura aura, string reason)
    {
        if (aura.Retired) return;
        aura.Retired = true; aura.Reason = reason;
        aura.Owner.Actor.UnregisterLifeCleanup(aura);
        foreach (var (target, cleanup) in aura.LifeCleanupOwners)
            aura.Lives[target].Actor.UnregisterLifeCleanup(cleanup);
        try
        {
            if (TryRead(aura.Source, out _, out _))
            {
                if (aura.Provider != null && aura.Provider.Revision == aura.ProviderRevision &&
                    ReferenceEquals(Get(aura.Source).Actor.FindStatus(CombatDsrTemperanceRules.ProviderStatus, Get(aura.Source).Actor.GameObjectId), aura.Provider))
                    RemoveGroundFieldStatus(aura.Source, aura.Source, CombatDsrTemperanceRules.ProviderStatus);
                foreach (var (target, lease) in aura.Recipients)
                    if (lease.Status.Revision == lease.StatusRevision && TryRead(target, out _, out _) &&
                        ReferenceEquals(Get(target).Actor.FindStatus(CombatDsrTemperanceRules.RecipientStatus, Get(aura.Source).Actor.GameObjectId), lease.Status))
                        RemoveGroundFieldStatus(aura.Source, target, CombatDsrTemperanceRules.RecipientStatus);
            }
        }
        finally
        {
            // A retired source token cannot address native packets; logical ownership still ends.
            if (aura.Provider is { } provider && provider.Revision == aura.ProviderRevision) provider.Despawn();
            foreach (var lease in aura.Recipients.Values)
                if (lease.Status.Revision == lease.StatusRevision) lease.Status.Despawn();
        }
    }
    public void ClearDsrTemperance(CombatActorToken source)
    { foreach (var aura in dsrTemperanceAuras.Values.Where(a => a.Source == source)) RetireTemperance(aura, "Source model retired"); }

    public bool DsrTemperanceCovers(CombatActorToken source, string sequence, double untilWorldTime, IReadOnlyList<uint> requiredEntities)
    {
        if (!double.IsFinite(untilWorldTime) || untilWorldTime < TemperanceWorldTime || requiredEntities.Count != 8 ||
            requiredEntities.Distinct().Count() != 8 || !dsrTemperanceAuras.TryGetValue((source, sequence), out var aura) ||
            !TemperanceOwner(aura) || aura.RenewalStopped || aura.Expires <= untilWorldTime ||
            !TemperanceStatus(aura, source, aura.Provider, aura.ProviderRevision, CombatDsrTemperanceRules.ProviderStatus) ||
            !aura.Party.Select(t => t.EntityId).Order().SequenceEqual(requiredEntities.Order())) return false;
        return aura.Party.All(target => !aura.RetiredRecipients.Contains(target) && aura.Lives.TryGetValue(target, out var life) && life.IsCurrent && TemperanceInRange(aura, target) &&
            aura.Recipients.TryGetValue(target, out var lease) && lease.Expires > TemperanceWorldTime &&
            TemperanceStatus(aura, target, lease.Status, lease.StatusRevision, CombatDsrTemperanceRules.RecipientStatus));
    }

    public object DsrTemperanceSnapshot(CombatActorToken source) => new
    {
        Profile = CombatDsrTemperanceRules.Profile90, Timing = CombatDsrTemperanceRules.TimingEvidence,
        WorldOrigin = 0, Period = CombatDsrTemperanceRules.Period,
        Auras = dsrTemperanceAuras.Values.Where(a => a.Source == source).Select(a => new
        {
            a.Sequence, a.Revision, a.Receipt, a.Applied, a.Expires, a.LastPulse, a.Retired, a.RenewalStopped, a.Reason, a.ProviderRevision,
            Recipients = a.Recipients.Select(p => new { p.Key.EntityId, p.Value.Expires, p.Value.StatusRevision,
                Current = !a.Retired && TemperanceStatus(a, p.Key, p.Value.Status, p.Value.StatusRevision, CombatDsrTemperanceRules.RecipientStatus) }).ToArray(),
        }).ToArray(),
    };
}
