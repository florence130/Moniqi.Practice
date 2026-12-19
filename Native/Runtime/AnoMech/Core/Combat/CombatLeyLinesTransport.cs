#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public interface ICombatLeyLinesTransport
{
    bool PrepareLeyLines(CombatActorToken source, string instance, Vector3 position, ushort nativeSequence, bool local,
        Vector3? queuedGround = null);
    bool ValidLeyLinesGround(CombatActorToken source, uint action, Vector3 position, ushort nativeSequence, bool local,
        Vector3? queuedGround = null);
    bool MoveLeyLines(CombatActorToken source, string instance, Vector3 position);
    bool LeyLinesGeometry(CombatActorToken source, string instance, out bool inside);
    bool ApplyLeyLines(CombatActorToken source, string instance, CombatJobConfirmedGrant grant, uint receipt);
    void RetireLeyLines(CombatActorToken source, string instance);
    object LeyLinesSnapshot(CombatActorToken source, string instance);
}

public sealed partial class OwnedWorldCombatTransport : ICombatLeyLinesTransport
{
    private sealed class LeyLinesField(CombatActorToken source, string instance, Vector3 position,
        ActionActorSnapshot owner, DamageEventContext context)
    {
        internal readonly CombatActorToken Source = source;
        internal readonly string Instance = instance;
        internal Vector3 Position = position;
        internal readonly ActionActorSnapshot Owner = owner;
        internal readonly DamageEventContext Context = context;
        internal SimStatus? Provider, Haste;
        internal long ProviderRevision, HasteRevision, GrantRevision;
        internal string? Origin;
        internal uint Receipt;
        internal double Expires, NextPulse;
        internal bool Retired;
    }
    private readonly Dictionary<(CombatActorToken, string), LeyLinesField> leyLines = [];

    private bool LeyOwner(LeyLinesField field) => !field.Retired && field.Owner.IsCurrent &&
        field.Context == world.DamageContext && TryRead(field.Source, out var actor, out _) &&
        actor is { Alive: true, Hostile: false, PartyMember: true } && Get(field.Source).Proxy.ClassJob == 25;

    public bool ValidLeyLinesGround(CombatActorToken source, uint action, Vector3 position, ushort nativeSequence, bool local,
        Vector3? queuedGround = null)
    {
        if (!Ready || !IsFrameworkThread || action is not (CombatDsrLeyLinesRules.Action or CombatDsrLeyLinesRules.Retrace) ||
            !TryRead(source, out var actor, out _) || actor is not { Alive: true, Hostile: false, PartyMember: true } || actor.LocalPlayer != local ||
            Get(source).Proxy.ClassJob != 25 || !CombatDsrLeyLinesRules.Inside(position, position) ||
            (queuedGround.HasValue ? queuedGround != position : !CombatPlannedNativeInput.GroundInRange(actor.Position, position, .01f)) ||
            Natives.Data.Action(action) is not { TargetArea: true, CastSeconds: 0 }) return false;
        // Only the local hook can verify a native sequence. A peer's queue is held by the host.
        return local ? nativeSequence != 0 && Natives.PlayerInput is IPlayerGroundActionReadback read &&
            read.TryGetGroundAction(nativeSequence, action, out var accepted) && accepted == position : nativeSequence == 0;
    }

    public bool MoveLeyLines(CombatActorToken source, string instance, Vector3 position)
    {
        if (!leyLines.TryGetValue((source, instance), out var field) || field.Receipt == 0 || !LeyLinesGeometry(source, instance, out _)) return false;
        field.Position = position;
        return true;
    }

    public bool PrepareLeyLines(CombatActorToken source, string instance, Vector3 position, ushort nativeSequence, bool local,
        Vector3? queuedGround = null)
    {
        if (!ValidLeyLinesGround(source, CombatDsrLeyLinesRules.Action, position, nativeSequence, local, queuedGround) ||
            string.IsNullOrWhiteSpace(instance) || instance.Length > 64 || leyLines.ContainsKey((source, instance)) || leyLines.Count >= 256 ||
            leyLines.Values.Any(f => f.Source == source && !f.Retired && f.Receipt != 0 && f.Expires > world.Events.Elapsed) ||
            ActionActorSnapshot.Capture(Get(source).Actor) is not { } owner) return false;
        var field = new LeyLinesField(source, instance, position, owner, world.DamageContext);
        leyLines.Add((source, instance), field);
        owner.Actor.RegisterLifeCleanup(field, () => RetireLeyLines(source, instance));
        return true;
    }

