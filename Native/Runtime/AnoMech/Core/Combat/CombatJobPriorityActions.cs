#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal const string PriorityQuery80 = "cn-2026.10.06-policy-action-rows80-v1";
    internal const string PriorityQuery90 = "cn-2026.10.06-dsr-policy-action-rows90-v1";
    internal const string RangedPriority100 = "fru-ranged-policy-action-rows100-v1";
    internal const string EnragePriority100 = "fru-enrage-priority-action-rows100-v1";

    internal const string BardPriority100 = "cn-2026.10.06-brd-action-rows100-v1";

    // Practice jobs without a sourced weapon model use the ordinary action query.
    internal string? EnrageQueryProfile100 => UsesAutoTiming100 ? EnragePriority100 : null;
    private readonly record struct PriorityBatch(long Revision, string Profile, string[] Keys, bool CaptureRecast, JsonElement[] Rows)
    {
        public bool Matches(IReadOnlyList<string> keys)
        {
            if (keys is string[] array) return Keys.AsSpan().SequenceEqual(array);
            if (Keys.Length != keys.Count) return false;
            for (var index = 0; index < Keys.Length; index++)
                if (Keys[index] != keys[index]) return false;
            return true;
        }

        public bool Covers(string[] keys)
        {
            if (keys.Length > Keys.Length) return false;
            foreach (var key in keys)
                if (Array.IndexOf(Keys, key) < 0) return false;
            return true;
        }

        public IEnumerable<JsonElement>? ExactKey(string key, long revision, bool captureRecast)
        {
            if (Revision != revision || CaptureRecast != captureRecast) return null;
            // Only the source key is unique. A resolved alias or native ID can refer to a different row.
            for (int i = 0; i < Rows.Length; ++i)
                if (Rows[i].GetProperty("key").ValueEquals(key))
                    return new ArraySegment<JsonElement>(Rows, i, 1);
            return null;
        }
    }

    // A speculative seat query must not evict the host's complete priority projection.
    private PriorityBatch? priorityActionRows, seatActionRows;
    private (string[] Ready, string[] Order, string[] Filtered)? seatOrder;
    internal Func<JsonElement, string[]?>? SeatCandidates { get; set; }
    internal int RemoteRowsSaved { get; private set; }

    private string? DefaultQueryProfile => profile.Level switch
    {
        80 when UsesLevel80JobRules => PriorityQuery80,
        90 => PriorityQuery90,
        _ => EnrageQueryProfile100
    };

    // Support must see unavailable buttons and their replacements. A remote seat only advises offense.
    internal IReadOnlyList<CombatJobModelAction> SupportActions(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0) return [];
        return DefaultQueryProfile is { } query && keys.Count <= 64 ? ActionsForPriority(query, keys) : Actions();
    }

    internal IReadOnlyList<CombatJobModelAction> RotationActions(string? queryProfile, string[] order)
    {
        var profileId = queryProfile ?? DefaultQueryProfile;
        if (profileId != null && job != "BLM" && order.Length is > 0 and <= 64 && SeatCandidates?.Invoke(snapshot) is { Length: > 0 } ready)
        {
            // Policy order can change with movement and job resources, even within a single reply.
            if (seatOrder is not { } previous || !previous.Ready.AsSpan().SequenceEqual(ready) ||
                !previous.Order.AsSpan().SequenceEqual(order))
            {
                var available = new HashSet<string>(ready, StringComparer.Ordinal);
                seatOrder = (ready.ToArray(), order.ToArray(), order.Where(available.Contains).ToArray());
            }
            var filtered = seatOrder.Value.Filtered;
            if (filtered.Length > 0 && filtered.Length < order.Length)
            {
                var narrowed = QueryPriorityRows(profileId, filtered, seat: true);
                if (narrowed.Any(a => a.Ready && a.ComboReady && a.Kind != "limitbreak"))
                {
                    RemoteRowsSaved += order.Length - filtered.Length;
                    return narrowed;
                }
            }
        }
        // The shared selector only consumes ranked buttons and their replacements.
        // BLM also inspects off-list casts to plan movement and mana.
        if (queryProfile == null && (profileId == null || job == "BLM" || order.Length is 0 or > 64))
            return Actions();
        return ActionsForPriority(profileId!, order);
    }

    internal IReadOnlyList<CombatJobModelAction> ActionsForPriority(string queryProfile, IReadOnlyList<string> priorityKeys)
        => QueryPriorityRows(queryProfile, priorityKeys, seat: false);

    private IReadOnlyList<CombatJobModelAction> QueryPriorityRows(string queryProfile, IReadOnlyList<string> priorityKeys, bool seat)
    {
        var canAct = PrepareActionRead();
        string[] keys;
        bool supported = queryProfile == PriorityQuery80 && UsesLevel80JobRules ||
            queryProfile == PriorityQuery90 && profile.Level == 90 ||
            queryProfile == BardPriority100 && BardProfile == CombatBardSongPolicy.Level100 ||
            queryProfile == RangedPriority100 && UsesLevel100JobRules && job is ("BRD" or "MCH") ||
            queryProfile == EnragePriority100 && UsesAutoTiming100;
        if (!supported || priorityKeys is not { Count: >= 1 and <= 64 })
            throw new InvalidOperationException("Invalid selected priority action query.");
        ref var cache = ref (seat ? ref seatActionRows : ref priorityActionRows);
        var revision = sourceRevision?.Invoke();
        var captureRecast = CaptureSelectedRecast;
        // Only the validated key sequence survives a clock tick. Raw rows require the same revision.
        if (cache is { } cached && cached.Profile == queryProfile && cached.Matches(priorityKeys))
        {
            if (cached.Revision == revision && cached.CaptureRecast == captureRecast)
                return ProjectActionRows(cached.Rows, canAct);
            keys = cached.Keys;
        }
        else
        {
            keys = priorityKeys.ToArray();
            if (keys.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 128 || key.Any(char.IsControl) || key.All(c => char.IsWhiteSpace(c) || c == '\uFEFF')) ||
                keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
                throw new InvalidOperationException("Invalid selected priority action query.");
        }

        JsonElement[] all;
        // Late advice can narrow a host batch, never supply missing rows for the host's fallback.
        if (seat && priorityActionRows is { } host && host.Revision == revision && host.Profile == queryProfile &&
            host.CaptureRecast == captureRecast && host.Covers(keys))
            all = host.Rows;
        else
        {
            var raw = revision is { } current && sourceActionCatalogRevision == current && sourceActionCatalog is { } full
                ? full
                : dispatch(new { op = "actions", id, queryProfile, priorityKeys = keys, captureRecast }).GetProperty("actions").Clone();
            all = raw.EnumerateArray().Where(row => InputActionId(row) > 0).ToArray();
        }
        var rows = PriorityRows(all, keys, queryProfile == PriorityQuery80);
        if (sourceRevision != null) cache = new PriorityBatch(sourceRevision(), queryProfile, keys, captureRecast, rows);
        return ProjectActionRows(rows, canAct);
    }

    private static JsonElement[] PriorityRows(JsonElement[] all, IReadOnlyList<string> keys, bool synced80)
    {
        var candidates = new HashSet<string>(keys, StringComparer.Ordinal);
        // A downgraded button inherits the upgrade's rank even when the upgrade is not a hotbar entry.
        // This also applies when the source was a cached full catalog or a wider seat query.
        if (synced80)
            foreach (var row in all)
                if (candidates.Contains(row.GetProperty("key").GetString()!) &&
                    row.GetProperty("levelResolvedAction").GetString() is { } tier)
                    candidates.Add(tier);
        // A later alias cannot retroactively propagate through an earlier row.
        foreach (var row in all)
            if (row.GetProperty("hotbarEntry").GetBoolean() && candidates.Contains(row.GetProperty("key").GetString()!) &&
                row.GetProperty("resolvedAction").GetString() is { } resolved)
                candidates.Add(resolved);
        return all.Where(row => candidates.Contains(row.GetProperty("key").GetString()!)).ToArray();
    }
}
