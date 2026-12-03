#nullable enable
namespace AnoMech.Core.Combat;

public static class CombatMnkMovementAdmission
{
    public const string Profile = "cn-2026.10.06-owned-mnk-movement-admission-v1";

    public static string? Denial(string job, int level, bool owned, string action,bool owned100=false) =>
        owned && job == "MNK" && (level is >=70 and <=90||owned100&&level==100) && action == "THUNDERCLAP"
            ? Profile + ": Thunderclap requires an owned target-movement release with bind, path and collision handling; cooldown-only execution is unavailable."
            : null;
}
