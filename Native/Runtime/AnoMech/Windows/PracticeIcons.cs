using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace AnoMech.Windows;

internal enum PracticeIcon
{
    Countdown, Ready, Assist, Invincible, Briefing, Teaching, Medicine,
    Reset, Leave, LimitBreak, Victory, Duty, Party, Action, Status, TargetSign
}

// These are sheet rows, not files shipped with the plugin. Keep the shared texture
// reference only; a wrap/handle belongs to Dalamud and is valid for the current frame.
internal sealed class PracticeIcons
{
    private readonly Dictionary<(PracticeIcon, uint), ISharedImmediateTexture?> icons = [];

    private static uint Resolve(PracticeIcon icon, uint item)
    {
        var data = Plugin.DataManager;
        uint Command(uint row) => data.GetExcelSheet<MainCommand>().TryGetRow(row, out var value) && value.Icon > 0 ? (uint)value.Icon : 0;
        uint General(uint row) => data.GetExcelSheet<GeneralAction>().TryGetRow(row, out var value) && value.Icon > 0 ? (uint)value.Icon : 0;
        return icon switch
        {
            PracticeIcon.Countdown => Command(73),
            PracticeIcon.Ready => Command(59),
            PracticeIcon.Assist => Command(91),
            PracticeIcon.TargetSign => 61201, // Attack 1 in the native target-sign set.
            PracticeIcon.Teaching => Command(70),
            PracticeIcon.Briefing => Command(4),
            PracticeIcon.Duty => Command(33),
            PracticeIcon.Party => Command(12),
            PracticeIcon.Victory => Command(76),
            PracticeIcon.LimitBreak => General(3),
            PracticeIcon.Reset => General(8),
            PracticeIcon.Leave => General(7),
            PracticeIcon.Invincible => data.GetExcelSheet<ActionRow>().GetRowOrDefault(30)?.Icon ?? 0u,
            PracticeIcon.Action => data.GetExcelSheet<ActionRow>().GetRowOrDefault(item)?.Icon ?? 0u,
            PracticeIcon.Status => data.GetExcelSheet<Status>().GetRowOrDefault(item)?.Icon ?? 0u,
            PracticeIcon.Medicine => data.GetExcelSheet<Item>().GetRowOrDefault(item == 0 ? 39727u : item)?.Icon ?? 0u,
            _ => 0
        };
    }

    internal bool Paint(PracticeIcon icon, Vector2 position, float size, uint item = 0)
    {
        var key = (icon, item);
        if (!icons.TryGetValue(key, out var texture))
        {
            try
            {
                var id = Resolve(icon, item);
                if (id != 0) Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(id), out texture);
            }
            catch (Exception error) { Core.DiagnosticLog.Warn($"[PracticePanel] {icon} unavailable: {error.Message}"); }
            icons[key] = texture;
        }
        if (texture?.GetWrapOrDefault() is not { } image) return false;
        ImGui.GetWindowDrawList().AddImage(image.Handle, position, position + new Vector2(size),
            Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One));
        return true;
    }
}
