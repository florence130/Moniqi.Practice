#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private bool encounterChargesRestored;

    internal void ValidateEncounterChargeRestore()
    {
        Guard();
        if (encounterChargesRestored || profile.Level != 90 || EncounterTargetProfile != CombatEncounterTargetGrant.Profile90 ||
            !snapshot.TryGetProperty("encounterTargetProfile", out var selected) || selected.GetString() != EncounterTargetProfile)
            throw new InvalidOperationException($"{job} ({id}) is ineligible for the encounter charge restore.");
    }

    internal void RestoreEncounterCharges()
    {
        ValidateEncounterChargeRestore();
        // The engine restores cooldown stacks without ticking resources, pending effects or time.
        var state = dispatch(new { op = CombatEngineOperations.RestoreEncounterCharges, id });
        encounterChargesRestored = true;
        ReadState(state);
    }
}
