#nullable enable
using System;
namespace AnoMech.Core.Combat;

public static class CombatDsrDragoonNativeRules
{
    public const string Profile90 = "cn-2026.10.06-dsr-drg-native90-v1";
    public const string NastrondReady = "NASTROND_READY";
    public const uint GeirskogulAction = 3555;
    public const ushort NastrondReadyStatus = 3844;
    public static bool Supports(string job, int level) => job == "DRG" && level == 90;
    public static void Validate(string profile, string job, int level)
    {
        if (profile != Profile90 || !Supports(job, level))
            throw new InvalidOperationException("DSR Dragoon native projection requires its independent DRG90 contract.");
    }
}
