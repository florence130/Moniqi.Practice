#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public interface ICombatGroundFieldTransport : ICombatHealingPayloadTransport
{
    bool AddGroundFieldStatus(CombatActorToken source, CombatActorToken target, ushort status, float duration);
    void RemoveGroundFieldStatus(CombatActorToken source, CombatActorToken target, ushort status);
    bool CanAttachGroundFieldStatus(CombatActorToken source, CombatActorToken target, ushort status, out string reason);
}

public sealed partial class OwnedWorldCombatTransport : ICombatGroundFieldTransport
{
    internal ActionActorSnapshot? CapturePartyLife(CombatActorToken token) =>
        TryRead(token, out var actor, out _) && actor is { Alive: true, PartyMember: true, Hostile: false }
            ? ActionActorSnapshot.Capture(Get(token).Actor) : null;

    public bool AddGroundFieldStatus(CombatActorToken source, CombatActorToken target, ushort status, float duration)
    {
        if (!CanAttachGroundFieldStatus(source, target, status, out _) || !AddPeriodicStatus(source, target, status, duration))
            return false;
        CommitGroundFieldStatuses(source, target, status, true);
        return true;
    }

    public void RemoveGroundFieldStatus(CombatActorToken source, CombatActorToken target, ushort status)
    {
        var active = PeriodicStatusState(source, target, status) == CombatPeriodicStatusState.Active;
        RemovePeriodicStatus(source, target, status);
        if (active && Ready && TryRead(source, out _, out _) && TryRead(target, out _, out _))
            CommitGroundFieldStatuses(source, target, status, false);
    }

    private void CommitGroundFieldStatuses(CombatActorToken source, CombatActorToken target, ushort status, bool present)
    {
        var binding = Get(target);
        var proxy = binding.Proxy;
        var health = proxy.Health;
        var mana = proxy.Mana;
        var shield = (proxy as ICombatShieldReadback)?.ReadCombatShieldPercent();
        binding.Actor.FlushPendingStatuses();
        if (proxy is not ICombatStatusReadback read || read.ReadCombatStatuses() is not { } rows ||
            rows.Count(s => s.StatusId == status && s.SourceEntityId == source.EntityId) != (present ? 1 : 0) ||
            proxy.Health != health || proxy.Mana != mana || (proxy as ICombatShieldReadback)?.ReadCombatShieldPercent() != shield)
            throw new InvalidOperationException("Ground field status commit failed native identity or HP/MP/shield readback; no replay is permitted.");
    }

    public bool CanAttachGroundFieldStatus(CombatActorToken source, CombatActorToken target, ushort status, out string reason)
    {
        if (!CanAttachPayloadStatus(source, target, status, [], out reason)) return false;
        var owner = Get(source).Actor.GameObjectId;
        if (!Get(target).Actor.ActiveStatuses.Any(s => s.IsActive && s.StatusId == status && s.SourceObject != owner))
            return true;
        reason = "An existing foreign field status is preserved; overlap precedence is not established.";
        return false;
    }
}
