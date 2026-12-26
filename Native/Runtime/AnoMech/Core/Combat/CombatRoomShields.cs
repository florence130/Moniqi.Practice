using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public enum RoomShieldRule { Other, Benison90, Percent, Healer, Combo }

public sealed record RoomShieldLayer(PartyRole Source, PartyRole Target, long SourceLife, long TargetLife,
    Guid Barrier, ushort Status, ushort Stacks, uint RemainingHp, double ExpiresAt,
    bool Shake, bool CriticalAdlo, bool SeraphicVeil, RoomShieldRule Rule, bool PetStack);

public sealed record RoomShieldBreak(PartyRole Source, PartyRole Target, long SourceLife, long TargetLife,
    Guid Barrier, ushort Status, Guid Receipt, Guid Hit, uint Absorbed, double WorldTime);

public sealed partial class OwnedWorldCombatTransport
{
    internal bool RoomShieldStatus(ushort id) => id != 0 && IsShieldStatus(id);
    internal bool HasRoomShields => shieldOwners.Count != 0;

    // The encounter clock starts at zero, while preparation status timers
    // already run. Sample remaining time only when sending a grant or resync,
    // so ticking a timer cannot trigger a new balance every frame.
    internal RoomShieldLayer RoomGrantForWire(RoomShieldLayer layer)
    {
        var now = world.Events.Elapsed;
        if (layer.RemainingHp == 0 || world.Events.CombatElapsed <= now ||
            world.Party.Get(layer.Source) is not { } source ||
            world.Party.Get(layer.Target)?.FindStatus(layer.Status, source.GameObjectId) is not { IsActive: true } status)
            return layer;
        return layer with { ExpiresAt = Math.Min(layer.ExpiresAt, now + status.RemainingTime) };
    }

    internal IReadOnlyList<RoomShieldLayer> RoomShields(SimCharacter? owner = null)
    {
        if (shieldOwners.Count == 0 || !ShieldReady(out _)) return [];
        var layers = new List<RoomShieldLayer>();
        foreach (var (target, tracked) in shieldOwners)
        {
            var recipient = Get(target).Actor;
            if (recipient is not ISimPartyMember to || !recipient.IsAlive()) continue;
            var ledger = exactShields.Snapshot(ShieldActor(target));
            foreach (var shield in tracked)
            {
                var caster = Get(shield.Source).Actor;
                if (caster is not ISimPartyMember from || owner != null && !ReferenceEquals(owner, caster) ||
                    shield.Status.Revision != shield.StatusRevision || !shield.Status.IsActive ||
                    ledger.FirstOrDefault(row => row.Key == shield.Key) is not { RemainingHp: > 0 } row) continue;
                layers.Add(new(from.Role, to.Role, caster.LifeRevision, recipient.LifeRevision,
                    shield.OriginalBarrierExecution, shield.Status.StatusId, shield.Status.Stacks, row.RemainingHp,
                    row.ExpiresAt, shield.SelectedDsrShake, shield.DsrCriticalAdlo, shield.SelectedDsrSeraphicVeil,
                    row.Evidence switch
                    {
                        CombatDsrHealerSupportRules.Profile90 => RoomShieldRule.Benison90,
                        CombatPercentBarrierRules.CurrentProfile => RoomShieldRule.Percent,
                        CombatHealerBarrierRules.CurrentProfile => RoomShieldRule.Healer,
                        CombatHealerBarrierRules.ComboProfile => RoomShieldRule.Combo,
                        _ => RoomShieldRule.Other
                    }, dsrPetStackTargets.Contains(target)));
            }
        }
        return layers;
    }

    private bool RoomShieldActors(PartyRole source, PartyRole target, long sourceLife, long targetLife,
        out CombatActorToken? from, out CombatActorToken? to)
    {
        from = to = null;
        return Enum.IsDefined(source) && Enum.IsDefined(target) && world.Party.Get(source) is { } caster &&
            world.Party.Get(target) is { } recipient && caster.LifeRevision == sourceLife && recipient.LifeRevision == targetLife &&
            TryBind(caster, out from) && TryBind(recipient, out to);
    }

