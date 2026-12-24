using System;
using System.Numerics;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Scenarios.ActionLab;

namespace AnoMech.Windows;

// A button sampled on a draw frame belongs to this pull only. Dispatch before
// the next simulation step, so the last visible fraction of a cast is playable.
internal sealed class ActionLabInput
{
    private readonly record struct Intent(ActionLabScenario Run, long Revision, float At, long Ticks, ActionButton Button);
    private Intent? pending;
    internal void Clear() => pending = null;

    internal static bool Enabled(Game game, bool busy) => !busy && game.Mode == SessionMode.Local &&
        game.Zone == ActionLabZone.Instance && game.ZoneReady && !game.Paused && game.Opening == null &&
        game.EncounterScenePlaying?.Invoke() != true && game.ActiveScenario is ActionLabScenario { Ready: true };

    internal void Offer(Game game, long revision, bool busy, ActionButton button, long ticks)
    {
        if (!Enabled(game, busy) || game.ActiveScenario is not ActionLabScenario run) return;
        if (pending is { } first && first.Run == run && first.Revision == revision &&
            (first.Button == ActionButton.Step || button is ActionButton.Light or ActionButton.Heavy)) return;
        pending = new(run, revision, run.Now, ticks, button);
    }

    internal ActionResponse? Dispatch(Game game, long revision, bool busy, long ticks)
    {
        var action = pending;
        Clear();
        if (action is not { } press || press.Revision != revision || game.ActiveScenario != press.Run ||
            !Enabled(game, busy) || ticks - press.Ticks is < 0 or > 250 || press.Run.Now - press.At is < 0 or > .25f)
            return null;
        return press.Run.Press(press.Button);
    }

    internal static Vector3? Floor(Vector3 point) =>
        float.IsFinite(point.X) && float.IsFinite(point.Z) && MathF.Abs(point.Y) <= 1.5f &&
        point.X * point.X + point.Z * point.Z <= 21 * 21 ? point with { Y = 0 } : null;
}
