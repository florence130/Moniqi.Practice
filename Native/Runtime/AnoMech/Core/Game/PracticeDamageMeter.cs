using System;
using System.Collections.Generic;
using System.Linq;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Game;

// One row per party seat. A limit break has its own row even when the user casts it.
internal sealed class PracticeDamageMeter
{
    private readonly Dictionary<int, DamageMeterRow> rows = new();
    private readonly long[] phaseDamage = new long[8];
    internal PullStatistics? Pull { get; set; }
    internal PracticeActJournal Act { get; } = new();
    internal bool Finished => finished;
    private float? first;
    private float last;
    private bool finished;
    private string phase = "";

    public void Reset()
    {
        Act.Reset();
        Array.Clear(phaseDamage); rows.Clear(); first = null; last = 0; finished = false; phase = "";
    }

    public void BeginPhase(string name)
    {
        if (name == phase) return;
        // The ACT clock and party totals belong to the pull. Encounter targeting uses only this phase.
        Array.Clear(phaseDamage);
        phase = name;
        Pull?.Phase(name);
    }

    public void Add(int role, int job, bool player, bool limitBreak, uint damage, float time, uint action = 0, uint target = 0)
    {
        if (finished || damage == 0 || role is < 0 or > 7) return;
        Pull?.Hit(role, job, limitBreak, damage, time, action, target);
        if (!limitBreak) phaseDamage[role] += damage;
        var key = limitBreak ? 8 : role;
        if (!rows.TryGetValue(key, out var row))
            rows[key] = row = new() { role = key, job = limitBreak ? 0 : job, player = !limitBreak && player };
        first ??= time;
        last = time;
        row.damage += damage;
        Act.Damage(key, job, target, action, damage, time);
        if (target != 0)
            DiagnosticLog.Debug($"[PartyHit] seat={key} job={job} action={action} target={target:X8} damage={damage}");
    }

    public long DamageForSeat(int role) => role is >= 0 and < 8 ? phaseDamage[role] : 0;

    public void Finish()
    {
        finished = true;
        Act.Finish();
    }
    public DamageMeterSnapshot Capture(float now) => new() { phase = phase, finished = finished,
        seconds = first.HasValue ? Math.Max(0, (finished ? last : now) - first.Value) : 0,
        rows = rows.Values.OrderByDescending(r => r.damage).ThenBy(r => r.role).Select(r => r.Copy()).ToArray() };
}
