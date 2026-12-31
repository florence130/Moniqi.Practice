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
    internal readonly record struct Retry(string Key, uint ActionId, SimCharacter Target,
        Vector3? Ground, double Deadline, double QueuedAt, float InitialDelay);

    private readonly record struct Slot(ManualActionOrigin Origin, uint ResolvedAction, Vector3? Ground);

    private sealed class Entry(PlayerAction input, Slot slot)
    {
        internal readonly PlayerAction Input = input;
        internal Slot Slot = slot;
        internal PlayerAction? Resolution;
    }
    private readonly Dictionary<ushort, Entry> pending = [];
    internal bool HasPending => pending.Count != 0;
    internal bool HasCommittedRelease(uint action, ulong target, bool selfOnly)
    {
        foreach (var entry in pending.Values)
            if (entry.Resolution != null && entry.Slot.ResolvedAction == action && entry.Slot.Ground == null &&
                entry.Slot.Origin is { CanRelease: true } origin &&
                (selfOnly ? ReferenceEquals(origin.Source.Actor, origin.Target.Actor) :
                    !PlayerTargeting.MissingSelection(target) &&
                    (target == origin.Target.GameObjectId || target == origin.Target.EntityId)))
                return true;
        return false;
    }
    internal bool Contains(ushort sequence) => pending.ContainsKey(sequence);
    internal bool Matches(PlayerAction action) => pending.TryGetValue(action.SourceSequence, out var entry) &&
        ManualActionSeat.SameRequest(entry.Input, action);

    internal static bool TryDelay(CombatJobModelAction skill, out float delay)
    {
        delay = 0;
        if (skill.Ready || skill.ResolvedKey != skill.Key || skill.Kind == "limitbreak" ||
            skill.Availability.ValueKind != JsonValueKind.Object ||
            !skill.Availability.TryGetProperty("timeTillAvailable", out var time) || !time.TryGetSingle(out var wait) ||
            wait is not (> 0 and <= .7f)) return false;
        // Only a charged button waiting on the previous action's lock can use
        // the full lock window. A secondary charge can hide a rolling primary CD.
        if (wait > .5f && (skill.SecondaryCooldownKey != null ||
            !skill.Availability.TryGetProperty("stacksAvailable", out var stacks) ||
            !stacks.TryGetInt32(out var available) || available <= 0)) return false;
        var reasons = skill.Availability.GetProperty("status").GetProperty("unavailableReasons");
        if (reasons.GetArrayLength() == 0) return false;
        foreach (var reason in reasons.EnumerateArray())
            if (!reason.ValueEquals("blocked by CD, animation lock or caster tax") &&
                (wait > .5f || !reason.ValueEquals("blocked by secondary CD"))) return false;
        delay = wait;
        return true;
    }

    internal bool Hold(SimWorld world, PlayerAction action, SimCharacter source, SimCharacter target,
        CombatJobModelAction skill, Retry? previous, Action<Retry, PlayerAction?> retry)
    {
        if (source.ResurrectionActionLocked || !TryDelay(skill, out var delay) ||
            action.Step is not (PlayerActionStep.Resolved or PlayerActionStep.CastStarted) || action.SourceSequence == 0 ||
            ManualActionOrigin.Capture(world, source, target, skill.Resurrection) is not { } origin) return false;
        // The native release and model clocks can straddle several frames.
        // A retry cannot extend the first press's deadline or wait out a new recast.
        var now = world.Events.Elapsed;
        var combatNow = world.Events.CombatElapsed;
        var deadline = previous?.Deadline ?? combatNow + delay + .15;
        // A short residual lock can wake once per frame. A frame-count limit
        // drops the same committed input sooner on faster clients. The original
        // deadline bounds retries, and each wake advances the scheduler clock.
        // Compare on the same float timeline as EventScheduler.Schedule. Remove
        // preparation time from the absolute deadline without rounding it on each retry.
        var offset = MathF.Max(delay, MathF.BitIncrement(now) - now);
        if (now + offset > (float)(deadline - (combatNow - now))) return false;
        var entry = new Entry(action, new(origin, skill.ActionId, action.GroundPosition));
        if (!pending.TryAdd(action.SourceSequence, entry)) return Matches(action);
        var next = previous ?? new Retry(skill.Key, skill.ActionId, target, action.GroundPosition, deadline, combatNow, delay);

        // A fixed margin can miss the first frame that is already off cooldown.
        // Even a sub-ULP residual must wake on a later clock tick, never spin
        // inside one scheduler callback. Admission rechecks readiness.
        world.Events.AddUnowned(offset, () =>
        {
            if (pending.GetValueOrDefault(action.SourceSequence) != entry) return;
            pending.Remove(action.SourceSequence);
            var release = entry.Resolution;
            // A cast starts at unlock and still needs its own native completion. An instant
            // request without a matching commit must expire without spending resources.
            if (release == null && action.Step != PlayerActionStep.CastStarted)
                ManualActionSeat.Decline(action, "queued instant expired without release");
            else if (!entry.Slot.Origin.CanRelease)
                ManualActionSeat.Decline(action, "queued actor or damage window changed");
            else retry(next, release);
        });
        return true;
    }

    internal bool TryCommit(PlayerAction action)
    {
        if (action.Step != PlayerActionStep.Resolved || !Matches(action)) return false;
        var entry = pending[action.SourceSequence];
        if (!entry.Slot.Origin.CanRelease)
        {
            pending.Remove(action.SourceSequence);
            return false;
        }
        if (entry.Resolution != null) return true;
        // A duplicate native receipt is owned here. Only the first committed
        // request can fire, and its timer and response address stay intact.
        foreach (var other in pending.Values)
        {
            if (other.Resolution == null || other.Slot != entry.Slot) continue;
            pending.Remove(action.SourceSequence);
            return true;
        }
        entry.Resolution = action;
        return true;
    }

    internal void Cancel(PlayerAction action)
    {
        if (Matches(action)) pending.Remove(action.SourceSequence);
    }

    internal void EnterEncounter()
    {
        foreach (var entry in pending.Values)
            entry.Slot = entry.Slot with { Origin = entry.Slot.Origin.EnterEncounter() };
    }

    internal void Clear() => pending.Clear();
}
