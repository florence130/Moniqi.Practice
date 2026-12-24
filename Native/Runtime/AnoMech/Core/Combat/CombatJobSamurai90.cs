#nullable enable
using System;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal static float? SamuraiDamageReduction90(ushort status) =>
        status is 3853 or 3854 ? .10f : null;

    private bool SamuraiRecovery90 => job == "SAM" && profile.Level == 90 &&
        transport is OwnedWorldCombatTransport { JobSync: CombatJobSync.Level90Item635V1 };

    private (Vector3 Position, double Started)? meditation;
    private double cancelMeditationUntil = double.NegativeInfinity;

    internal CombatJobModelAction? PrepareMeditation(double secondsStill)
    {
        if (!SamuraiRecovery90 || !(secondsStill > 3.7) || !SourceCanAct || AwaitingInputResponse ||
            Resource("IN_COMBAT") == 0 || Resource("MEDITATE") > 0 ||
            Resource("KENKI") >= 100 && Resource("MEDITATION") >= 3) return null;
        return Actions(7497).FirstOrDefault(a => a.Key == "MEDITATE" && a.Ready && a.ComboReady);
    }

    private void ObserveSamuraiAction(string sequence)
    {
        if (inputActions.TryGetValue(sequence, out var action) && action == "MEDITATE" &&
            transport.TryRead(source, out var actor, out _) && actor is { Alive: true })
        {
            meditation = (actor.Position, snapshot.GetProperty("time").GetDouble());
            cancelMeditationUntil = double.NegativeInfinity;
        }
        else if (meditation != null) CancelMeditation();
    }

    private void CancelMeditation()
    {
        if (meditation is not { } channel) return;
        // A movement frame may precede the source's 0.62s application.
        cancelMeditationUntil = Math.Max(channel.Started + 1, snapshot.GetProperty("time").GetDouble());
        meditation = null;
    }

    private bool StillMeditating()
    {
        if (meditation is not { } channel) return false;
        if (transport.TryRead(source, out var actor, out _) && actor is { Alive: true } &&
            actor.Position == channel.Position &&
            (snapshot.GetProperty("time").GetDouble() - channel.Started < 1 || Resource("MEDITATE") > 0))
            return true;
        CancelMeditation();
        return false;
    }
}
