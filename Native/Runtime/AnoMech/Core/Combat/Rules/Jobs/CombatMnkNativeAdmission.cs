#nullable enable
namespace AnoMech.Core.Combat;

public static class CombatMnkNativeAdmission
{
    public const string Profile = "cn-2026.10.06-mnk-native90-admission-v1";
    public static string? Denial(string job, int level, string action) =>
        job == "MNK" && level <= 90 && action is "RIDDLE_OF_EARTH" or "EARTHS_REPLY"
            ? Profile + ": Riddle of Earth and Earth's Reply require reviewed incoming-trigger and native status identities; the source's immediate heal and fixed Reply potency are not admitted."
            : null;
}
