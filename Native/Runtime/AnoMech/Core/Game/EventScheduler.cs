using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

public sealed class EventScheduler
{
    private readonly List<Entry> entries = new();
    private float elapsed;
    private double preparationSeconds;
    private long generation;
    private Scope? currentScope;

    public float Elapsed => elapsed;
    // Lifetime and readiness checks can span the pull without moving the encounter origin.
    internal double CombatElapsed => preparationSeconds + elapsed;
    internal Scope? CurrentScope => currentScope;
    public bool IsEmpty => entries.Count == 0;
    public float LastDue => entries.Count == 0 ? elapsed : entries[^1].Time;

    public void Advance(float seconds) => elapsed += MathF.Max(0f, seconds);

    public T FromRunStart<T>(Func<T> schedule)
    {
        var now = elapsed;
        elapsed = 0f;
        try { return schedule(); }
        finally { elapsed = now; }
    }

    public Scope CreateScope() => new(this, generation);

    public sealed class Scope : IDisposable
    {
        private readonly EventScheduler scheduler;
        private readonly long generation;
        private bool disposed;
        private List<ISimObject>? ownedObjects;

        // Opt in only for phases whose actors have the same lifetime as their callbacks.
        // Job pets, players and run-level services never enter this list.
        internal void OwnMechanicObjects() => ownedObjects ??= [];
        internal void Track(ISimObject actor)
        {
            if (!IsCancelled && actor is SimEnemy { SpawnConfig: { IsHostile: true, PetOwnership: null } }
                or SimEventObject or SimTether)
                ownedObjects?.Add(actor);
        }

        internal Scope(EventScheduler scheduler, long generation)
        {
            this.scheduler = scheduler;
            this.generation = generation;
        }

        public bool IsCancelled => disposed || generation != scheduler.generation;
        public bool IsEmpty => !scheduler.entries.Exists(entry => ReferenceEquals(entry.Owner, this));

        // Scope ownership follows scheduled callbacks and their follow-ups, without changing the clock.
        public void Run(Action action) => Run(action, static callback => callback());

        internal void Run<T>(T state, Action<T> action)
        {
            if (IsCancelled) return;
            var previous = scheduler.currentScope;
            scheduler.currentScope = this;
            try { action(state); }
            finally { scheduler.currentScope = previous; }
        }

        internal void CancelPending() => scheduler.entries.RemoveAll(entry =>
        {
            if (!ReferenceEquals(entry.Owner, this)) return false;
            entry.Release?.Invoke();
            return true;
        });

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            CancelPending();
            if (ownedObjects == null) return;
            for (int i = ownedObjects.Count - 1; i >= 0; --i)
                if (ownedObjects[i].IsActive) ownedObjects[i].Despawn();
            ownedObjects.Clear();
        }
    }

    public void Add(float offset, Action action, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Schedule(offset, action, currentScope, file, line);

    // Player/server timers belong to the run even when accepted inside a mechanic callback.
    public void AddUnowned(float offset, Action action, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Schedule(offset, action, null, file, line);

    // Release removes a reservation from its owner's forecast. It must not schedule more events.
    internal void AddTracked(float offset, Action action, Action release, string file, int line) =>
        Schedule(offset, action, currentScope, file, line, release);

    private void Schedule(float offset, Action action, Scope? owner, string file, int line, Action? release = null)
    {
        if (owner?.IsCancelled == true)
        {
            release?.Invoke();
            return;
        }
        var time = elapsed + MathF.Max(0f, offset);
        var index = entries.FindIndex(e => e.Time > time);
        var entry = new Entry(time, action, $"{Path.GetFileName(file)}:{line}", owner, release);
        if (index < 0) entries.Add(entry);
        else entries.Insert(index, entry);
    }

    public void Tick(float deltaSeconds)
    {
        elapsed += deltaSeconds;
        while (entries.Count > 0 && entries[0].Time <= elapsed)
        {
            var due = entries[0];
            entries.RemoveAt(0);
            due.Release?.Invoke();
            if (due.Owner?.IsCancelled == true) continue;
            Plugin.Log.Verbose($"[EventScheduler] fired {due.Source} (due {due.Time:F2})");
            var previous = currentScope;
            // Unowned callbacks must not inherit the owner of a reentrant Tick.
            currentScope = due.Owner;
            try { due.Action(); }
            catch (Exception e)
            {
                DiagnosticLog.Warn($"[EventScheduler] Scheduled action at t={due.Time:F2} ({due.Source}) threw and was skipped: {e}");
            }
            finally { currentScope = previous; }
        }
    }

    // Before the scenario has scheduled anything, only preparation timers exist.
    // Keep their residual delay across Start without advancing the encounter clock.
    internal void TickPreparation(float deltaSeconds)
    {
        preparationSeconds += deltaSeconds;
        if (entries.Count == 0) return;
        for (var i = 0; i < entries.Count; ++i)
            entries[i] = entries[i] with { Time = entries[i].Time - deltaSeconds };
        Tick(0);
    }

    public void Clear()
    {
        foreach (var entry in entries) entry.Release?.Invoke();
        entries.Clear();
        elapsed = 0f;
        preparationSeconds = 0;
        generation++;
    }

    private readonly record struct Entry(float Time, Action Action, string Source, Scope? Owner, Action? Release);
}