    private bool OwnedLeyStatus(LeyLinesField field, SimStatus? status, long revision, ushort id) =>
        status is { IsActive: true, RemainingTime: > 0 } && status.Revision == revision && status.StatusId == id &&
        ReferenceEquals(field.Owner.Actor.FindStatus(id, field.Owner.Actor.GameObjectId), status) &&
        field.Owner.Proxy is ICombatStatusReadback read && read.ReadCombatStatuses() is { } rows &&
        rows.Count(s => s.StatusId == id) == 1 &&
        rows.Count(s => s.StatusId == id && s.SourceEntityId == field.Source.EntityId && s.Param == 1 && s.RemainingTime > 0) == 1;

    public bool LeyLinesGeometry(CombatActorToken source, string instance, out bool inside)
    {
        inside = false;
        if (!leyLines.TryGetValue((source, instance), out var field)) return false;
        if (!LeyOwner(field) || field.Receipt != 0 && (world.Events.Elapsed >= field.Expires ||
            !OwnedLeyStatus(field, field.Provider, field.ProviderRevision, CombatDsrLeyLinesRules.FieldStatus)))
        { RetireLeyLines(source, instance); return false; }
        inside = CombatDsrLeyLinesRules.Inside(Get(source).Proxy.Position, field.Position);
        if (field.Receipt == 0) return true;
        if (!RefreshLeyHaste(field, inside)) { RetireLeyLines(source, instance); inside = false; return false; }
        return true;
    }

    public bool ApplyLeyLines(CombatActorToken source, string instance, CombatJobConfirmedGrant grant, uint receipt)
    {
        if (!leyLines.TryGetValue((source, instance), out var field) || !LeyOwner(field) || receipt == 0 ||
            !CombatDsrLeyLinesRules.Matches(grant.Profile, grant.SourceLevel) || grant.ActionId != CombatDsrLeyLinesRules.Action ||
            grant.SourceKey != "LEY_LINES" || grant.StatusId != CombatDsrLeyLinesRules.FieldStatus || grant.Scope != "self" ||
            grant.Stacks != 1 || grant.Revision <= 0 || string.IsNullOrEmpty(grant.Sequence) ||
            grant.Recipients.Count != 1 || grant.Recipients[0] != source || !double.IsFinite(grant.Remaining) ||
            grant.Remaining is <= 0 or > CombatDsrLeyLinesRules.Duration + .001) return false;
        if (field.Receipt != 0) return field.Receipt == receipt && field.Origin == grant.Sequence && field.GrantRevision == grant.Revision && LeyLinesGeometry(source, instance, out _);
        if (field.Owner.Actor.ActiveStatuses.Any(s => s.IsActive && s.StatusId is CombatDsrLeyLinesRules.FieldStatus or CombatDsrLeyLinesRules.HasteStatus)) return false;
        if (field.Owner.Proxy is not ICombatStatusReadback read || read.ReadCombatStatuses() is not { } rows ||
            rows.Any(s => s.StatusId is CombatDsrLeyLinesRules.FieldStatus or CombatDsrLeyLinesRules.HasteStatus)) return false;
        field.Receipt = receipt; field.Origin = grant.Sequence; field.GrantRevision = grant.Revision;
        field.Expires = world.Events.Elapsed + grant.Remaining;
        try
        {
            if (!AddGroundFieldStatus(source, source, CombatDsrLeyLinesRules.FieldStatus, (float)grant.Remaining)) throw new InvalidOperationException("Ley Lines provider readback failed.");
            field.Provider = field.Owner.Actor.FindStatus(CombatDsrLeyLinesRules.FieldStatus, field.Owner.Actor.GameObjectId);
            field.ProviderRevision = field.Provider?.Revision ?? -1;
            if (!LeyLinesGeometry(source, instance, out _)) throw new InvalidOperationException("Ley Lines native state did not confirm.");
            world.Events.AddUnowned((float)grant.Remaining, () => RetireLeyLines(source, instance));
            return true;
        }
        catch { RetireLeyLines(source, instance); throw; }
    }

