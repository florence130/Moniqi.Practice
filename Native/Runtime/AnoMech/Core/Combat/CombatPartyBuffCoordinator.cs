#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatPartyBuffObservation(CombatActorToken Source, CombatActorToken Target,
    uint StatusId, int Stacks, double Remaining, long Revision, bool HostileTarget);

public sealed record CombatPartyBuffWindow(uint StatusId, int Stacks, double Start, double End,
    CombatActorToken? Target, bool OwnSource = false);

public sealed class CombatPartyBuffCoordinator(Guid worldId, long generation,
    IReadOnlySet<uint> knownStatuses, IReadOnlySet<uint> enemyStatuses)
{
    private sealed record Key(CombatActorToken Source, CombatActorToken Target, uint StatusId);
    private sealed class Window(Key key, int stacks, long revision, double start, double end)
    {
        public readonly Key Key = key;
        public readonly int Stacks = stacks;
        public readonly long Revision = revision;
        public readonly double Start = start;
        public double End = end;
    }

    private readonly Dictionary<Key, Window> active = [];
    private readonly List<Window> history = [];
    private double observedAt = double.NegativeInfinity;
    public int RetainedWindows => history.Count;
    public long Revision { get; private set; }

    // The recipient must actually carry a ranged burst from this party member.
    internal static bool HasPhysicalRangedBurst(SimCharacter recipient, SimCharacter? source) =>
        source?.Proxy is { Exists: true } &&
        (recipient.FindStatus(1822, source.GameObjectId) != null ||     // Technical Finish
         recipient.FindStatus(2964, source.GameObjectId) != null ||     // Radiant Finale
         recipient.FindStatus(141, source.GameObjectId) != null);       // Battle Voice

    private bool Owned(CombatActorToken token) => token.WorldId == worldId && token.Generation == generation;

    public void Observe(double now, IReadOnlyList<CombatPartyBuffObservation> observations)
    {
        // Splitting a source tick at an event can return one ULP below its requested endpoint.
        if (double.IsFinite(now) && now < observedAt && Math.BitIncrement(now) == observedAt)
            now = observedAt;
        if (!double.IsFinite(now) || now < observedAt || observations.Count > 2048)
            throw new InvalidOperationException($"Invalid party-effect observation time or capacity: now={now:R}, previous={observedAt:R}, count={observations.Count}.");
        var wanted = new Dictionary<Key, CombatPartyBuffObservation>();
        foreach (var effect in observations)
        {
            if (!Owned(effect.Source) || !Owned(effect.Target))
                throw new InvalidOperationException("A party effect references another world generation.");
            if (!knownStatuses.Contains(effect.StatusId)) continue;
            if (!double.IsFinite(effect.Remaining) || effect.Remaining <= 0 || effect.Remaining > 86400 ||
                effect.Stacks < 0 || effect.Revision < 0)
                throw new InvalidOperationException("Invalid observed party-effect payload.");
            if (enemyStatuses.Contains(effect.StatusId) != effect.HostileTarget)
                throw new InvalidOperationException("The source effect scope does not match its native target.");
            if (!wanted.TryAdd(new(effect.Source, effect.Target, effect.StatusId), effect))
                throw new InvalidOperationException("A party-effect observation contains duplicate identities.");
        }
        var additions = wanted.Count(pair => !active.TryGetValue(pair.Key, out var prior) ||
            prior.End <= now || prior.Stacks != pair.Value.Stacks || prior.Revision != pair.Value.Revision ||
            Math.Abs(prior.End - (now + pair.Value.Remaining)) > .2);
        if (history.Count + additions > 16384)
            throw new InvalidOperationException("Retained party-effect snapshot capacity reached.");

        var changed = false;
        foreach (var (key, prior) in active.ToArray())
        {
            if (wanted.TryGetValue(key, out var current) && prior.End > now && prior.Stacks == current.Stacks &&
                prior.Revision == current.Revision && Math.Abs(prior.End - (now + current.Remaining)) <= .2)
                continue;
            prior.End = Math.Min(prior.End, now);
            active.Remove(key);
            changed = true;
        }
        foreach (var (key, current) in wanted)
        {
            if (active.ContainsKey(key)) continue;
            var window = new Window(key, current.Stacks, current.Revision, now, now + current.Remaining);
            active.Add(key, window);
            history.Add(window);
            changed = true;
        }
        observedAt = now;
        if (changed) Revision++;
    }

    public IReadOnlyList<CombatPartyBuffWindow> ForRecipient(CombatActorToken recipient, double modelTime)
    {
        if (!Owned(recipient) || !double.IsFinite(modelTime) || !double.IsFinite(observedAt))
            throw new InvalidOperationException("Party effects require an observed matching model clock.");
        var offset = modelTime - observedAt;
        return history.Where(window => window.End > window.Start &&
                (enemyStatuses.Contains(window.Key.StatusId) || window.Key.Target == recipient))
            .Select(window => new CombatPartyBuffWindow(window.Key.StatusId, window.Stacks,
                window.Start + offset, window.End + offset,
                enemyStatuses.Contains(window.Key.StatusId) ? window.Key.Target : null, window.Key.Source == recipient))
            .ToArray();
    }
}
