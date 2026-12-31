#nullable enable
using System;

namespace AnoMech.Core.Combat;

internal sealed class CombatInputDecisionClock
{
    private float nextDecision;

    internal void Wake(float now) => nextDecision = Math.Min(nextDecision, now);

    internal bool Due(float now)
    {
        if (now + 1e-4f < nextDecision) return false;
        nextDecision = now + CombatAutomaticInput.DecisionInterval;
        return true;
    }

    // When the client can already name the end of its GCD, check again on that frame.
    // The usual action admission still decides whether the button can be pressed.
    internal void ObserveRecovery(float now, double? remaining)
    {
        if (remaining is > 0 and < .25)
            nextDecision = Math.Min(nextDecision, now + (remaining.Value <= CombatAutomaticInput.DecisionInterval
                ? (float)remaining.Value : CombatAutomaticInput.PendingInputRetry));
    }
}

public sealed class CombatAutomaticInput
{
    internal static bool ControlsReady(bool casting, bool queued, float animationLock, bool timedCast, bool groundTargeting)
        => !casting && !queued && float.IsFinite(animationLock) && animationLock <= 0 && !timedCast && !groundTargeting;

    internal const float DecisionInterval = .1f;
    internal const double ModelBatchSeconds = .1;
    internal const float PendingInputRetry = 1f / 30;
    private readonly CombatInputDecisionClock clock = new();
    private bool wasReady;
    public string? Failure { get; private set; }
    public int Accepted { get; private set; }

    public void ObserveRecovery(float now, double? remaining) => clock.ObserveRecovery(now, remaining);

    public void Tick(float now, bool ready, Func<(bool Accepted, ushort Before, ushort After)?> submit)
    {
        if (ready && !wasReady) clock.Wake(now);
        wasReady = ready;
        if (!ready || Failure != null || !clock.Due(now)) return;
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
