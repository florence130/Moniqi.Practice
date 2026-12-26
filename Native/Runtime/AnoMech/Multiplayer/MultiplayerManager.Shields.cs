using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private readonly record struct LayerAddress(PartyRole Source, PartyRole Target, ushort Status, Guid Barrier)
    {
        internal LayerAddress(RoomShieldLayer layer) : this(layer.Source, layer.Target, layer.Status, layer.Barrier) { }
    }

    private OwnedWorldCombatTransport? roomShieldTransport, standaloneRoomShields;
    private readonly Dictionary<LayerAddress, RoomShieldLayer> publishedShields = [];
    private readonly Dictionary<LayerAddress, RoomShieldLayer> receivedShields = [];
    private readonly HashSet<LayerAddress> admittedGrants = [];
    private readonly Dictionary<LayerAddress, RoomShieldLayer> declinedHealerGrants = [];
    private readonly Dictionary<Guid, long> ownerShieldRevisions = [];
    private readonly List<RoomShieldBreak> pendingBreaks = [];
    private readonly Queue<RoomShieldStateMessage> pendingBalances = [];
    private readonly Queue<PeerStatusResultMessage> pendingOwnerStatuses = [];
    private long outgoingShieldRevision, receivedShieldRevision;

    private OwnedWorldCombatTransport? ActiveRoomTransport()
    {
        if (!running || Session.PullId == Guid.Empty || currentRoomRun is not IRoomCombatScenario)
            return null;
        var game = Plugin.Game;
        var world = game.World;
        // The encounter's installed absorption callback identifies the sole
        // ledger. A mechanics-only host without a player runtime can still
        // receive exact barriers without starting a second player's job engine.
        var transport = world.PrepareEnemyDamageAbsorption?.Target as OwnedWorldCombatTransport;
        if (transport == null && IsHost && hostScenarioStarted && PeerCombatRuntime == null &&
            currentRoomRun is RoomDragonsongCombatRun && world.PrepareEnemyDamageAbsorption == null &&
            ownerCombatPeers.Count != 0 && game.LastRun is { Ended: false } run)
        {
            var pull = Session.PullId;
            standaloneRoomShields = transport = new(world, Guid.NewGuid(), () => 1,
                () => Plugin.Framework.IsInFrameworkUpdateThread, () => running && IsHost && Session.PullId == pull &&
                    ReferenceEquals(run, game.LastRun) && !run.Paused && !run.Ended)
                { JobSync = CombatJobSync.Level90Item605V1 };
            world.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
        }
        if (transport == null || !transport.Ready) return null;
        if (IsHost && !ReferenceEquals(transport, roomShieldTransport))
        {
            DetachRoomTransport();
            roomShieldTransport = transport;
            transport.ShieldBroken += OnRoomShieldBreak;
            transport.IncomingDamageConfirmed += OnRoomIncomingHit;
            transport.HealingConfirmed += OnRoomHealing;
        }
        return transport;
    }

    private void DetachRoomTransport()
    {
        if (roomShieldTransport == null) return;
        roomShieldTransport.ShieldBroken -= OnRoomShieldBreak;
        roomShieldTransport.IncomingDamageConfirmed -= OnRoomIncomingHit;
        roomShieldTransport.HealingConfirmed -= OnRoomHealing;
        roomShieldTransport = null;
    }

    private void ResetRoomShields()
    {
        preparationRevision = 0;
        lastPreparation.Clear();
        finishedPreparation.Clear();
        DetachRoomTransport();
        if (standaloneRoomShields is { } standalone)
        {
            if (Plugin.Game.World.PrepareEnemyDamageAbsorption == standalone.PrepareEncounterShieldAbsorption)
                Plugin.Game.World.PrepareEnemyDamageAbsorption = null;
            standalone.ClearExactShields();
        }
        if (peerNatives != null) DetachPeerCombat(peerNatives);
        roomShieldTransport = standaloneRoomShields = null;
        publishedShields.Clear();
        receivedShields.Clear();
        admittedGrants.Clear();
        declinedHealerGrants.Clear();
        ownerShieldRevisions.Clear();
        pendingBalances.Clear();
        pendingOwnerStatuses.Clear();
        pendingBreaks.Clear();
        outgoingShieldRevision = receivedShieldRevision = 0;
    }

    private void OnRoomShieldBreak(CombatConfirmedShieldBreak receipt)
    {
        if (roomShieldTransport?.DescribeRoomBreak(receipt) is { } broken &&
            Session.ClaimedBy.TryGetValue(broken.Source, out var owner) && OwnerCombat(owner))
            pendingBreaks.Add(broken);
    }

    private void TickRoomShields()
    {
        if (IsHost)
        {
            if (ownerCombatPeers.Count == 0 || ActiveRoomTransport() is not { } transport) return;
            while (pendingOwnerStatuses.TryDequeue(out var message)) ApplyPeerStatuses(transport, message);
            if (!refreshRoomShields && !transport.HasRoomShields && publishedShields.Count == 0 && pendingBreaks.Count == 0 &&
                declinedHealerGrants.Count == 0) return;
            var layers = transport.RoomShields();
            if (!refreshRoomShields && pendingBreaks.Count == 0 && declinedHealerGrants.Count == 0 && publishedShields.Count == layers.Count &&
                layers.All(layer => publishedShields.GetValueOrDefault(new(layer)) == layer)) return;
            refreshRoomShields = false;
            var retired = Withdrawn(publishedShields, layers);
            // A guest may have predicted a grant which lost to a simultaneous
            // higher-priority shield. It was never in the host's published list.
            foreach (var (key, declined) in declinedHealerGrants.ToArray())
            {
                if (retired.Count >= 256) break;
                if (!layers.Any(layer => new LayerAddress(layer) == key)) retired.Add(declined);
                declinedHealerGrants.Remove(key);
            }
            publishedShields.Clear();
            foreach (var layer in layers) publishedShields[new(layer)] = layer;
            _ = Send(new RoomShieldStateMessage(Session.PullId, ++outgoingShieldRevision,
                layers.Select(transport.RoomGrantForWire).ToList(), retired, [.. pendingBreaks]));
            pendingBreaks.Clear();
            return;
        }
        if (!PeerOwnsLocalCombat || pendingBalances.Count == 0 || !CanReportSeatChanges ||
            ActiveRoomTransport() is not { } local) return;
        while (pendingBalances.TryDequeue(out var snapshot)) ApplyRoomShields(local, snapshot);
    }

    private static List<RoomShieldLayer> Withdrawn(Dictionary<LayerAddress, RoomShieldLayer> previous, IReadOnlyList<RoomShieldLayer> layers)
    {
        var active = layers.Select(layer => new LayerAddress(layer)).ToHashSet();
        return previous.Where(pair => !active.Contains(pair.Key)).Select(pair => pair.Value with { RemainingHp = 0 }).ToList();
    }

    internal void ReportPeerShieldChanges()
    {
        if (!PeerOwnsLocalCombat || !CanReportSeatChanges || MyClaimedRole is not { } role || Plugin.Game.Player is not { } player ||
            player.Role != role || ActiveRoomTransport() is not { } transport ||
            !transport.HasRoomShields && publishedShields.Count == 0) return;
        var own = transport.RoomShields(player);
        if (own.Count == publishedShields.Count && own.All(layer => publishedShields.ContainsKey(new(layer)))) return;
        var changes = Withdrawn(publishedShields, own);
        foreach (var layer in own)
            if (!publishedShields.ContainsKey(new(layer))) changes.Add(transport.RoomGrantForWire(layer));
        publishedShields.Clear();
        foreach (var layer in own) publishedShields[new(layer)] = layer;
        if (changes.Count != 0) _ = Send(new PeerStatusResultMessage(MyPeerId, Session.PullId, [])
            { ShieldRevision = ++outgoingShieldRevision, ShieldChanges = changes,
              PreparationRevision = peerRunStarted ? 0 : ++preparationRevision });
    }

    private void ReceivePeerStatuses(PeerStatusResultMessage message)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            !OwnerCombat(message.PeerId) || message.Changes is not { Count: <= 128 } ||
            message.ShieldChanges is { Count: > 512 }) return;
        if (message.Views != null && (message.PreparationRevision != 0 || !hostScenarioStarted))
        {
            ReceiveOpeningViews(message);
            return;
        }
        if (message.PreparationRevision != 0)
        {
            if (!AdmitOpeningChanges(message)) return;
        }
        else if (!hostScenarioStarted) return;
        // Keep the same classification and order while the ledger is paused.
        // An exact barrier must never fall through to a plain status.
        if (pendingOwnerStatuses.Count == 0 && ActiveRoomTransport() is { } transport) ApplyPeerStatuses(transport, message);
        else if (pendingOwnerStatuses.Count < NetGuard.MaxQueuedMessages) pendingOwnerStatuses.Enqueue(message);
    }

    private void ApplyPeerStatuses(OwnedWorldCombatTransport transport, PeerStatusResultMessage message)
    {
        if (message.Pull != Session.PullId || !OwnerCombat(message.PeerId) || Session.RoleOf(message.PeerId) is not { } role) return;
        if (message.Views is { } views) ApplyPeerViews(role, views);
        ApplyPeerStatusResult(message, transport);
        if (message.ShieldChanges is not { Count: > 0 } ||
            message.ShieldRevision <= ownerShieldRevisions.GetValueOrDefault(message.PeerId)) return;
        ownerShieldRevisions[message.PeerId] = message.ShieldRevision;
        foreach (var layer in message.ShieldChanges)
        {
            if (layer == null || layer.Source != role || !Enum.IsDefined(layer.Target)) continue;
            var key = new LayerAddress(layer);
            if (layer.RemainingHp > 0 && admittedGrants.Contains(key)) continue;
            if (transport.ApplyRoomShield(layer, localSource: false, out var superseded))
            {
                if (layer.RemainingHp > 0) admittedGrants.Add(key);
            }
            else if (layer.RemainingHp > 0)
            {
                if (superseded && declinedHealerGrants.Count < 256)
                    declinedHealerGrants[key] = layer with { RemainingHp = 0 };
                DiagnosticLog.Warn($"[RoomShield] Rejected stale or unbound {role} -> {layer.Target} status={layer.Status}.");
            }
        }
    }

    private void ReceiveRoomShields(RoomShieldStateMessage message)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId || message.Revision <= receivedShieldRevision ||
            message.Layers is not { Count: <= 256 } || message.Retired is not { Count: <= 256 } ||
            message.Breaks is not { Count: <= 256 } || PeerCombatRuntime == null && !(IsLan && localSeatReserved)) return;
        if (pendingBalances.Count < 128) pendingBalances.Enqueue(message);
        TickRoomShields();
    }

    private void ApplyRoomShields(OwnedWorldCombatTransport transport, RoomShieldStateMessage message)
    {
        if (message.Pull != Session.PullId || message.Revision <= receivedShieldRevision || MyClaimedRole is not { } role) return;
        receivedShieldRevision = message.Revision;
        // A confirmed break is delivered while its original entry still
        // exists. A layered renewal may immediately create a different entry.
        foreach (var broken in message.Breaks)
            if (broken != null && broken.Source == role && transport.ConfirmRoomBreak(broken))
                publishedShields.Remove(new(broken.Source, broken.Target, broken.Status, broken.Barrier));
        var layers = message.Layers.Where(layer => layer != null && layer.RemainingHp > 0).ToArray();
        foreach (var removed in message.Retired.Concat(Withdrawn(receivedShields, layers))
            .Where(layer => layer != null && layer.RemainingHp == 0).DistinctBy(layer => new LayerAddress(layer)))
        {
            transport.ApplyRoomShield(removed, removed.Source == role);
            publishedShields.Remove(new(removed));
        }
        receivedShields.Clear();
        foreach (var layer in layers)
        {
            transport.ApplyRoomShield(layer, layer.Source == role);
            receivedShields[new(layer)] = layer;
        }
    }
}