    // The receiving world always binds its own actor tokens and logical status.
    // A removed layer is addressed by the original cast as well as the status,
    // so a delayed removal can never strip a refreshed shield.
    internal bool ApplyRoomShield(RoomShieldLayer layer, bool localSource)
        => ApplyRoomShield(layer, localSource, out _);

    internal bool ApplyRoomShield(RoomShieldLayer layer, bool localSource, out bool superseded)
    {
        superseded = false;
        if (layer.Barrier == Guid.Empty || !RoomShieldStatus(layer.Status) || !ShieldReady(out _) ||
            !RoomShieldActors(layer.Source, layer.Target, layer.SourceLife, layer.TargetLife, out var from, out var to))
            return false;
        var source = from!;
        var target = to!;
        var actor = Get(target).Actor;
        var key = new CombatShieldKey(ShieldActor(target), source.InstanceId, layer.Status);
        shieldOwners.TryGetValue(target, out var tracked);
        var old = tracked?.FirstOrDefault(shield => shield.Key == key);
        if (layer.RemainingHp == 0)
        {
            if (old == null || old.OriginalBarrierExecution != layer.Barrier) return false;
            RemoveRoomShield(actor, tracked!, old);
            return true;
        }
        var duration = layer.ExpiresAt - world.Events.Elapsed;
        if (layer.Stacks == 0 || !double.IsFinite(duration) || duration is <= 0 or > 3600 ||
            !actor.IsAlive() || !Get(source).Actor.IsAlive()) return false;
        if (old?.OriginalBarrierExecution == layer.Barrier)
        {
            if (!exactShields.ReduceRemaining(key, layer.RemainingHp)) return false;
            actor.RefreshExactShieldDisplay(this);
            return true;
        }
        // An acknowledgement can consume the local layer, never recreate an
        // expired one or replace a newer press that is still in flight.
        if (localSource) return false;
        var current = exactShields.Snapshot(key.Target);
        CombatShieldKey[] replaced = [];
        if (JobSync.IsSynchronized() && CombatHealerShieldPolicy.Managed(layer.Status))
        {
            if (Get(source).Proxy.ClassJob != (layer.Status is 297 or 1918 ? 28 : 40)) return false;
            if (!CombatHealerShieldPolicy.Allows(layer.Status, layer.RemainingHp, current))
            {
                superseded = true;
                return false;
            }
            replaced = current.Where(row => CombatHealerShieldPolicy.Replaces(layer.Status, row.Key.StatusId))
                .Select(row => row.Key).ToArray();
        }
        var other = current.Where(row => row.Key != key && !replaced.Contains(row.Key)).Sum(row => (long)row.RemainingHp);
        if (other + layer.RemainingHp > uint.MaxValue || old == null && actor.FindStatus(layer.Status, Get(source).Actor.GameObjectId) != null)
            return false;
        var evidence = layer.Rule switch
        {
            RoomShieldRule.Benison90 when layer.Status == CombatDsrHealerSupportRules.BenisonStatus => CombatDsrHealerSupportRules.Profile90,
            RoomShieldRule.Percent when CombatPercentBarrierRules.Embedded.ContainsStatus(layer.Status) => CombatPercentBarrierRules.CurrentProfile,
            RoomShieldRule.Healer when CombatHealerBarrierRules.LoadEmbedded().ContainsStatus(layer.Status) => CombatHealerBarrierRules.CurrentProfile,
            RoomShieldRule.Combo when layer.Status == 1898 => CombatHealerBarrierRules.ComboProfile,
            _ => "Room owner confirmed absolute barrier"
        };
        if (!exactShields.RegisterBatch([new(key, layer.RemainingHp, layer.ExpiresAt,
                CombatShieldReplacement.ReplaceSameKey, evidence)], world.Events.Elapsed, replaced)) return false;
        if (tracked != null) RetireReplacedShields(tracked, replaced, [key]);
        var status = actor.AddStatus(layer.Status, (float)duration, layer.Stacks, overrideStacks: true,
            sourceObject: Get(source).Actor.GameObjectId);
        if (status == null || status.Hidden || status.Slot < 0)
        {
            exactShields.Dispel(key);
            status?.Despawn();
            if (old != null) tracked!.Remove(old);
            actor.RefreshExactShieldDisplay(this);
            return false;
        }
        if (tracked == null) shieldOwners.Add(target, tracked = []);
        if (old != null) tracked.Remove(old);
        tracked.Add(new(source, target, layer.Barrier, key, status, status.Revision, layer.ExpiresAt,
            layer.Shake && layer.Status == 1457, layer.CriticalAdlo && layer.Status is 297 or 1918,
            layer.SeraphicVeil && layer.Status == 1917));
        if (layer.PetStack) dsrPetStackTargets.Add(target);
        actor.SetExactShieldDisplay(this, () => ExactShieldHp(target));
        actor.RefreshExactShieldDisplay(this);
        return true;
    }

