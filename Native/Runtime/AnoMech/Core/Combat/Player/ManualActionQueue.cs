#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.Player;

// Only issued native sequences enter here. Repeated keyboard attempts have no sequence.
// A second issued action must not overwrite the first action's response.
internal sealed class ManualActionQueue
{
    internal readonly record struct Retry(string Key, uint ActionId, SimCharacter Target, int Attempts, Vector3? Ground = null);

    private readonly record struct Slot(ManualActionOrigin Origin, uint ResolvedAction, Vector3? Ground);

    private sealed class Entry(PlayerAction input, Slot slot)
    {
        internal readonly PlayerAction Input = input;
        internal readonly Slot Slot = slot;
        internal PlayerAction? Resolution;
    }
    private readonly Dictionary<ushort, Entry> pending = [];
    internal bool HasPending => pending.Count != 0;
    internal bool Contains(ushort sequence) => pending.ContainsKey(sequence);
    internal bool Matches(PlayerAction action) => pending.TryGetValue(action.SourceSequence, out var entry) &&
        ManualActionSeat.SameRequest(entry.Input, action);

    internal static bool TryDelay(CombatJobModelAction skill, out float delay)
    {
        delay = 0;
        if (skill.Ready || skill.ResolvedKey != skill.Key || skill.Kind == "limitbreak" ||
            skill.Availability.ValueKind != JsonValueKind.Object ||
            !skill.Availability.TryGetProperty("timeTillAvailable", out var time) || !time.TryGetSingle(out var wait) ||
            wait is not (> 0 and <= .5f)) return false;
        var reasons = skill.Availability.GetProperty("status").GetProperty("unavailableReasons");
        if (reasons.GetArrayLength() == 0) return false;
        foreach (var reason in reasons.EnumerateArray())
            if (reason.GetString() is not ("blocked by CD, animation lock or caster tax" or "blocked by secondary CD")) return false;
        delay = wait;
        return true;
    }

    internal bool Hold(SimWorld world, PlayerAction action, SimCharacter source, SimCharacter target,
        CombatJobModelAction skill, Retry? previous, Action<Retry, PlayerAction?> retry)
    {
        if (source.ResurrectionActionLocked || !TryDelay(skill, out var delay) || previous is { } prior && (prior.Attempts >= 3 || delay > .05f) ||
            action.Step is not (PlayerActionStep.Resolved or PlayerActionStep.CastStarted) || action.SourceSequence == 0 ||
            ManualActionOrigin.Capture(world, source, target, skill.Resurrection) is not { } origin) return false;
        var entry = new Entry(action, new(origin, skill.ActionId, action.GroundPosition));
        if (!pending.TryAdd(action.SourceSequence, entry)) return Matches(action);
        var next = new Retry(skill.Key, skill.ActionId, target, (previous?.Attempts ?? 0) + 1, action.GroundPosition);

        // A fixed margin can miss the first frame that is already off cooldown.
        // Even a sub-ULP residual must wake on a later clock tick, never spin through
        // all retries inside one scheduler callback. Admission rechecks readiness.
        var now = world.Events.Elapsed;
        world.Events.AddUnowned(MathF.Max(delay, MathF.BitIncrement(now) - now), () =>
        {
            if (pending.GetValueOrDefault(action.SourceSequence) != entry) return;
            pending.Remove(action.SourceSequence);
            var release = entry.Resolution;
            // A cast starts at unlock and still needs its own native completion. An instant
            // request without a matching commit must expire without spending resources.
            if (release == null && action.Step != PlayerActionStep.CastStarted)
                ManualActionSeat.Decline(action, "queued instant expired without release");
            else if (!origin.CanRelease)
                ManualActionSeat.Decline(action, "queued actor or damage window changed");
            else retry(next, release);
        });
        return true;
    }

    internal bool TryCommit(PlayerAction action)
    {
        if (action.Step != PlayerActionStep.Resolved || !Matches(action) || pending[action.SourceSequence].Resolution != null) return false;
        var entry = pending[action.SourceSequence];
        if (!entry.Slot.Origin.CanRelease)
        {
            pending.Remove(action.SourceSequence);
            return false;
        }
        // Reserve on commit so an abandoned press cannot suppress a valid replacement.
        foreach (var other in pending.Values)
        {
            if (other.Resolution == null || other.Slot != entry.Slot) continue;
            pending.Remove(action.SourceSequence);
            ManualActionSeat.Decline(action, "duplicate queued release");
            return false;
        }
        entry.Resolution = action;
        return true;
    }

    internal void Cancel(PlayerAction action)
    {
        if (Matches(action)) pending.Remove(action.SourceSequence);
    }

    internal void Clear() => pending.Clear();
}
