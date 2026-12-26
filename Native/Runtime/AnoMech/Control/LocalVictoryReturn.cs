#nullable enable
using AnoMech.Core.Game;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Top;

namespace AnoMech.Control;

// Only a successful local full-duty start through the controller owns the return.
internal sealed class LocalVictoryReturn
{
    private object? owner;
    private long? victorySince;

    internal void Start(object? run, SessionMode? mode, string action, string? duty, string? phase)
    {
        victorySince = null;
        owner = action == "start" && mode == SessionMode.Local && (duty, phase) is
            ("dragonsong", nameof(DragonsongP1KnightsScenario)) or ("fru", nameof(FruEncounterScenario)) or
            ("top", TopControlDuty.StackChasesFire or TopControlDuty.FireChasesStack) or ("umad", nameof(Scenarios.Umad.UmadRun)) ? run : null;
    }

    internal bool Owns(object? run, SessionMode? mode) => owner != null && ReferenceEquals(owner, run) && mode == SessionMode.Local;

    internal bool Due(object? run, SessionMode? mode, bool complete, bool playing, bool busy, long now)
    {
        if (owner == null) return false;
        if (!Owns(run, mode))
        {
            owner = null;
            return false;
        }
        if (!complete || playing || busy)
        {
            victorySince = null;
            return false;
        }
        victorySince ??= now;
        if (now - victorySince.Value < 8000) return false;
        owner = null;
        return true;
    }
}
