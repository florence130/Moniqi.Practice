#nullable enable
using System;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using AnoMech.Control;
using AnoMech.Windows;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Core.Combat;

internal sealed class ResurrectionPrompt : IDisposable
{
    private static int nextPromptId;
    private readonly int promptId = Interlocked.Increment(ref nextPromptId);
    private readonly string message;
    private Func<float>? secondsRemaining;
    private Action<bool>? decide;
    private Action? unsubscribe;

    // The caller supplies a practice alias or party slot and a spell display name.
    internal ResurrectionPrompt(string caster, string spell, Func<float> secondsRemaining, Action<bool> decide)
    {
        message = $"{DisplayLabel(caster, "队友")} 向你施放了「{DisplayLabel(spell, "复活法术")}」。";
        try
        {
            var ui = Plugin.PluginInterface?.UiBuilder;
            if (ui == null) return;
            this.secondsRemaining = secondsRemaining;
            this.decide = decide;
            unsubscribe = () => ui.Draw -= Draw;
            ui.Draw += Draw;
        }
        catch (Exception)
        {
            Dispose();
            Plugin.Log?.Warning("Could not register the resurrection prompt.");
        }
    }

    private static string DisplayLabel(string? value, string fallback)
    {
        var label = value?.Trim() ?? "";
        if (!PracticePresentation.IsValidAlias(label) ||
            Regex.IsMatch(label, @"^[\d -]+$|0[xX][0-9a-fA-F]+|[0-9a-fA-F]{8,}"))
            return fallback;
        return label;
    }

    private void Draw()
    {
        var remaining = Volatile.Read(ref secondsRemaining);
        if (remaining == null) return;
        try
        {
            var seconds = remaining();
            if (!float.IsFinite(seconds) || seconds <= 0f)
            {
                // Expiry belongs to the owner. Only an explicit choice sends a decision.
                Dispose();
                return;
            }

            if (Volatile.Read(ref decide) != null && DrawWindow(seconds) is bool accepted)
                Close(accepted);
        }
        catch (Exception)
        {
            Dispose();
            Plugin.Log?.Warning("Could not process the resurrection prompt.");
        }
    }

    private bool? DrawWindow(float seconds)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Always, new Vector2(0.5f));
        var width = MathF.Min(23f * ImGui.GetFontSize(), viewport.Size.X * 0.95f);
        ImGui.SetNextWindowSize(new Vector2(width, 0f), ImGuiCond.Always);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoSavedSettings;
        var visible = ImGui.Begin("复活确认###AnoMechResurrectionPrompt", flags);
        try
        {
            if (!visible) return null;
            ImGui.TextWrapped(message);
            ImGui.Spacing();
            ImGui.TextUnformatted($"剩余 {MathF.Ceiling(seconds):0} 秒");
            ImGui.Separator();
            ImGui.Spacing();
            var size = new Vector2((ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) * 0.5f,
                ImGui.GetFrameHeight() * 1.35f);
            // A mouse press on an old offer must not carry over to its replacement.
            ImGui.PushID(promptId);
            try
            {
                if (Button("接受", size, MainWindow.StartColor)) return true;
                ImGui.SameLine();
                if (Button("拒绝", size, MainWindow.StopColor)) return false;
                return null;
            }
            finally { ImGui.PopID(); }
        }
        finally { ImGui.End(); }
    }

    private static bool Button(string label, Vector2 size, Vector4 color)
    {
        MainWindow.PushSemanticColors(color);
        try { return ImGui.Button(label, size); }
        finally { MainWindow.PopSemanticColors(); }
    }

    public void Dispose() => Close(null);

    private void Close(bool? choice)
    {
        var callback = Interlocked.Exchange(ref decide, null);
        if (callback == null) return;
        Interlocked.Exchange(ref secondsRemaining, null);
        try { unsubscribe?.Invoke(); }
        catch (Exception) { Plugin.Log?.Warning("Could not unregister the resurrection prompt."); }
        finally { unsubscribe = null; }

        if (choice is bool accepted) callback(accepted);
    }
}
