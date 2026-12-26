#nullable enable
using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    // A confirmed shadow hit has a native action but no reviewed standalone pawn.
    // Keep the cue independent of remaining charges so the fifth strike is visible.
    internal IDisposable? ShowBunshinImpact(CombatActorToken source, Vector3[] points)
    {
        if (points.Length == 0 || Plugin.PluginInterface?.UiBuilder == null || Plugin.GameGui == null ||
            !TryRead(source, out var owner, out _) || owner is not { Alive: true }) return null;
        var view = new BunshinImpactView(world, Get(source).Actor, points, world.Events.Elapsed);
        try { view.Start(); return view; }
        catch { view.Dispose(); throw; }
    }

    private sealed class BunshinImpactView(SimWorld world, SimCharacter owner, Vector3[] points, float start) : IDisposable
    {
        private bool disposed;
        public void Start()
        {
            owner.RegisterLifeCleanup(this, Dispose);
            Plugin.PluginInterface.UiBuilder.Draw += Draw;
        }

        private void Draw()
        {
            if (disposed) return;
            try
            {
                var progress = (world.Events.Elapsed - start) / .35f;
                if (progress is < 0 or >= 1 || !world.Map.IsInInstance || owner.Proxy is not { Exists: true })
                { Dispose(); return; }
                var draw = ImGui.GetBackgroundDrawList();
                var alpha = (uint)((1f - progress) * 225) << 24;
                foreach (var point in points)
                {
                    if (!Plugin.GameGui.WorldToScreen(point, out var pixel)) continue;
                    var slash = new Vector2(6f + 10f * progress, -9f - 12f * progress);
                    draw.AddLine(pixel - slash, pixel + slash, alpha | 0x00431E37u, 5f);
                    draw.AddLine(pixel - slash, pixel + slash, alpha | 0x00FF9DD5u, 2f);
                }
            }
            catch { Dispose(); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.UnregisterLifeCleanup(this);
            if (Plugin.PluginInterface?.UiBuilder != null) Plugin.PluginInterface.UiBuilder.Draw -= Draw;
        }
    }

    private Vector3 SummonSpawnPosition(CombatActorState actor, CombatTimedSummonRule rule)
    {
        var origin = world.Coordinates.ToLocal(actor.Position);
        if (rule.PetRow != 17) return origin;
        // Keep the humanoid shadow visible beside its owner during the opening animation.
        var right = new Vector3(MathF.Cos(actor.Rotation), 0, -MathF.Sin(actor.Rotation));
        return world.Coordinates.ToLocal(actor.Position + right * 1.25f);
    }

    private void PositionSummon(SimEnemy pawn, CombatJobSummonInstance state)
    {
        if (state.Target is not { } target || !TryRead(target, out var enemy, out _) ||
            enemy is not { Alive: true, Hostile: true, Targetable: true })
        {
            pawn.StopMoving();
            return;
        }
        var center = world.Coordinates.ToLocal(enemy.Position);
        var offset = pawn.Position - center;
        offset.Y = 0;
        var distance = offset.Length();
        var edge = pawn.HitboxRadius + enemy.HitboxRadius;
        // Esteem opens with ranged Abyssal Drain. The second source action starts the gap closer.
        var shadow = state.Rule.PetRow == 17;
        if (state.Rule.PetRow == 18 && !state.QueenAttacking)
        {
            pawn.StopMoving();
            pawn.Face(center);
            return;
        }
        var reach = shadow && !state.ShadowstrideStarted ? 19f : 1f;
        if (state.Rule.FollowTarget && distance > edge + reach)
        {
            var destination = center + offset * ((edge + reach - .5f) / distance);
            pawn.MoveTo(destination, shadow && state.ShadowstrideStarted || state.QueenAttacking ? 24f : 6f);
            return;
        }
        pawn.StopMoving();
        if (state.Rule.FollowTarget || state.Rule.Job == "SMN" && state.Rule.PetRow != 23) pawn.Face(center);
    }
}

public sealed partial class CombatJobModelBridge
{
    // This zero-potency source event is a pet animation, never a second player acknowledgement.
    private void PresentShadowstride(CombatActorToken emitter, JsonElement potency)
    {
        const ushort action = 38512;
        var targets = potency.GetProperty("targets");
        if (potency.GetProperty("actionId").GetUInt32() != action || potency.GetProperty("base").GetDecimal() != 0 ||
            targets.GetArrayLength() == 0 || SummonTarget(potency, targets[0].GetInt32()) is not { } target ||
            !transport.TryRead(emitter, out var pet, out _) || pet is not { Alive: true } ||
            !transport.TryRead(target, out var enemy, out _) || enemy is not { Alive: true, Hostile: true, Targetable: true }) return;
        var id = new GameObjectId { Id = target.GameObjectId };
        var sequence = transport.Emit(emitter, new(action, ActionType.Action, 0, action, 0, 0, pet.Rotation, pet.Position,
            AnimationTarget: id, Targets: [new ActionEffectTarget(id, [ActionEffectEntry.ActionMarker(action)])], SourceSequence: 0));
        if (sequence == 0) { SummonReason = "Esteem's Shadowstride animation was not emitted."; return; }
        if (transport.TryRead(target, out var current, out _) && current is { Alive: true })
            transport.Confirm(target, sequence, 0, current.Health);
    }
}
