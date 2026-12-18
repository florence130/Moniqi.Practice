#nullable enable
using System;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Core.Combat;

internal static class ResurrectionPresentation
{
    internal static void Preload(uint action)
    {
        (ushort Id, string Key) release = action switch
        {
            125 => (454, "magic/cnj_white/raise"),
            173 => (518, "magic/swl_summon/ressurection"),
            3603 => (3866, "magic/2gl_astro/mgc010"),
            7523 => (5167, "magic/2rp_redmage/mgc011"),
            24287 => (8301, "magic/2ff_sage/mgc004"),
            _ => default
        };
        if (release.Id == 0) return;
        try { Natives.TimelinePreload?.Preload([(ActionTimelineId.Revive, "normal/revive"), release], "Resurrection"); }
        catch (Exception e) { DiagnosticLog.Warn($"[Resurrection] Timeline preload failed: {e.Message}"); }
    }

    // Broadcast once from the authority. The client timeline owns both the rise VFX and its sound.
    internal static void PlayRise(SimCharacter actor, Action<Action> scheduleProbe)
    {
        try
        {
            var life = actor.LifeRevision;
            actor.PlayActionTimeline(ActionTimelineId.Revive);
            scheduleProbe(() =>
            {
                if (!actor.IsActive || actor.Dead || actor.LifeRevision != life) return;
                try
                {
                    if (actor.Proxy is IActionTimelineReadback reader && reader.TryReadActionTimeline(ActionTimelineId.Revive, out var row))
                        Plugin.Log?.Information($"[Resurrection] Rise {actor.GetType().Name} timeline=77 present={row.Present} timestamp={row.Timestamp:F3}");
                }
                catch (Exception e) { DiagnosticLog.Warn($"[Resurrection] Rise readback failed: {e.Message}"); }
            });
        }
        catch (Exception e) { DiagnosticLog.Warn($"[Resurrection] Rise playback failed: {e.Message}"); }
    }

    internal static void BeginFade(SimPlayer player, Func<float> clock, float riseAt, Func<bool>? connected = null)
    {
        try
        {
            var ui = Plugin.PluginInterface?.UiBuilder;
            if (ui == null || !player.Dead) return;
            var death = player.LifeRevision;
            var deadline = Environment.TickCount64 + 4500;
            long? reveal = null;
            var key = new object();
            void End()
            {
                player.UnregisterLifeCleanup(key);
                ui.Draw -= Draw;
            }
            void Draw()
            {
                try
                {
                    var now = Environment.TickCount64;
                    if (now >= deadline || !player.IsActive || connected?.Invoke() == false ||
                        player.LifeRevision != death + (player.Dead ? 0 : 1)) { End(); return; }
                    // Hold black across relocation only. On peers the actual rise follows host confirmation.
                    if (!player.Dead) reveal ??= now;
                    var alpha = reveal is long start ? 1f - (now - start) / 280f : (clock() - riseAt + 1f) / .48f;
                    if (alpha <= 0f) { if (reveal != null) End(); return; }
                    var view = ImGui.GetMainViewport();
                    ImGui.GetForegroundDrawList().AddRectFilled(view.Pos, view.Pos + view.Size, (uint)(255 * MathF.Min(1, alpha)) << 24);
                }
                catch (Exception e) { End(); DiagnosticLog.Warn($"[Resurrection] Fade ended: {e.Message}"); }
            }
            player.RegisterLifeCleanup(key, End);
            try { ui.Draw += Draw; }
            catch { player.UnregisterLifeCleanup(key); throw; }
        }
        catch (Exception e) { DiagnosticLog.Warn($"[Resurrection] Fade unavailable: {e.Message}"); }
    }
}
