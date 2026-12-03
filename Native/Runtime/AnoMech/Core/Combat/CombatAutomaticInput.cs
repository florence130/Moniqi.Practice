#nullable enable
using System;

namespace AnoMech.Core.Combat;

public sealed class CombatAutomaticInput
{
    internal static bool ControlsReady(bool casting, bool queued, float animationLock, bool timedCast, bool groundTargeting)
        => !casting && !queued && float.IsFinite(animationLock) && animationLock <= 0 && !timedCast && !groundTargeting;

    private float nextDecision;
    public string? Failure { get; private set; }
    public int Accepted { get; private set; }

    public void Tick(float now, bool ready, Func<(bool Accepted, ushort Before, ushort After)?> submit)
    {
        if (!ready || Failure != null || now < nextDecision) return;
        nextDecision = now + .1f;
        try
        {
            if (submit() is not { } input) return;
            if (input.Accepted && input.Before != input.After) Accepted++;
            else if (input.Accepted || input.Before != input.After)
                Failure = "Native automatic input has an uncertain request identity; automatic input stopped.";
        }
        catch (Exception error) { Failure = "Automatic input stopped: " + error.Message; }
    }
}
