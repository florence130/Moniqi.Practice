using System;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;

namespace AnoMech.Scenarios.Tea;

internal static class TeaHits
{
    internal static EnemyAction Hit(TeaSkill skill, Severity? severity = null) => new((uint)skill)
    {
        Effects = [Damage(severity)],
        Timing = new() { DamageDelay = .45f }
    };

    internal static EnemyAction Stack(TeaSkill skill, int count) => Hit(skill) with
    {
        Effects = [Damage(split: Distribution.Stack(count))]
    };

    internal static EnemyAction SingleFailure(TeaSkill skill, string reason) => Hit(skill, Severity.Lethal) with
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Cast = new() { CastSecondsOverride = 0 },
        DeathExplanation = reason
    };

    internal static EnemyAction Enrage(TeaSkill skill) => Hit(skill, Severity.Lethal) with
    {
        Area = new() { CastTypeOverride = CastType.Circle, Range = 100 },
        PiercesTankProtection = true
    };

    internal static EnemyAction Cone(TeaSkill skill, float degrees, Severity? severity = null) => Hit(skill, severity) with
    {
        Cast = new() { FaceTarget = false, KeepCastHeading = true },
        Area = new() { CastTypeOverride = CastType.Cone, Size = degrees * MathF.PI / 360 }
    };
}
