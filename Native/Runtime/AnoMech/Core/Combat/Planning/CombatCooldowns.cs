#nullable enable
using System.Collections.Generic;
using System.Text.Json;

namespace AnoMech.Core.Combat;

internal readonly struct CombatCooldown(JsonElement row)
{
    internal string? Key => row.GetProperty("key").GetString();
    internal int Charges => row.GetProperty("stacks").GetInt32();
    internal int MaxCharges => row.GetProperty("maxStacks").GetInt32();
    internal double NextStack => row.GetProperty("nextStack").GetDouble();
    internal double ReadyIn => Charges > 0 ? 0 : NextStack;
    internal double Recast => row.GetProperty("currentStackCd").GetDouble();
}

internal readonly struct CombatCooldowns(JsonElement rows)
{
    internal CombatCooldown? Find(string? key)
    {
        if (key == null) return null;
        foreach (var row in rows.EnumerateArray())
            if (row.GetProperty("key").ValueEquals(key)) return new(row);
        return null;
    }

    internal CombatCooldown Require(string? key)
    {
        CombatCooldown? result = null;
        foreach (var row in rows.EnumerateArray())
        {
            if (!row.GetProperty("key").ValueEquals(key)) continue;
            if (result.HasValue) throw new System.InvalidOperationException($"Duplicate cooldown {key}.");
            result = new(row);
        }
        return result ?? throw new System.InvalidOperationException($"Missing cooldown {key}.");
    }

    internal double ReadyIn(string key) => Find(key)?.ReadyIn ?? double.PositiveInfinity;

    internal IEnumerable<CombatCooldown> All()
    {
        foreach (var row in rows.EnumerateArray()) yield return new(row);
    }
}
