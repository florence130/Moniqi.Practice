#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Game;

// Framework-thread producer. Only detached pages cross the control pipe. A restart can happen
// between two polls, so let a reader finish the preceding pull before it takes the new one.
internal sealed class PracticeActJournal
{
    internal const int Capacity = PracticeActPage.RetainedHits;
    private sealed class Pull(int zone, SessionMode mode)
    {
        internal readonly SessionMode Mode = mode;
        internal int Sent;
        internal readonly PracticeActPage State = new() { pull = Guid.NewGuid().ToString("N"), zone = zone, jobs = new int[8] };
        internal readonly List<PracticeActHit> Hits = [];
        internal readonly Dictionary<uint, int> Enemies = [];
        internal readonly Dictionary<uint, string> Skills = [];
    }

    private readonly object gate = new();
    private Pull? current, previous;

    internal void Reset()
    {
        lock (gate)
        {
            if (current != null)
            {
                current.State.ended = true;
                previous = current;
            }
            current = null;
        }
    }

    internal void Start(int zone, int[] jobs, int self, SessionMode mode = SessionMode.Local)
    {
        lock (gate)
        {
            current = new(zone, mode);
            current.State.self = self;
            Array.Copy(jobs, current.State.jobs, Math.Min(jobs.Length, 8));
        }
    }

    internal void Finish()
    {
        lock (gate) if (current != null) current.State.ended = true;
    }

    internal void Damage(int seat, int job, uint enemy, uint action, uint amount, float time) =>
        Record(seat, job, -1, enemy, action, amount, time);

    internal void Heal(int seat, int job, int recipient, uint action, uint effective, float time)
    {
        if (recipient is >= 0 and < 8 && seat is >= 0 and < 8)
            Record(seat, job, recipient, 0, action, effective, time);
    }

    private void Record(int seat, int job, int target, uint enemy, uint action, uint amount, float time)
    {
        if (seat is < 0 or > 8 || amount == 0 || !float.IsFinite(time) || time < 0 || time > 86400) return;
        // Only the simulation thread replaces current or calls native data. Never ask the game
        // for an action name from the pipe worker or hold the journal lock during that lookup.
        if (current is not { State.ended: false, Mode: not SessionMode.Peer } pull) return;
        if (target < 0 && !pull.Enemies.TryGetValue(enemy, out target))
            pull.Enemies[enemy] = target = -1 - pull.Enemies.Count;
        Append(pull, seat, job, target, action, amount, (int)Math.Round(time * 1000d));
    }

    private void Append(Pull pull, int seat, int job, int target, uint action, uint amount, int ms)
    {
        if (!pull.Skills.TryGetValue(action, out var skill))
        {
            try { skill = action == 0 ? "" : Natives.Data?.ActionName(action) ?? ""; }
            catch (Exception) { skill = ""; }
            skill = skill.Length <= 40 && !System.Linq.Enumerable.Any(skill, char.IsControl) ? skill : "";
            if (pull.Skills.Count < 4096) pull.Skills[action] = skill;
        }
        var hit = new PracticeActHit { ms = ms, seat = seat,
            target = target, action = action, amount = amount, skill = skill };
        lock (gate)
        {
            var state = pull.State;
            if (seat < 8 && state.jobs[seat] == 0) state.jobs[seat] = job;
            if (target < 0) state.damage += amount;
            else state.healed += amount;
            if (state.count < Capacity) pull.Hits.Add(hit);
            else pull.Hits[state.count % Capacity] = hit;
            state.count++;
        }
    }

    // Room send and receive run on the framework thread. An ACT reconnect only reads
    // the local journal and never asks peers to replay or to settle an action again.
    internal bool HasRoomHits => current is { Mode: SessionMode.Host } p && p.Sent < p.State.count;

    internal RoomPracticeBatch? DrainRoom()
    {
        if (!HasRoomHits || current is not { } p) return null;
        int first = Math.Max(p.Sent, p.State.count - Capacity);
        var rows = new RoomPracticeHit[Math.Min(PracticeActPage.PageSize, p.State.count - first)];
        for (int i = 0; i < rows.Length; ++i)
        {
            var h = p.Hits[(first + i) % Capacity];
            rows[i] = new(h.ms, h.seat, h.seat == 8 ? 0 : p.State.jobs[h.seat], h.target, h.action, h.amount);
        }
        p.Sent = first + rows.Length;
        return new(first, rows);
    }

    internal void ImportRoom(RoomPracticeBatch batch)
    {
        if (current is not { Mode: SessionMode.Peer, State.ended: false } p ||
            batch.Hits is not { Length: > 0 and <= PracticeActPage.PageSize } rows || batch.First < 0 ||
            batch.First > 10000000 || batch.First + rows.Length <= p.Sent ||
            Array.Exists(rows, h => h.Seat is < 0 or > 8 || h.Job is < 0 or > 255 || h.Amount == 0 ||
                h.Target is < -1000000 or > 7 || h.Ms is < 0 or > 86400000 || h.Seat == 8 && h.Target >= 0)) return;
        if (batch.First > p.Sent)
            lock (gate) p.State.lost += batch.First - p.Sent;
        for (int i = Math.Max(0, p.Sent - batch.First); i < rows.Length; ++i)
        {
            var h = rows[i];
            Append(p, h.Seat, h.Job, h.Target, h.Action, h.Amount, h.Ms);
        }
        p.Sent = batch.First + rows.Length;
    }

    internal PracticeActPage? Read(string? cursor, int next)
    {
        lock (gate)
        {
            var pull = previous != null && cursor == previous.State.pull && (current == null || next < previous.State.count)
                ? previous : current;
            if (pull == null || pull.State.ended && cursor != pull.State.pull) return null;
            var page = pull.State.Copy();
            if (cursor != page.pull || next < 0 || next > page.count) next = 0;
            page.first = Math.Max(next, page.count - Capacity);
            page.hits = new PracticeActHit[Math.Min(PracticeActPage.PageSize, page.count - page.first)];
            for (var i = 0; i < page.hits.Length; i++)
                page.hits[i] = pull.Hits[(page.first + i) % Capacity].Copy();
            return page;
        }
    }
}
