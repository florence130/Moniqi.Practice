using System;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class BattleCharaProxy
{
    // CN LogMessage: named skill hits, not the adjacent auto-attack rows.
    internal static int DamageLogMessage(byte flags) => (flags & 0x60) switch
    {
        0x60 => 451,
        0x20 => 511,
        0x40 => 448,
        _ => 510,
    };

    public void ShowDirectDamage(IBattleCharaProxy target, uint action, uint amount, byte flags)
    {
        // Only the attacking player's client owns outgoing skill text. Never replay ActionEffect.
        if (Slot != LocalPlayer.Slot || amount == 0) return;
        try
        {
            var source = Ptr;
            var actor = PtrAt(target.Slot);
            if (source == null || actor == null || actor->EntityId != target.EntityId || amount > int.MaxValue ||
                !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(action, out _)) return;
            // Let the client resolve the source relation, font, colour, icon and hit emphasis.
            BattleLog.AddToScreenLogWithLogMessageId(actor, source, DamageLogMessage(flags),
                (byte)ActionType.Action, action, (int)amount, 0, 0);
        }
        catch (Exception error)
        {
            // A missing HUD must never turn a settled hit into a failed action or retry.
            Plugin.Log.Warning(error, "Could not display direct damage for action {ActionId}", action);
        }
    }
}
