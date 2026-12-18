#nullable enable
namespace AnoMech.Core.Combat;

public static class CombatMnkMovementAdmission
{
    public const string Profile = "cn-2026.10.06-owned-mnk-movement-admission-v1";
    internal const string Key = "THUNDERCLAP";
    internal const uint ActionId = 25762;
    internal const float Range = 20;

    // Without a selected movement contract the legacy native bridge must stay closed.
    public static string? Denial(string job, int level, bool owned, string action, bool owned100 = false) =>
        owned && job == "MNK" && (level is >= 70 and <= 90 || owned100 && level == 100) && action == Key
            ? Profile + ": Thunderclap requires an owned target-movement release."
            : null;
}
