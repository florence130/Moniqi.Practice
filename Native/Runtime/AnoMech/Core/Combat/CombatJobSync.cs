namespace AnoMech.Core.Combat;

// Explicit opt-in. Unselected sessions retain their standalone resolution rules.
internal enum CombatJobSync
{
    Standalone,
    Level90Item605V1,
    Level100Item735V1
}

// A selected model must bind exactly one level contract. Standalone worlds never
// infer ownership from the local character's level.
internal static class CombatJobContracts
{
    internal static CombatJobNativeData Rules(this CombatJobSync contract, CombatJobNativeData data)
    {
        if (contract == CombatJobSync.Level100Item735V1)
            return data.JobInputProfile == CombatJobNativeData.Level100Inputs ? data : data.WithLevel100Rules();
        if (contract == CombatJobSync.Level90Item605V1 && data.JobInputProfile == CombatJobNativeData.Level100Inputs)
            throw new System.InvalidOperationException("Lv.100 actions cannot be bound to a Lv.90 combatant.");
        return data;
    }

    internal static CombatJobSync ForLevel(int level) => level switch
    {
        90 => CombatJobSync.Level90Item605V1,
        100 => CombatJobSync.Level100Item735V1,
        _ => throw new System.ArgumentOutOfRangeException(nameof(level), level, "No selected combat contract.")
    };
}

public sealed partial class OwnedWorldCombatTransport
{
    internal CombatJobSync JobSync { get; init; }
    internal bool UsesLevel100Rules => JobSync == CombatJobSync.Level100Item735V1;
    private bool UsesLevel90Rules => JobSync == CombatJobSync.Level90Item605V1;
}