    private void RemoveRoomShield(SimCharacter actor, List<ExactShield> tracked, ExactShield shield)
    {
        exactShields.Dispel(shield.Key);
        tracked.Remove(shield);
        if (shield.Status.IsActive && shield.Status.Revision == shield.StatusRevision) shield.Status.Despawn();
        if (tracked.Count == 0)
        {
            shieldOwners.Remove(shield.Target);
            dsrPetStackTargets.Remove(shield.Target);
        }
        actor.RefreshExactShieldDisplay(this);
    }

    internal RoomShieldBreak? DescribeRoomBreak(CombatConfirmedShieldBreak receipt)
    {
        var source = Get(receipt.Source).Actor;
        var target = Get(receipt.Target).Actor;
        return source is ISimPartyMember from && target is ISimPartyMember to
            ? new(from.Role, to.Role, source.LifeRevision, target.LifeRevision, receipt.OriginalBarrierExecution,
                (ushort)receipt.StatusId, receipt.ReceiptId, receipt.ExecutionId, receipt.Absorbed, receipt.WorldTime)
            : null;
    }

    internal bool ConfirmRoomBreak(RoomShieldBreak broken)
    {
        if (!ShieldReady(out _) || broken.Receipt == Guid.Empty || broken.Hit == Guid.Empty ||
            broken.Barrier == Guid.Empty || broken.Absorbed == 0 || !double.IsFinite(broken.WorldTime) ||
            confirmedShieldReceipts.ContainsKey(broken.Receipt) ||
            !RoomShieldActors(broken.Source, broken.Target, broken.SourceLife, broken.TargetLife, out var from, out var to) ||
            !ReferenceEquals(Get(from!).Actor, world.Party.Player) || !shieldOwners.TryGetValue(to!, out var tracked) ||
            tracked.FirstOrDefault(s => s.Source == from && s.OriginalBarrierExecution == broken.Barrier &&
                s.Key.StatusId == broken.Status) is not { } shield ||
            !exactShields.Snapshot(shield.Key.Target).Any(row => row.Key == shield.Key && row.RemainingHp >= broken.Absorbed))
            return false;
        RemoveRoomShield(Get(to!).Actor, tracked, shield);
        // The host's hit may predate actions already processed by this job.
        // Deliver on the local clock, without extending the original grant.
        var receipt = new CombatConfirmedShieldBreak(broken.Receipt, broken.Hit, broken.Barrier, from!, to!,
            broken.Status, broken.Absorbed, world.Events.Elapsed) { RoomExpiry = shield.Expiry };
        confirmedShieldReceipts.Add(receipt.ReceiptId, receipt);
        ShieldBroken?.Invoke(receipt);
        return true;
    }
}
