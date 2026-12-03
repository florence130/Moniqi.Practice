using System;
using AnoMech.Core.EnemyActions;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Distribution;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

internal static class DragonsongP1Actions
{
    internal const ushort Knockdown = 3165;
    internal const ushort MagicVulnerability = 2941;
    internal const ushort FireVulnerability = 2902;
    internal const ushort BurningChains = 769;

    public static readonly EnemyAction AdelphelAttack = new(28531)
    {
        Effects = [Damage()], Timing = new() { DamageDelay = .535f },
    };
    public static readonly EnemyAction GrinnauxAttack = AdelphelAttack with { ActionId = 28532 };
    // DamageDelay starts at the snapshot, .3s before the ActionEffect release.
    public static readonly EnemyAction HoliestOfHoly = DragonsongActions.HoliestOfHoly with
    {
        Cast = DragonsongActions.HoliestOfHoly.Cast with { AnimationLock = .6f },
        Timing = new() { DamageDelay = .969f },
    };
    public static readonly EnemyAction EmptyDimension = DragonsongActions.EmptyDimension with
    {
        Cast = DragonsongActions.EmptyDimension.Cast with { OmenDelay = 4.7f, AnimationLock = .6f },
    };
    public static readonly EnemyAction FullDimension = DragonsongActions.FullDimension with
    {
        Cast = DragonsongActions.FullDimension.Cast with { OmenDelay = 4.7f, AnimationLock = .6f },
    };
    public static readonly EnemyAction HolyShieldBash = DragonsongActions.HolyShieldBash with
    {
        Effects = [Damage(Severity.TankBuster), OnTarget(ApplyStatus(Knockdown, 6f))],
        Timing = new() { DamageDelay = .625f },
    };
    public static readonly EnemyAction HolyBladedanceHit = DragonsongActions.HolyBladedanceHit with
    {
        Timing = new() { DamageDelay = .178f },
    };
    public static readonly EnemyAction Heavensblaze = DragonsongActions.Heavensblaze with
    {
        Timing = new() { DamageDelay = 1.06f },
    };
    public static readonly EnemyAction HyperdimensionalSlashLaser = DragonsongActions.HyperdimensionalSlashLaser with
    {
        Effects = [Damage(VulnerableTo(MagicVulnerability)), ApplyStatus(MagicVulnerability, 4f)],
        Timing = new() { DamageDelay = .625f },
    };
    public static readonly EnemyAction HyperdimensionalSlashCone = DragonsongActions.HyperdimensionalSlashCone with
    {
        Effects = [Damage(VulnerableTo(MagicVulnerability), split: Stack(4)), ApplyStatus(MagicVulnerability, 4f)],
        Timing = new() { DamageDelay = .625f },
        DeathExplanation = "Hyperdimensional Slash needs four unmarked players in its cone",
    };
    public static readonly EnemyAction DimensionalTorsion = DragonsongActions.DimensionalTorsion with
    {
        Timing = new() { DamageDelay = .178f },
    };
    public static readonly EnemyAction DimensionalPurgation = DragonsongActions.DimensionalPurgation;
    public static readonly EnemyAction FaithUnmoving = DragonsongActions.FaithUnmoving with
    {
        Cast = DragonsongActions.FaithUnmoving.Cast with { AnimationLock = .6f },
        Timing = new() { DamageDelay = .923f },
    };
    public static readonly EnemyAction ShiningBlade = DragonsongActions.ShiningBlade with
    {
        Cast = DragonsongActions.ShiningBlade.Cast with { AnimationLock = .6f },
    };
    public static readonly EnemyAction BrightFlare = DragonsongActions.BrightFlare;
    public static readonly EnemyAction Execution = DragonsongActions.Execution with
    {
        Timing = new() { DamageDelay = .846f },
    };
    public static readonly EnemyAction HoliestHallowing = DragonsongActions.HoliestHallowing with
    {
        Cast = DragonsongActions.HoliestHallowing.Cast with { Interruptible = true, AnimationLock = .6f },
        Effects = [new HallowingEffect()],
    };
    public static readonly EnemyAction Heavensflame = DragonsongActions.Heavensflame;
    public static readonly EnemyAction HeavensflameAoe = DragonsongActions.HeavensflameAoe with
    {
        Effects = [Damage(VulnerableTo(FireVulnerability)), ApplyStatus(FireVulnerability, 3f)],
        Timing = new() { DamageDelay = .668f },
    };
    public static readonly EnemyAction HolyChain = DragonsongActions.HolyChain with
    {
        Timing = new() { DamageDelay = .803f },
    };

    private sealed class HallowingEffect : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, System.Collections.Generic.IReadOnlyList<Core.SimObjects.SimCharacter> hits)
        {
            ctx.Caster.ApplyHealing((uint)(ctx.Caster.MaxHealth * .3f));
            if (ctx.Target is { } target) target.ApplyHealing((uint)(target.MaxHealth * .3f));
        }
    }
}
