#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal const uint CollectiveAction = 3613;
    private const string CollectiveResource = "COLLECTIVE_UNCONSCIOUS";
    private const ushort CollectiveChannel = 2283;
    private const ushort CollectiveMitigation = 849;
    private const ushort CollectiveRegen = 956;
    private const float CollectiveDuration = 18;
    private const float CollectivePulse = 3;
    private const float MitigationTail = 3;
    private const float CollectiveMitigationDuration = 10;
    private const float CollectiveMitigationRange = 30;
    private const float CollectiveRegenRange = 8;

    private readonly record struct CollectiveGrant(ActionActorSnapshot Life, double First, double End);

    private sealed class CollectiveCast(string origin, ActionActorSnapshot life, double start)
    {
        internal readonly string Origin = origin;
        internal readonly ActionActorSnapshot Life = life;
        internal readonly Vector3 Center = life.Actor.Position;
        private float facing = life.Actor.Rotation;
        private double nextPulse = start + CollectivePulse;
        internal readonly double Start = start;
        internal readonly Dictionary<(CombatActorToken Target, ushort Status), CollectiveGrant> Grants = [];
        internal bool Channeling = true;
        internal bool RegenStarted;
        private IDisposable? barrier;
        internal Guid BarrierInstance { get; private set; }

        internal void ShowBarrier()
        {
            // CN VFX 379 (abi_bari1c0h, Ast_MagicWall, indefinite end). Both
            // abl032 release effects end on their own at frames 30 and 72.
            BarrierInstance = Guid.NewGuid();
            var row = GroundPresentation.FieldRow(CollectiveAction);
            try
            {
                barrier = Natives.GroundVfx.Place(row, Center);
                if (barrier == null) DiagnosticLog.Warn($"[Collective] Barrier VFX unavailable (row {row}).");
                else DiagnosticLog.Info($"[Collective] Created field row={row}.");
            }
            catch (Exception error) { DiagnosticLog.Warn($"[Collective] Barrier unavailable: {error.Message}"); }
        }

        internal void HideBarrier()
        {
            BarrierInstance = Guid.Empty;
            var owned = barrier;
            barrier = null;
            try { owned?.Dispose(); }
            catch (Exception error) { DiagnosticLog.Warn($"[Collective] Barrier cleanup failed: {error.Message}"); }
        }
        internal (ushort Id, string Key)? PendingTimeline;

        internal string? Interruption(double now)
        {
            if (now >= Start + CollectiveDuration) return "expired";
            // Keep a fixed center so small steps accumulate. Allow initial automatic facing to settle.
            if (Vector3.DistanceSquared(Life.Actor.Position, Center) > .01f * .01f) return "movement";
            var rotation = Life.Actor.Rotation;
            if (now - Start <= .15) facing = rotation;
            return MathF.Abs(MathF.IEEERemainder(rotation - facing, MathF.Tau)) > .001f ? "turn" : null;
        }

        internal bool TakePulse(double now)
        {
            if (!Channeling || now < nextPulse) return false;
            nextPulse += CollectivePulse * (1 + Math.Floor((now - nextPulse) / CollectivePulse));
            return true;
        }
    }

    private bool UsesCollective => ManualTargeting && job == "AST" && profile.Level is 90 or 100;
    private CollectiveCast? collective;

    private void BeginCollective(string sequence)
    {
        if (inputActions.GetValueOrDefault(sequence) != CollectiveResource ||
            transport is not OwnedWorldCombatTransport native || native.CapturePartyLife(source) is not { } life) return;
        var now = snapshot.GetProperty("time").GetDouble();
        ClearCollective();
        collective = new(sequence, life, now);
        PreloadCollective(collective);
        GrantCollective(native, collective, source, life, CollectiveChannel, now, CollectiveDuration);
        if (collective.Grants.ContainsKey((source, CollectiveChannel))) collective.ShowBarrier();
        ApplyCollectivePulse(native, collective, now, mitigation: true, regen: 0);
    }

    private static void PreloadCollective(CollectiveCast cast)
    {
        try
        {
            if (Natives.Data?.Action(CollectiveAction)?.ReleaseTimeline is not { } timeline) return;
            cast.PendingTimeline = timeline;
            Natives.TimelinePreload?.Preload([timeline], "Collective Unconscious");
        }
        catch (Exception error)
        {
            DiagnosticLog.Warn($"[Collective] Timeline preload unavailable: {error.Message}");
        }
    }

    private static void ConfirmCollectiveTimeline(CollectiveCast cast, double now)
    {
        if (!cast.Channeling || cast.PendingTimeline is not { } timeline || now <= cast.Start || now > cast.Start + 1.5)
            return;
        try
        {
            if (cast.Life.Proxy is not IActionTimelineReadback reader ||
                !reader.TryReadActionTimeline(timeline.Id, out var playback)) return;
            cast.PendingTimeline = null;
            if (!playback.Present) cast.Life.Actor.PlayActionTimeline(timeline.Id);
        }
        catch (Exception error)
        {
            cast.PendingTimeline = null;
            DiagnosticLog.Warn($"[Collective] Timeline unavailable: {error.Message}");
        }
    }

    private void GrantCollective(OwnedWorldCombatTransport native, CollectiveCast cast, CombatActorToken target,
        ActionActorSnapshot life, ushort status, double now, float duration)
    {
        if (!native.CanAttachGroundFieldStatus(source, target, status, out var reason))
        {
            AuraHealingReason = $"Collective {status}: {reason}";
            return;
        }
        var key = (target, status);
        var first = cast.Grants.TryGetValue(key, out var prior) && prior.Life.IsCurrent && prior.End > now &&
            native.PeriodicStatusState(source, target, status) == CombatPeriodicStatusState.Active ? prior.First : now;
        if (!native.AddGroundFieldStatus(source, target, status, duration))
            throw new InvalidOperationException($"Collective {status} failed owned status confirmation.");
        cast.Grants[key] = new(life, first, now + duration);
    }

    private void ApplyCollectivePulse(OwnedWorldCombatTransport native, CollectiveCast cast, double now, bool mitigation, float regen)
    {
        foreach (var target in friendlyParty)
        {
            if (native.CapturePartyLife(target) is not { } life) continue;
            var distance = Vector3.Distance(life.Actor.Position, cast.Center) - life.Actor.HitboxRadius;
            if (mitigation && distance <= CollectiveMitigationRange)
                GrantCollective(native, cast, target, life, CollectiveMitigation, now, CollectiveMitigationDuration);
            if (regen > 0 && distance <= CollectiveRegenRange)
                GrantCollective(native, cast, target, life, CollectiveRegen, now, regen);
        }
    }

    private void EndCollective(OwnedWorldCombatTransport native, CollectiveCast cast, double now, string reason = "action")
    {
        DiagnosticLog.Info($"[Collective] End reason={reason} displacement={Vector3.Distance(cast.Center, cast.Life.Actor.Position):F5} elapsed={now - cast.Start:F3}s.");
        cast.Channeling = false;
        cast.HideBarrier();
        if (native.Ready && cast.Life.IsCurrent && Resource(CollectiveResource) > 0)
            dispatch(new { op = "collectiveChannel", id, interrupt = true });
        if (cast.Grants.Remove((source, CollectiveChannel))) native.RemoveGroundFieldStatus(source, source, CollectiveChannel);
        // Clip only existing mitigation. Interrupting does not reapply a dispelled buff or restart the regen.
        foreach (var target in friendlyParty)
        {
            if (!cast.Grants.TryGetValue((target, CollectiveMitigation), out var grant) || !grant.Life.IsCurrent ||
                grant.End <= now + MitigationTail ||
                native.PeriodicStatusState(source, target, CollectiveMitigation) != CombatPeriodicStatusState.Active) continue;
            GrantCollective(native, cast, target, grant.Life, CollectiveMitigation, now, MitigationTail);
        }
    }

    private void SynchronizeCollective()
    {
        if (collective is not { } cast || transport is not OwnedWorldCombatTransport native) return;
        if (!native.Ready || !cast.Life.IsCurrent || cancelledInputs.Contains(cast.Origin))
        {
            ClearCollective();
            return;
        }
        var now = snapshot.GetProperty("time").GetDouble();
        if (cast.Channeling)
        {
            var reason = cast.Interruption(now) ?? (Resource(CollectiveResource) == 0 ? "resource" :
                native.PeriodicStatusState(source, source, CollectiveChannel) != CombatPeriodicStatusState.Active ? "status" : null);
            if (reason != null) EndCollective(native, cast, now, reason);
        }
        ConfirmCollectiveTimeline(cast, now);
        RefreshCollective(native, cast, now);
        RetireCollectiveGrants(native, cast, now);
        if (!cast.Channeling && cast.Grants.Count == 0 && now > cast.Start + 1) collective = null;
    }

    private void RefreshCollective(OwnedWorldCombatTransport native, CollectiveCast cast, double now)
    {
        var pulse = cast.TakePulse(now);
        if (!pulse && cast.RegenStarted) return;
        var remaining = CombatJobActionPolicy.ResourceRemaining(this, "WHEEL_OF_FORTUNE");
        if (pulse && remaining > 0)
            remaining = dispatch(new { op = "collectiveChannel", id, interrupt = false }).GetProperty("remaining").GetDouble();
        if (!pulse && remaining <= 0) return;
        cast.RegenStarted |= remaining > 0;
        ApplyCollectivePulse(native, cast, now, pulse, (float)remaining);
    }

    private void RetireCollectiveGrants(OwnedWorldCombatTransport native, CollectiveCast cast, double now)
    {
        foreach (var (key, grant) in cast.Grants)
        {
            if (now < grant.End && grant.Life.IsCurrent && friendlyParty.Contains(key.Target)) continue;
            native.RemoveGroundFieldStatus(source, key.Target, key.Status);
            cast.Grants.Remove(key);
        }
    }

    private bool CollectiveRecipientAllowed(JsonElement potency, CombatActorToken target)
    {
        if (collective is not { } cast || !cast.Life.IsCurrent || !friendlyParty.Contains(target) ||
            !cast.Grants.TryGetValue((target, CollectiveRegen), out var grant) || !grant.Life.IsCurrent ||
            transport is not OwnedWorldCombatTransport native) return false;
        var origin = OriginOf(potency);
        if (!string.IsNullOrEmpty(origin) && origin != cast.Origin) return false;
        var time = potency.GetProperty("applicationTime").GetDouble();
        return time >= grant.First - .001 && time < grant.End &&
            native.PeriodicStatusState(source, target, CollectiveRegen) == CombatPeriodicStatusState.Active;
    }

    private void ClearCollective()
    {
        if (collective is not { } cast || transport is not OwnedWorldCombatTransport native) return;
        collective = null;
        cast.HideBarrier();
        foreach (var key in cast.Grants.Keys) native.RemoveGroundFieldStatus(source, key.Target, key.Status);
    }
}
