#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.Player;

// Only issued native sequences enter here. Repeated keyboard attempts have no sequence.
// A second issued action must not overwrite the first action's response.
internal sealed class ManualActionQueue
{
    internal readonly record struct Retry(string Key, uint ActionId, SimCharacter Target, int Attempts);

    // A raise must stay bound to the same death, even if the actor dies again before unlock.
    private readonly record struct QueuedActor(SimCharacter Actor, IBattleCharaProxy Proxy, uint EntityId,
        ulong GameObjectId, long LifeRevision, bool Dead)
    {
        internal static QueuedActor? Capture(SimCharacter actor, bool dead = false) =>
            actor.IsActive && actor.Dead == dead && actor.Proxy is { Exists: true } proxy
                ? new(actor, proxy, proxy.EntityId, proxy.GameObjectId.Id, actor.LifeRevision, dead) : null;

        internal bool IsCurrent => Actor.IsActive && Actor.Dead == Dead && Actor.LifeRevision == LifeRevision &&
            ReferenceEquals(Actor.Proxy, Proxy) && Proxy.Exists && Proxy.EntityId == EntityId && Proxy.GameObjectId.Id == GameObjectId;
    }

    private readonly record struct Slot(DamageEventContext Context, QueuedActor Source, QueuedActor Target,
        uint ResolvedAction, System.Numerics.Vector3? Ground);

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
        delay = wait + .001f;
        return true;
    }

    internal bool Hold(SimWorld world, PlayerAction action, SimCharacter source, SimCharacter target,
        CombatJobModelAction skill, Retry? previous, Action<Retry, PlayerAction?> retry)
    {
        if (source.ResurrectionActionLocked || !TryDelay(skill, out var delay) || previous is { } prior && (prior.Attempts >= 3 || delay > .05f) ||
            action.Step is not (PlayerActionStep.Resolved or PlayerActionStep.CastStarted) || action.SourceSequence == 0 ||
            QueuedActor.Capture(source) is not { } caster || QueuedActor.Capture(target, skill.Resurrection) is not { } recipient) return false;
        var context = world.DamageContext;
        var entry = new Entry(action, new(context, caster, recipient, skill.ActionId, action.GroundPosition));
        if (!pending.TryAdd(action.SourceSequence, entry)) return Matches(action);
        var next = new Retry(skill.Key, skill.ActionId, target, (previous?.Attempts ?? 0) + 1);

        world.Events.AddUnowned(delay, () =>
        {
            if (pending.GetValueOrDefault(action.SourceSequence) != entry) return;
            pending.Remove(action.SourceSequence);
            var release = entry.Resolution;
            // A cast starts at unlock and still needs its own native completion. An instant
            // request without a matching commit must expire without spending resources.
            if (release == null && action.Step != PlayerActionStep.CastStarted)
                ManualActionSeat.Decline(action, "queued instant expired without release");
            else if (world.DamageContext != context || !caster.IsCurrent || !recipient.IsCurrent || source.ActionsLocked)
                ManualActionSeat.Decline(action, "queued actor or damage window changed");
            else retry(next, release);
        });
        return true;
    }

    internal bool TryCommit(PlayerAction action)
    {
        if (action.Step != PlayerActionStep.Resolved || !Matches(action) || pending[action.SourceSequence].Resolution != null) return false;
        var entry = pending[action.SourceSequence];
        if (entry.Slot.Source.Actor.ResurrectionActionLocked || !entry.Slot.Source.IsCurrent)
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
