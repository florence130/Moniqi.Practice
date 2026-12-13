using System;
using System.Numerics;
using System.Linq;
using Dalamud.Bindings.ImGui;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

internal static class PullCountdown
{
    internal const int Seconds = 15;

    private static readonly string[] Labels = Enumerable.Range(0, Seconds + 1).Select(n => $"距离开战还有 {n} 秒。").ToArray();

    internal static float FrameStep(Game game, float frame, float cap) =>
        game.Mode == SessionMode.Local && !game.Paused && game.ActiveScenario != null &&
        game.LastRun is { Ended: false, OpeningCountdownDue: float due }
            ? OpeningStep(frame, cap, due - game.Events.Elapsed, game.EventTimeScale)
            : Math.Min(frame, cap);

    // Recover loading time only up to the pull boundary. Combat keeps the normal stall guard.
    internal static float OpeningStep(float frame, float cap, float remaining, float speed) =>
        speed > 0 && float.IsFinite(speed) && remaining > 0
            ? Math.Min(frame, Math.Max(cap, remaining / speed)) : Math.Min(frame, cap);

    internal static int DisplaySeconds(float remaining) =>
        remaining > 0 && remaining <= Seconds ? (int)MathF.Ceiling(remaining) : 0;

    internal static void Draw()
    {
        var game = Plugin.Game;
        if (game?.ActiveScenario == null || game.LastRun is not { Ended: false } session) return;
        var remaining = session.Mode == SessionMode.Peer
            ? Plugin.Multiplayer?.PeerCountdownRemaining() : session.OpeningCountdownDue - game.Events.Elapsed;
        var seconds = DisplaySeconds(remaining ?? 0);
        if (seconds == 0) return;
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + new Vector2(viewport.Size.X * .5f, viewport.Size.Y * .22f),
            ImGuiCond.Always, new Vector2(.5f, .5f));
        var visible = ImGui.Begin("##MoniqiPullCountdown", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs
            | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.AlwaysAutoResize);
        try
        {
            if (visible) ImGui.TextColored(new Vector4(1f, .88f, .55f, 1f), Labels[seconds]);
        }
        finally { ImGui.End(); }
    }

    internal static float Start(SimWorld world, Action<float, Action> schedule)
    {
        var due = world.Events.Elapsed + Seconds;
        var game = Plugin.Game;
        var live = game?.World == world && game.ActiveScenario is DragonsongRun && game.LastRun != null;
        if (live) game!.LastRun!.OpeningCountdownDue = due;
        void Announce(int remaining)
        {
            var message = $"距离开战还有 {remaining} 秒。";
            world.Announce(message);
            if (!live) Plugin.ToastGui.ShowNormal(message);
        }
        Announce(Seconds);
        foreach (int remaining in new[] { 10, 5, 4, 3, 2, 1 })
            schedule(Seconds - remaining, () => Announce(remaining));
        return due;
    }
}
