#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AnoMech.Core.Native.Implementations;

// The inn and the local job can both own status 49, even with the same source and
// parameter. Only the original inn list may seed this clock, never a retry or a job change.
internal sealed class InnConsumables(uint entity, long capturedAt, IReadOnlyList<StatusSlot> original)
{
    private readonly (StatusSlot Row, int Slot)[] saved = original.Select((row, slot) => (row, slot))
        .Where(s => s.row.StatusId is 48 or 49).ToArray();
    private bool projected;

    internal static unsafe InnConsumables? Capture(BattleChara* player)
    {
        if (player == null) return null;
        var rows = Copy(player->StatusManager.Status);
        return rows.Any(s => s.StatusId is 48 or 49)
            ? new(player->EntityId, Stopwatch.GetTimestamp(), rows) : null;
    }

    private static StatusSlot[] Copy(ReadOnlySpan<Status> statuses)
    {
        var rows = new StatusSlot[Math.Min(60, statuses.Length)];
        for (var i = 0; i < rows.Length; i++)
        {
            ref readonly var s = ref statuses[i];
            rows[i] = new(s.StatusId, s.Param, s.RemainingTime, s.SourceObject.ObjectId);
        }
        return rows;
    }

    internal bool Matches(uint actor, ushort id, ushort param, uint source) =>
        !projected && actor == entity && saved.Any(s => s.Row.StatusId == id &&
            s.Row.Param == param && s.Row.SourceEntityId == source);

    internal void Project(uint actor)
    {
        if (actor == entity) projected = true;
    }

    internal StatusSlot[]? Restore(uint actor, IReadOnlyList<StatusSlot> current, double elapsed)
    {
        if (!projected || actor != entity) return null;
        var result = new StatusSlot[60];
        for (var i = 0; i < current.Count; i++)
            if (current[i].StatusId is not (48 or 49)) result[i] = current[i];
        foreach (var (row, slot) in saved)
        {
            var remaining = row.RemainingTime - (float)elapsed;
            if (!float.IsFinite(remaining) || remaining <= 0) continue;
            var free = result[slot].StatusId == 0 ? slot : Array.FindIndex(result, s => s.StatusId == 0);
            if (free < 0) throw new InvalidOperationException("No room to restore the inn consumable.");
            result[free] = row with { RemainingTime = remaining };
        }
        return result;
    }

    internal unsafe string? RestoreToInn()
    {
        if (!projected) return null;
        var player = BattleCharaProxy.LocalPlayer.Ptr;
        if (player == null || player->EntityId != entity) return "The original inn consumable owner is unavailable.";
        try
        {
            var rows = Restore(entity, Copy(player->StatusManager.Status), Stopwatch.GetElapsedTime(capturedAt).TotalSeconds)!;
            BattleCharaProxy.LocalPlayer.ReceiveStatusList(rows, player->Health, player->Mana, player->ShieldValue);
            if (BattleCharaProxy.LocalPlayer.Ptr != player || player->EntityId != entity)
                return "The inn consumable owner changed during restoration.";
            var restored = Copy(player->StatusManager.Status);
            foreach (var id in new ushort[] { 48, 49 })
            {
                var expected = rows.SingleOrDefault(s => s.StatusId == id);
                var actual = restored.SingleOrDefault(s => s.StatusId == id);
                if (actual.StatusId != expected.StatusId || actual.Param != expected.Param ||
                    actual.SourceEntityId != expected.SourceEntityId || !float.IsFinite(actual.RemainingTime) ||
                    Math.Abs(actual.RemainingTime - expected.RemainingTime) > .1f)
                    return $"Inn status {id} did not read back after restoration.";
            }
        }
        catch (InvalidOperationException error) { return error.Message; }
        projected = false;
        return null;
    }
}
