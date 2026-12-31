#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal bool TryLeyCenter(CombatActorToken source, string instance, out Vector3 point)
    {
        point = default;
        // Retrace moves the confirmed provider. The initial input keeps its original point.
        if (!leyLines.TryGetValue((source, instance), out var field) || field.Receipt == 0 ||
            field.Expires <= world.Events.Elapsed || !LeyOwner(field) ||
            field.Provider is not { IsActive: true, RemainingTime: > 0 } provider || provider.Revision != field.ProviderRevision) return false;
        point = field.Position;
        return true;
    }

    internal GroundPresentation? ShowGround(CombatActorToken source, CombatGroundEffectRule rule,
        Vector3 point, byte level, Action<string> report)
    {
        if (!TryRead(source, out var actor, out _) || actor is not { Alive: true }) return null;
        var view = new GroundPresentation(world, Get(source).Actor, rule, point, report);
        try { view.Start(level); return view; }
        catch (Exception error)
        {
            view.Dispose();
            report($"{rule.PlacementKey} presentation unavailable: {error.Message}");
            return null;
        }
    }
}

internal sealed class GroundPresentation(SimWorld world, SimCharacter owner, CombatGroundEffectRule rule,
    Vector3 point, Action<string> report) : IDisposable
{
    private SimEnemy? pawn;
    private IDisposable? field;
    private bool disposed;
    internal bool Disposed => disposed;
    private Guid roomId;
    internal const ushort StellarBurstActionId = 7440;
    internal const ushort StellarExplosionActionId = 7441;
    private ushort detonation;
    private bool detonationEmitted;
    private bool detonationInFlight;
    private (CombatActorToken Token, long Life)[]? retryTargets;
    private ICombatResolutionTransport? retryTransport;
    private double emittedAt, requestedAt;
    private bool timelineChecked;
    // CN m7103/hide/mon_sp001.tmb has 103 frames. Start at the accepted
    // native receipt, including when the emitter had to wait for its spawn.
    internal bool PlayingDetonation => !disposed && pawn != null && detonation != 0 &&
        world.Events.CombatElapsed < (detonationEmitted ? emittedAt : requestedAt) + 103d / 30;

    internal RoomGroundView RoomView()
    {
        if (roomId == Guid.Empty) roomId = Guid.NewGuid();
        return new(roomId, rule.PlacementAction, point.X, point.Y, point.Z, 0) { Detonation = detonation };
    }

    // CN VFX sheet rows for sustained effects. The action timeline owns the cast and impact.
    private static readonly System.Collections.Generic.Dictionary<uint, uint> Fields = new()
    {
        [CombatJobModelBridge.CollectiveAction] = 379, // Collective Unconscious
        [188] = 1770,                    // Sacred Soil
        [3569] = 1771,                   // Asylum
        [CombatDsrLeyLinesRules.Action] = 377,
        [3639] = 380,                    // Salted Earth
        [2270] = 194, [18880] = 194,     // Doton
        [25837] = 691,                   // Garuda's persistent Slipstream field
        [24401] = 1219, [24402] = 1219,  // Reaper's return gate
        [34675] = 1759,                  // Starry Muse
    };

    internal static uint FieldRow(uint action) => Fields.TryGetValue(action, out var row) ? row : 0;
    internal static bool KnownField(uint row) => Fields.ContainsValue(row);
    internal static readonly (uint Base, uint Name, uint Model) Bell = (13961, 10349, 3437), Star = (7245, 6565, 2023);

    internal static bool OwnedProp(EnemySpawnConfig config, byte job) =>
        config is { IsHostile: false, Engaged: false, EnemyList: EnemyListMode.Never, Targetable: false,
            MaxHealth: 1, InitialHealth: 1, PetOwnership: null, BattalionOverride: null, ProtectWithParty: false } &&
        (job == 24 && (config.BNpcBaseId, config.NameId, config.ModelCharaId) == Bell ||
         job == 33 && (config.BNpcBaseId, config.NameId, config.ModelCharaId) == Star);

    internal void Start(byte level)
    {
        owner.RegisterLifeCleanup(this, Dispose);
        if (rule.Kind is not ("bell" or "star"))
        {
            var row = FieldRow(rule.PlacementAction);
            if (row != 0) field = Natives.GroundVfx.Place(row, point);
            if (field == null) report($"{rule.PlacementKey} client field VFX unavailable (row {row}).");
            return;
        }
        // Installed CN BNpcBase, BNpcName and ModelChara. These stationary props never
        // own a pet slot, a target binding, combat actions or numerical effects.

        var (baseId, nameId, modelId) = rule.Kind == "bell" ? Bell : Star;
        try
        {
            pawn = world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: level,
                Targetable: false, EnemyList: EnemyListMode.Never, Placement: new(world.Coordinates.ToLocal(point), 0f),
                ModelCharaId: modelId, Engaged: false, IsHostile: false, MaxHealth: 1, InitialHealth: 1));
            if (pawn == null) report($"{rule.PlacementKey} model unavailable.");
        }
        catch (Exception error) { report($"{rule.PlacementKey} model unavailable: {error.Message}"); }
    }

    internal void CheckModel()
    {
        if (pawn is { PacketSpawnFailed: true })
        {
            pawn = null;
            report($"{rule.PlacementKey} model did not arrive.");
            return;
        }
        // Both CN 7440 and 7441 resolve to timeline 4573 on the star. Only
        // recover missing playback, never send a second action or effect result.
        if (detonationEmitted && PlayingDetonation && !timelineChecked && world.Events.CombatElapsed > emittedAt &&
            pawn is { IsActive: true, Proxy: { Exists: true, IsModelReady: true } proxy } && proxy.EntityId == pawn.ExpectedPacketEntityId &&
            proxy is IActionTimelineReadback reader)
        {
            try
            {
                if (reader.TryReadActionTimeline(4573, out var playback))
                {
                    timelineChecked = true;
                    if (!playback.Present)
                    {
                        pawn.PlayActionTimeline(4573);
                        emittedAt = world.Events.CombatElapsed;
                    }
                }
            }
            catch (Exception error) { timelineChecked = true; report($"Stellar timeline unavailable: {error.Message}"); }
        }
        if (detonation != 0 && !detonationEmitted)
            Detonate(detonation == StellarExplosionActionId);
    }

    // A failed local emission settles through the original input. Only identity
    // survives for playback. Room views have no local settlement or target list.
    internal void RetainStellarTargets(ICombatResolutionTransport transport, IEnumerable<CombatActorState> actors)
    {
        if (disposed || detonationEmitted || !PlayingDetonation) return;
        retryTransport = transport;
        retryTargets = actors.Select(a => (a.Token, a.LifeRevision)).ToArray();
    }

    // The star (BNpcBase 7245) casts Stellar Burst / Explosion. It has no
    // player request sequence, cast bar, action lock or numerical authority.
    internal (uint Sequence, uint Emitter) Detonate(bool mature, ActionEffectTarget[]? targets = null)
    {
        if (disposed || rule.Kind != "star" || detonationEmitted || detonationInFlight) return default;
        if (detonation == 0)
        {
            detonation = mature ? StellarExplosionActionId : StellarBurstActionId;
            requestedAt = world.Events.CombatElapsed;
        }
        if (!PlayingDetonation) return default;
        if (pawn is not { IsActive: true, PacketSpawnPending: false,
            Proxy: { Exists: true, IsModelReady: true } proxy } || proxy.EntityId != pawn.ExpectedPacketEntityId) return default;
        var action = detonation;
        try
        {
            var id = proxy.GameObjectId;
            detonationInFlight = true;
            if (retryTargets != null && retryTransport is { } transport)
                targets = retryTargets.Where(t => transport.TryRead(t.Token, out var actor, out _) &&
                        actor is { Alive: true } && actor.LifeRevision == t.Life)
                    .Select(t => new ActionEffectTarget(new() { Id = t.Token.GameObjectId }, [ActionEffectEntry.ActionMarker(action)]))
                    .ToArray();
            var sequence = proxy.ReceiveActionEffect(new(action, ActionType.Action, 0, action, 0, 0,
                proxy.Rotation, point, AnimationTarget: targets is { Length: > 0 } ? targets[0].Id : id,
                Targets: targets ?? [new(id, [ActionEffectEntry.ActionMarker(action)])]));
            if (sequence == 0) return default;
            detonationEmitted = true;
            retryTargets = null;
            retryTransport = null;
            emittedAt = world.Events.CombatElapsed;
            try { if (targets == null) proxy.ReceiveEffectResult(sequence, 0, proxy.Health); }
            catch (Exception error) { report($"Stellar result unavailable: {error.Message}"); }
            return (sequence, proxy.EntityId);
        }
        catch (Exception error)
        {
            report($"Stellar effect unavailable: {error.Message}");
            return default;
        }
        finally { detonationInFlight = false; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        retryTargets = null;
        retryTransport = null;
        owner.UnregisterLifeCleanup(this);
        try { field?.Dispose(); }
        catch (Exception error) { report($"{rule.PlacementKey} field cleanup failed: {error.Message}"); }
        field = null;
        if (pawn == null) return;
        try
        {
            if (pawn.PacketSpawnPending || pawn.Proxy is { Exists: true } proxy && proxy.EntityId == pawn.ExpectedPacketEntityId)
                pawn.RetirePacketSafely();
            else pawn.AbandonNativeOwnership(false);
        }
        catch (Exception error) { report($"{rule.PlacementKey} model cleanup failed: {error.Message}"); }
        pawn = null;
    }
}
