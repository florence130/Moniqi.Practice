#nullable enable
using System;
using System.Numerics;

namespace AnoMech.Core.Combat;

public static class CombatDsrLeyLinesRules
{
    public const string Profile90 = "cn-2026.10.06-dsr-blm-ley-lines90-v1";
    public const string Profile100 = "cn-2026.10.06-blm-ley-lines100-v1";
    public static bool Matches(string? profile, int level) => (profile, level) is (Profile90, 90) or (Profile100, 100);
    public const uint Action = 3573, Retrace = 36988;
    public const ushort FieldStatus = 737, HasteStatus = 738;
    public const float Radius = 3, Duration = 20, HasteDuration = 5;
    public const double ApplicationDelay = .49, RefreshPeriod = 3;
    public const ulong GroundTarget = 0xE0000000;
    public const string NativeTimingScope = "Circle of Power refresh uses modeled world origin0/3s. Retail refresh phase and native circle boundary acceptance remain UNVERIFIED.";
    public static bool Supports(string job, int level) => job == "BLM" && level == 90;
    public static void Validate(string profile, string job, int level)
    {
        if (job != "BLM" || !Matches(profile, level))
            throw new InvalidOperationException("Ley Lines requires the matching selected BLM ground contract.");
    }
    public static bool Metadata(CombatJobActionMetadata? value, uint action = Action) => value?.ActionId == action && value is
        { HasTargetPermissions: true, Range: 0, CastType: 7, EffectRange: 3,
          CanTargetSelf: false, CanTargetParty: false, CanTargetHostile: false, CanTargetAlly: false };
    public static bool Inside(Vector3 position, Vector3 center) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z) &&
        float.IsFinite(center.X) && float.IsFinite(center.Y) && float.IsFinite(center.Z) &&
        Vector2.DistanceSquared(new(position.X, position.Z), new(center.X, center.Z)) <= Radius * Radius;
}
