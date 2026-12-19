#nullable enable
using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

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

    internal RoomGroundView RoomView()
    {
        if (roomId == Guid.Empty) roomId = Guid.NewGuid();
        return new(roomId, rule.PlacementAction, point.X, point.Y, point.Z, 0);
    }

    // CN VFX sheet rows for sustained effects. The action timeline owns the cast and impact.
    private static readonly System.Collections.Generic.Dictionary<uint, uint> Fields = new()
    {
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
        if (pawn is not { PacketSpawnFailed: true }) return;
        pawn = null;
        report($"{rule.PlacementKey} model did not arrive.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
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
