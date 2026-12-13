#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal const string PriorityQuery90 = "cn-2026.10.06-dsr-policy-action-rows90-v1";
    internal const string EdenRangedPriority100 = "fru-ranged-policy-action-rows100-v1";
    internal const string EdenEnragePriority100 = "fru-enrage-priority-action-rows100-v1";

    internal const string BardPriority100 = "cn-2026.10.06-brd-action-rows100-v1";

    // Practice jobs without a sourced weapon model use the ordinary action query.
    internal string? EdenEnrageQueryProfile => UsesEdenAutoTiming ? EdenEnragePriority100 : null;
    private (long Revision, string Identity, JsonElement[] Rows)? priorityActionRows;

    internal IReadOnlyList<CombatJobModelAction> ActionsForPriority(string queryProfile, IReadOnlyList<string> priorityKeys)
    {
        Guard();
        SynchronizeDsrLeyLinesGeometry();
        var keys = priorityKeys?.ToArray();
        bool supported = queryProfile == PriorityQuery90 && profile.Level == 90 ||
            queryProfile == BardPriority100 && BardProfile == CombatBardSongPolicy.Level100 ||
            queryProfile == EdenRangedPriority100 && EdenRecordedParty100 && job is ("BRD" or "MCH") ||
            queryProfile == EdenEnragePriority100 && UsesEdenAutoTiming;
        if (!supported || keys is not { Length: >= 1 and <= 64 } ||
            keys.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 128 || key.Any(char.IsControl) || key.All(c => char.IsWhiteSpace(c) || c == '\uFEFF')) ||
            keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
            throw new InvalidOperationException("Invalid selected priority action query.");
        var identity = queryProfile + "\0" + string.Join("\0", keys);
        var revision = sourceRevision?.Invoke();
        if (revision == null || priorityActionRows is { } stale && stale.Revision != revision)
            priorityActionRows = null;
        if (priorityActionRows is { } cached && cached.Identity == identity)
            return ReadActions(null, sourceRows: cached.Rows);

        var raw = revision is { } current && sourceActionCatalogRevision == current && sourceActionCatalog is { } full
            ? full
            : dispatch(new { op = "actions", id, queryProfile, priorityKeys = keys, captureRecast = CaptureSelectedRecast }).GetProperty("actions").Clone();
        var rows = PriorityRows(raw, keys);
        if (sourceRevision != null) priorityActionRows = (sourceRevision(), identity, rows);
        return ReadActions(null, sourceRows: rows);
    }

    private static JsonElement[] PriorityRows(JsonElement raw, IReadOnlyList<string> keys)
    {
        var all = raw.EnumerateArray().Where(row => InputActionId(row) > 0).ToArray();
        var candidates = new HashSet<string>(keys, StringComparer.Ordinal);
        // A later alias cannot retroactively propagate through an earlier row.
        foreach (var row in all)
            if (row.GetProperty("hotbarEntry").GetBoolean() && candidates.Contains(row.GetProperty("key").GetString()!) &&
                row.GetProperty("resolvedAction").GetString() is { } resolved)
                candidates.Add(resolved);
        return all.Where(row => candidates.Contains(row.GetProperty("key").GetString()!)).ToArray();
    }
}
