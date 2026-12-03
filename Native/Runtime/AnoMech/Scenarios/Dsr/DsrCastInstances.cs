using System.Collections.Generic;
using System.Linq;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrCastInstances<T>
{
    private sealed record Entry(string Source, int Action, T Actor);
    private readonly Dictionary<int, Entry> active = new();
    private readonly Dictionary<int, Entry> finished = new();
    public void Begin(Cue cue, T actor)
    {
        if (cue.CastInstanceId > 0) { finished.Remove(cue.CastInstanceId); active[cue.CastInstanceId] = new(cue.ActorKey, cue.ActionId, actor); }
    }
    public bool Complete(Cue cue)
    {
        if (cue.Kind != "CastEnd" || cue.CastInstanceId <= 0) return false;
        if (!active.TryGetValue(cue.CastInstanceId, out var entry) && !finished.TryGetValue(cue.CastInstanceId, out entry)) return false;
        if (entry.Source != cue.ActorKey || entry.Action != cue.ActionId) return false;
        active.Remove(cue.CastInstanceId);
        finished[cue.CastInstanceId] = entry;
        return true;
    }
    public IReadOnlyList<T> Cancel(string source)
    {
        var matches = active.Where(pair => pair.Value.Source == source).ToArray();
        foreach (var match in matches) { active.Remove(match.Key); finished[match.Key] = match.Value; }
        return matches.Select(match => match.Value.Actor).Distinct().ToArray();
    }
    public void Clear() { active.Clear(); finished.Clear(); }
}
