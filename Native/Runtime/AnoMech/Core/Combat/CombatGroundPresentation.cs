#nullable enable
using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Dalamud.Bindings.ImGui;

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
    private bool drawing, disposed;
    internal bool Disposed => disposed;
    private int shadowCharges;
    private uint shadowOwner;
    private Guid roomId;

    internal RoomGroundView RoomView()
    {
        if (roomId == Guid.Empty) roomId = Guid.NewGuid();
        return new(roomId, rule.PlacementAction, point.X, point.Y, point.Z, shadowCharges);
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
        if (rule.Kind == "bunshin")
        {
            shadowOwner = owner.EntityId;
            if (Plugin.PluginInterface?.UiBuilder != null && Plugin.GameGui != null)
            {
                Plugin.PluginInterface.UiBuilder.Draw += DrawShadowCharges;
                drawing = true;
            }
            return;
        }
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

    internal void SetShadowCharges(int count)
    {
        count = Math.Clamp(count, 0, 5);
        if (shadowCharges == count || shadowOwner == 0 || disposed) return;
        shadowCharges = count;
        Natives.GroundVfx.ShadowCharges(shadowOwner, count);
    }

    // Charges describe available shadow attacks, not successful impacts. Keep this cue
    // attached to the owner without occupying a pet slot or introducing another actor.
    private void DrawShadowCharges()
    {
        if (disposed || !world.Map.IsInInstance || owner.Proxy is not { Exists: true } actor) return;
        var draw = ImGui.GetBackgroundDrawList();
        for (var i = 0; i < shadowCharges; ++i)
        {
            var angle = actor.Rotation + MathF.PI + (i - (shadowCharges - 1) / 2f) * .4f;
            var mark = actor.Position + new Vector3(MathF.Sin(angle), .12f, MathF.Cos(angle));
            if (!Plugin.GameGui.WorldToScreen(mark, out var pixel)) continue;
            draw.AddCircleFilled(pixel, 4.5f, 0xE3FF9DD5u);
            draw.AddCircleFilled(pixel, 3f, 0xDB431E37u);
        }
    }

    private void StopDrawing()
    {
        if (!drawing) return;
        drawing = false;
        Plugin.PluginInterface.UiBuilder.Draw -= DrawShadowCharges;
    }

    public void Dispose()
    {
        if (disposed) return;
        SetShadowCharges(0);
        disposed = true;
        owner.UnregisterLifeCleanup(this);
        try { StopDrawing(); }
        catch (Exception error) { report($"{rule.PlacementKey} draw cleanup failed: {error.Message}"); }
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
