using System.Collections.Generic;
namespace AnoMech.Core.Native.Interfaces;

public sealed record CombatStatusReadback(ushort StatusId, ushort Param, float RemainingTime, uint SourceEntityId);

/// <summary>Optional, read-only native status observation. Null means unavailable, not an empty status list.</summary>
public interface ICombatStatusReadback
{
    IReadOnlyList<CombatStatusReadback>? ReadCombatStatuses();
}
