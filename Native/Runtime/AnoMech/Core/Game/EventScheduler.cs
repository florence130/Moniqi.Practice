using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace AnoMech.Core.Game;

public sealed class EventScheduler
{
    private readonly List<Entry> entries = new();
    private float elapsed;
    private long generation;
    private Scope? currentScope;

    public float Elapsed => elapsed;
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

        internal Scope(EventScheduler scheduler, long generation)
        {
            this.scheduler = scheduler;
            this.generation = generation;
        }

        public bool IsCancelled => disposed || generation != scheduler.generation;
        public bool IsEmpty => !scheduler.entries.Exists(entry => ReferenceEquals(entry.Owner, this));

        // Scope ownership follows scheduled callbacks and their follow-ups, without changing the clock.
        public void Run(Action action)
        {
            if (IsCancelled) return;
            var previous = scheduler.currentScope;
            scheduler.currentScope = this;
            try { action(); }
            finally { scheduler.currentScope = previous; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            scheduler.entries.RemoveAll(entry => ReferenceEquals(entry.Owner, this));
        }
    }

    public void Add(float offset, Action action, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Schedule(offset, action, currentScope, file, line);

    // Player/server timers belong to the run even when accepted inside a mechanic callback.
    public void AddUnowned(float offset, Action action, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Schedule(offset, action, null, file, line);

    private void Schedule(float offset, Action action, Scope? owner, string file, int line)
    {
        if (owner?.IsCancelled == true) return;
        var time = elapsed + MathF.Max(0f, offset);
        var index = entries.FindIndex(e => e.Time > time);
        var entry = new Entry(time, action, $"{Path.GetFileName(file)}:{line}", owner);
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

    public void Clear()
    {
        entries.Clear();
        elapsed = 0f;
        generation++;
    }

    private readonly record struct Entry(float Time, Action Action, string Source, Scope? Owner);
}
