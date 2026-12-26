using System;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

internal static class PullCountdown
{
    internal const int Seconds = 15;
    internal const int Minimum = 5, Maximum = 30;
    internal static int Clamp(int seconds) => Math.Clamp(seconds, Minimum, Maximum);
    internal static int Duration(SimWorld world) => world != null && Plugin.Game?.World == world &&
        Plugin.Game.LastRun is { Interactive: true, Ended: false } run ? run.OpeningSeconds : Seconds;

    internal static float FrameStep(Game game, float frame, float cap) =>
        game.Mode == SessionMode.Local && !game.Paused && game.ActiveScenario != null &&
        game.LastRun is { Ended: false, OpeningCountdownDue: float due }
            ? OpeningStep(frame, cap, due - game.Events.Elapsed, game.ClockRate)
            : Math.Min(frame, cap);

    // Recover loading time only up to the pull boundary. Combat keeps the normal stall guard.
    internal static float OpeningStep(float frame, float cap, float remaining, float speed) =>
        speed > 0 && float.IsFinite(speed) && remaining > 0
            ? Math.Min(frame, Math.Max(cap, remaining / speed)) : Math.Min(frame, cap);

    internal static int DisplaySeconds(float remaining) =>
        remaining > 0 && remaining <= Maximum ? (int)MathF.Ceiling(remaining) : 0;

    internal sealed class Cues
    {
        private object? run;
        private int last;
        internal int Observe(object? session, float? remaining)
        {
            if (!ReferenceEquals(run, session) || remaining == null)
            {
                run = session;
                last = Maximum + 1;
            }
            if (session == null || !remaining.HasValue || !float.IsFinite(remaining.Value) || remaining > Maximum) return -1;
            int value = DisplaySeconds(remaining.Value);
            if (value >= last) return -1;
            bool observed = last <= Maximum;
            last = value;
            if (value == 0 && (!observed || remaining < -1.5f)) return -1;
            return !observed || value is 10 or <= 5 ? value : -1;
        }
    }

    private static readonly Cues Boundaries = new();

    internal static float? Remaining(Game game)
    {
        if (game.Opening is { } opening) return opening.Remaining;
        if (game.ActiveScenario == null || game.LastRun is not { Ended: false, Paused: false } session) return null;
        if (session.Interactive && !session.Scenario.IncludesPullCountdown)
            return game.Events.Elapsed < 1.5f ? -game.Events.Elapsed : null; // Carry zero across the handoff.
        return session.Mode == SessionMode.Peer ? Plugin.Multiplayer?.PeerCountdownRemaining()
            : session.OpeningCountdownDue - game.Events.Elapsed;
    }

    internal static void Tick()
    {
        var game = Plugin.Game;
        var owner = game.Opening?.Parameters.Scenario ?? game.ActiveScenario;
        var remaining = Remaining(game);
        Natives.PullCountdown?.Tick(owner, remaining, Boundaries.Observe(owner, remaining));
    }

    internal static void Stop()
    {
        Boundaries.Observe(null, null);
        Natives.PullCountdown?.Stop();
    }

    internal static bool PlayerInitiated(SimWorld world) =>
        ReferenceEquals(Plugin.Game?.World, world) && Plugin.Game.LastRun is { Interactive: true, Ended: false };

    internal static void OnAttack(SimWorld world, Action pull)
    {
        if (!PlayerInitiated(world) || Plugin.Game.LastRun is not { OpeningCountdownDue: not null } session) return;
        var scope = world.Events.CurrentScope;
        session.AttackPull = () =>
        {
            session.AttackPull = null;
            session.OpeningCountdownDue = world.Events.Elapsed;
            if (scope == null) pull();
            else scope.Run(pull);
        };
    }

    internal static void Pulled(SimWorld world)
    {
        if (PlayerInitiated(world)) Plugin.Game.LastRun!.AttackPull = null;
    }

    internal static float Start(SimWorld world, Action<float, Action> schedule)
    {
        var seconds = Duration(world);
        var due = world.Events.Elapsed + seconds;
        var game = Plugin.Game;
        var live = game?.World == world &&
            game.ActiveScenario is DragonsongRun or Multiplayer.RoomDragonsongRun or Scenarios.Fru.Encounter.FruEncounterScenario
                or Scenarios.Top.TopRun { IncludesPullCountdown: true } or Scenarios.Umad.UmadRun &&
            game.LastRun != null;
        if (live) game!.LastRun!.OpeningCountdownDue = due;
        void Announce(int remaining)
        {
            if (live && game!.LastRun?.OpeningCountdownDue != due) return;
            var message = $"距离开战还有 {remaining} 秒。";
            world.Announce(message);
            if (!live) Plugin.ToastGui.ShowNormal(message);
        }
        if (!live || !game!.PullingByAttack) Announce(seconds);
        foreach (int remaining in new[] { 10, 5, 4, 3, 2, 1 })
            if (remaining < seconds) schedule(seconds - remaining, () => Announce(remaining));
        return due;
    }
}
