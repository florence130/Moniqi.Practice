#nullable enable
using System;
using AnoMech.Core.Native.Implementations;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

internal sealed class PracticeJobPreparationCommand(
    Func<bool> eligible,
    Func<PracticeWeaponPreparationStatus> poll,
    Action commit,
    Action cancel,
    Func<string> snapshot)
{
    private ControlOutcome? terminal;

    internal ControlOutcome? Tick()
    {
        if (terminal != null) return terminal;
        try
        {
            if (!eligible()) return Stop("The ready local world or native input changed before the practice job commit.");
            var state = poll();
            if (state.State == "pending") return null;
            if (state.State != "ready") return Stop(state.Reason);
            commit();
            return terminal = new(true, snapshot());
        }
        catch (Exception error) { return Stop(error.GetType().Name + ": " + error.Message); }
    }

    internal void Cancel()
    {
        if (terminal != null) return;
        Stop("Practice job preparation was cancelled before a confirmed commit.");
    }

    private ControlOutcome Stop(string reason)
    {
        terminal = new(false, reason);
        cancel();
        return terminal;
    }
}