    private bool RefreshLeyHaste(LeyLinesField field, bool inside)
    {
        var existing = field.Owner.Actor.FindStatus(CombatDsrLeyLinesRules.HasteStatus, field.Owner.Actor.GameObjectId);
        if (existing != null && (!ReferenceEquals(existing, field.Haste) || existing.Revision != field.HasteRevision)) return false;
        if (field.Haste != null && !OwnedLeyStatus(field, field.Haste, field.HasteRevision, CombatDsrLeyLinesRules.HasteStatus))
        {
            if (existing != null || field.Haste.IsActive || field.Haste.LastLossReason != StatusLossReason.Expired ||
                field.Haste.Revision != field.HasteRevision + 1) return false;
            field.Haste = null;
        }
        if (!inside)
        {
            RemoveOwnedLeyStatus(field, field.Haste, field.HasteRevision, CombatDsrLeyLinesRules.HasteStatus);
            field.Haste = null; return true;
        }
        if (field.Haste != null && world.Events.Elapsed < field.NextPulse) return true;
        if (field.Haste == null && (field.Owner.Proxy is not ICombatStatusReadback read || read.ReadCombatStatuses() is not { } rows ||
            rows.Any(s => s.StatusId == CombatDsrLeyLinesRules.HasteStatus))) return false;
        var duration = (float)Math.Min(CombatDsrLeyLinesRules.HasteDuration, field.Expires - world.Events.Elapsed);
        if (duration <= 0 || !AddGroundFieldStatus(field.Source, field.Source, CombatDsrLeyLinesRules.HasteStatus, duration)) return false;
        field.Haste = field.Owner.Actor.FindStatus(CombatDsrLeyLinesRules.HasteStatus, field.Owner.Actor.GameObjectId);
        field.HasteRevision = field.Haste?.Revision ?? -1;
        field.NextPulse = (Math.Floor(world.Events.Elapsed / CombatDsrLeyLinesRules.RefreshPeriod) + 1) * CombatDsrLeyLinesRules.RefreshPeriod;
        return OwnedLeyStatus(field, field.Haste, field.HasteRevision, CombatDsrLeyLinesRules.HasteStatus);
    }

    private void RemoveOwnedLeyStatus(LeyLinesField field, SimStatus? status, long revision, ushort id)
    {
        if (status == null || status.Revision != revision || !ReferenceEquals(field.Owner.Actor.FindStatus(id, field.Owner.Actor.GameObjectId), status)) return;
        if (TryRead(field.Source, out _, out _)) RemoveGroundFieldStatus(field.Source, field.Source, id);
        else status.Despawn();
    }
    public void RetireLeyLines(CombatActorToken source, string instance)
    {
        if (!leyLines.TryGetValue((source, instance), out var field) || field.Retired) return;
        field.Retired = true; field.Owner.Actor.UnregisterLifeCleanup(field);
        RemoveOwnedLeyStatus(field, field.Haste, field.HasteRevision, CombatDsrLeyLinesRules.HasteStatus);
        RemoveOwnedLeyStatus(field, field.Provider, field.ProviderRevision, CombatDsrLeyLinesRules.FieldStatus);
    }
    public object LeyLinesSnapshot(CombatActorToken source, string instance) => leyLines.TryGetValue((source, instance), out var f)
        ? new { f.Instance, f.Position, f.Origin, f.Receipt, f.GrantRevision, f.Expires, f.Retired, f.ProviderRevision, f.HasteRevision,
            FieldActive = !f.Retired && OwnedLeyStatus(f, f.Provider, f.ProviderRevision, CombatDsrLeyLinesRules.FieldStatus),
            HasteActive = !f.Retired && OwnedLeyStatus(f, f.Haste, f.HasteRevision, CombatDsrLeyLinesRules.HasteStatus) }
        : new { Retired = true };
}
