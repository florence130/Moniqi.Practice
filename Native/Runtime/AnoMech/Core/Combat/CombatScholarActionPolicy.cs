namespace AnoMech.Core.Combat;

internal static class CombatScholarActionPolicy
{
    internal const string Level100 = "cn-2026.10.06-sch-rotation100-v1";

    internal static bool ReserveHealingStacks(int flow, int assigned) => flow > 0 && assigned >= flow;
}
