using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.Distribution;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Severity;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

public static class TopActions
{
    private static readonly VulnSpec MagicVulns = VulnSpec.None
        .VulnerableTo(StatusId.MagicVulnerabilityUp)
        .VulnerableTo(StatusId.VulnerabilityUp)
        .VulnerableTo(StatusId.MagicVulnerabilityUpMini, minStacks: 2);


    private static readonly RuinSpec ComeRuin = new((2, StatusId.TwiceComeRuin), (3, StatusId.TriceComeRuin));

    // P1 and Sigma share the single tower. The P1 blast has its own helper and action row.
    internal static readonly EnemyAction ProgramLoopBlaster = new(ActionId.Blaster_7B0A)
    {
        Timing = new() { DamageDelay = .625f },
        Effects =
        [
            Damage(MagicVulns),
            ApplyRuin(ComeRuin, 2, 10.96f),
            ApplyStatus(StatusId.HPPenalty, 9f, delayToEffectResult: true),
        ],
    };

    internal static readonly EnemyAction FirstFlame = new(ActionId.FlameThrower_7B0D)
    {
        Cast = new() { OmenDelay = P1.TopPantokrator.Interval },
        Area = new() { Size = MathF.PI / 6 },
        Effects = [Damage(Lethal)],
        DeathExplanation = "进入了火炎放射的扇形范围。",
    };

    // Later helper casts overlap. Reveal the next pair only as the preceding pair fires.
    internal static readonly EnemyAction RotatingFlame = FirstFlame with
    {
        ActionId = ActionId.FlameThrower
    };

    internal static readonly EnemyAction BallisticImpact = new(ActionId.BallisticImpact)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "未及时离开导弹命中P的落点。",
    };

    internal static readonly EnemyAction GuidedMissile = new(ActionId.GuidedMissileKyrios)
    {
        Timing = new() { DamageDelay = .625f },
        Effects =
        [
            OnTarget(Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)),
            OnOthers(Damage(Lethal)),
        ],
        DeathExplanation = "跟踪导弹P需要远离分摊直线和队友。",
    };

    internal static readonly EnemyAction CondensedCannon = new(ActionId.CondensedWaveCannonKyrios)
    {
        Timing = new() { DamageDelay = .357f },
        Effects = [Damage(MagicVulns, split: Stack(3)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "大功率波动炮P需要三人沿直线分摊。",
    };

    internal static readonly EnemyAction DiffuseCannon = Diffuse(VulnerableTo(StatusId.MagicVulnerabilityUp, 1f));
    // A second cone on the same tank requires immunity. With measured hits
    // the shared handler already checks confirmed immunity and HP floors.
    internal static readonly EnemyAction NumericalDiffuseCannon =
        Diffuse(VulnerableTo(StatusId.MagicVulnerabilityUp) with { TankInvulnerabilityCoversVulnerability = true });

    private static EnemyAction Diffuse(VulnSpec vulnerability) => new(ActionId.DiffuseWaveCannonKyrios)
    {
        Area = new() { Size = MathF.PI / 3 },
        Timing = new() { DamageDelay = .492f },
        Effects = [Damage(vulnerability, TankBuster),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "扩散波动炮P朝距离最远的两人放出扇形攻击。",
    };

    internal static readonly EnemyAction CannonSpread = new(ActionId.WaveCannonKyrios)
    {
        Timing = new() { DamageDelay = .492f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 9.96f)],
        DeathExplanation = "波动炮P的直线不能重叠。",
    };

    internal static readonly EnemyAction AtomicRay = new(ActionId.AtomicRay)
    {
        Effects = [Damage(Lethal)],
        PiercesTankProtection = true,
        DeathExplanation = "未在原子射线前击破欧米茄。",
    };

    internal static readonly EnemyAction SolarRayM = new(ActionId.SolarRay_7E6A)
    {
        Effects = [Damage(MagicVulns, TankBuster), ApplyStatus(StatusId.MagicVulnerabilityUp, 3.96f)],
        DeathExplanation = "太阳射线需要两名坦克分别远离人群承受。",
    };

    internal static readonly EnemyAction SolarRayF = SolarRayM with { ActionId = ActionId.SolarRay_7E6B };

    internal static readonly EnemyAction DynamisRayM = SolarRayM with { ActionId = ActionId.SolarRay };
    internal static readonly EnemyAction DynamisRayF = SolarRayM with { ActionId = ActionId.SolarRay_81AD };
    internal static readonly EnemyAction DynamisRaySecondM = new(ActionId.SolarRay_7B01)
    {
        Effects = [Damage(MagicVulns with { TankInvulnerabilityCoversVulnerability = true }, TankBuster)],
        DeathExplanation = "太阳射线第二击需要换坦或使用无敌。两次圆形范围都应避开队友。",
    };
    internal static readonly EnemyAction DynamisRaySecondF = DynamisRaySecondM with { ActionId = ActionId.SolarRay_7B02 };
    internal static readonly EnemyAction BlindFaithCast = new(ActionId.BlindFaith) { Cast = new() { ListSelf = true } };
    internal static readonly EnemyAction BlindFaith = new(ActionId.BlindFaithEffect) { Effects = [Damage()] };
    internal static readonly EnemyAction BlindFaithTransition = BlindFaith with
    {
        // A hidden control status would already block input at bar end. The
        // observed knockdown starts with the push in 32626's release instead.
        Timing = new() { ResolveSnapshotOffset = CastSpec.ActionEffectOffset, DamageDelay = 1 - CastSpec.ActionEffectOffset },
        Effects = [Damage(), ApplyStatus(StatusId.DownForTheCount, 54.66f, entryParam: 0xC7)],
    };
    internal static readonly EnemyAction BlindFaithWipe = new(ActionId.BlindFaithFail)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "盲信读条结束时欧米茄的体力未降至 20% 以下。",
    };

    internal static readonly EnemyAction SagittariusArrow = new(ActionId.SagittariusArrow)
    {
        Cast = new() { OmenDelay = P2PartySynergy.TopP2Limitless.ArrowOmenDelay },
        Effects = [Damage(Lethal)],
        DeathExplanation = "未避开欧米茄射手天箭的直线。",
    };

    internal static readonly EnemyAction BladedanceHit = new(ActionId.BladedanceHit)
    {
        Area = new() { Size = MathF.PI / 4 },
        Effects = [OnTarget(Damage(TankBuster)), OnOthers(Damage(Lethal))],
        DeathExplanation = "欧米茄刀光剑舞需要由坦克接线，将扇形带离人群。",
    };

    internal static readonly EnemyAction OptimizedMeteor = new(ActionId.OptimizedMeteorHit)
    {
        Effects = [Damage()],
    };

    internal static readonly EnemyAction CosmoMemoryP2 = new(ActionId.CosmoMemoryP2)
    {
        Effects = [Damage()],
    };

    internal static readonly EnemyAction LaserShower = new(ActionId.LaserShower)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "激光骤雨读条结束前未击破双体。",
    };

    internal static readonly EnemyAction ColossalBlow = new(ActionId.ColossalBlow)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "未避开手臂的巨能爆散。",
    };

    private static EnemyAction Repeater(uint action, float inner) => new(action)
    {
        Area = new() { Size = inner },
        Effects = [Damage(Lethal)],
        DeathExplanation = "进入了速射式波动炮正在结算的圆环。",
    };

    internal static readonly EnemyAction[] WaveRepeater =
    [
        Repeater(ActionId.WaveRepeaterFirst, 0),
        Repeater(ActionId.WaveRepeaterSecond, 6),
        Repeater(ActionId.WaveRepeaterThird, 12),
        Repeater(ActionId.WaveRepeaterFourth, 18),
    ];

    internal static readonly EnemyAction SniperCannon = new(ActionId.SniperCannon)
    {
        Effects = [OnTarget(Damage(MagicVulns)), OnOthers(Damage(Lethal)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "狙击式波动炮必须单独承受。",
    };

    internal static readonly EnemyAction HighPoweredSniperCannon = new(ActionId.HighPoweredSniperCannon)
    {
        Effects = [Damage(MagicVulns, split: Stack(2)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "狙击式大功率波动炮需要两人分摊。",
    };

    internal static readonly EnemyAction HelloWorld = new(ActionId.HelloWorld) { Effects = [Damage()] };
    internal static readonly EnemyAction Overflow = new(ActionId.CriticalOverflowBug)
    {
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, .96f)],
        DeathExplanation = "严重错误：上溢的两个大圈不能重叠。",
    };
    internal static readonly EnemyAction Synchronization = new(ActionId.CriticalSynchronizationBug)
    {
        Effects = [Damage(MagicVulns, split: Stack(2)), ApplyStatus(StatusId.MagicVulnerabilityUp, .96f)],
        DeathExplanation = "严重错误：同步需要分摊，并避开其他大圈和分摊。",
    };

    internal static readonly EnemyAction UnderflowTower = BugTower(ActionId.UnderflowTower, StatusId.LatentUnderflow);
    internal static readonly EnemyAction PerformanceTower = BugTower(ActionId.PerformanceTower, StatusId.LatentPerformance);
    internal static readonly EnemyAction UnderflowTowerEmpty = TowerFailure(ActionId.UnderflowTowerEmpty, "红塔无人承受。");
    internal static readonly EnemyAction PerformanceTowerEmpty = TowerFailure(ActionId.PerformanceTowerEmpty, "蓝塔无人承受。");
    internal static readonly EnemyAction LatentUnderflowExpired = TowerFailure(ActionId.LatentUnderflowExpired, "红塔的潜在错误到期前，下溢没有在本人身上结算。");
    internal static readonly EnemyAction LatentPerformanceExpired = TowerFailure(ActionId.LatentPerformanceExpired, "蓝塔的潜在错误到期前，性能没有在本人身上结算。");
    private static EnemyAction TowerFailure(uint action, string explanation) => new(action)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = explanation,
    };

    private static EnemyAction BugTower(uint action, ushort latent) => new(action)
    {
        Timing = new() { DamageDelay = .93f },
        Effects = [ApplyStatus(latent, 10, delayToEffectResult: true)],
    };

    internal static readonly EnemyAction Underflow = BugExplosion(ActionId.CriticalUnderflowBug, StatusId.LatentUnderflow);
    internal static readonly EnemyAction Performance = BugExplosion(ActionId.CriticalPerformanceBug, StatusId.LatentPerformance);
    private static EnemyAction BugExplosion(uint action, ushort latent) => new(action)
    {
        // 31578/31579 clear the carrier's latent defect without an HP hit.
        Effects = [OnTarget(RemoveStatus(latent)), OnOthers(Damage(Lethal))],
        DeathExplanation = "严重错误：下溢和性能爆发时需要远离队友。",
    };

    internal static readonly EnemyAction CriticalError = new(ActionId.CriticalError)
    {
        CaptureActorState = true,
        Effects = [Damage(), RemoveStatus(StatusId.DebugOverflow)],
    };
    internal static readonly EnemyAction IonEfflux = new(ActionId.IonEfflux)
    {
        Effects = [Damage(Lethal)],
        PiercesTankProtection = true,
        DeathExplanation = "未在离子流出前击破最终欧米茄。",
    };

    // -- Sword/shield/leg/staff body forms --
    public static readonly EnemyAction EfficientBladework = new(ActionId.EfficientBladework)
    {
        Cast = new() { OmenDelay = Duration.OmegaAttackOmenDelay, AnimationLock = 3.1f },
        Timing = new() { DamageDelay = 0.9f },
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction BeyondStrength = new(ActionId.BeyondStrength)
    {
        Cast = new() { OmenDelay = Duration.OmegaAttackOmenDelay, AnimationLock = 3.1f },
        Area = new() { Size = Geometry.BeyondStrengthSafeRadius },
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction OptimizedBlizzardIII = new(ActionId.OptimizedBlizzardIII)
    {
        Cast = new() { OmenDelay = Duration.OmegaAttackOmenDelay, AnimationLock = 3.1f },
        Timing = new() { DamageDelay = 1.14f },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    // Visual only: the two helpers' SuperliminalSteelL/R deal the damage.
    public static readonly EnemyAction SuperliminalSteel = new(ActionId.SuperliminalSteel)
    {
        Cast = new() { AnimationLock = 3.1f },
    };

    public static readonly EnemyAction SuperliminalSteelL = SuperliminalSteelSide(ActionId.SuperliminalSteelOmenL);
    public static readonly EnemyAction SuperliminalSteelR = SuperliminalSteelSide(ActionId.SuperliminalSteelOmenR);

    private static EnemyAction SuperliminalSteelSide(uint actionId) => new(actionId)
    {
        Cast = new() { OmenDelay = Duration.OmegaAttackOmenDelay, AnimationLock = 1.1f },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction BeyondDefense = new(ActionId.BeyondDefenseAOE)
    {
        Effects =
        [
            OnOthers(Damage(Lethal)),
            OnTarget(Damage()),
            OnTarget(ApplyRuin(ComeRuin, 2, 6.96f)),
        ],
    };

    public static readonly EnemyAction PilePitch = new(ActionId.PilePitch)
    {
        Effects = [Damage(MagicVulns, split: Stack(3)), ApplyRuin(ComeRuin, 2, 6.96f)],
    };

    public static readonly EnemyAction Discharger = new(ActionId.Discharger)
    {
        Cast = new() { AnimationLock = 3.1f },
        Timing = new() { DamageDelay = 0.77f },
        Effects = [Knockback(KnockbackId.Discharger, knockbackDelay: 0.73f)],
    };

    public static readonly EnemyAction OptimizedFireIII = new(ActionId.OptimizedFireIII)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.62f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
    };

    // -- Wave Cannon / Oversampled / Diffuse --
    public static readonly EnemyAction OversampledWaveCannon = new(ActionId.OversampledWaveCannonAoe)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.64f },
        Effects =
        [
            Damage(MagicVulns),
            ApplyRuin(ComeRuin, 2, 6.96f),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 4.96f),
        ],
    };

    public static readonly EnemyAction WaveCannon = new(ActionId.WaveCannonAoe)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.66f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
    };

    public static readonly EnemyAction WaveCannonP4Protean = new(ActionId.WaveCannonP4Protean)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.64f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "P4 波动炮直线重叠。",
    };

    internal static readonly EnemyAction WaveCannonP4Repeat = new(ActionId.WaveCannonP4Repeat)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "未离开八方向波动炮留下的直线。",
    };

    internal static readonly EnemyAction BlueScreen = new(ActionId.BlueScreenEffect) { Effects = [Damage()] };
    internal static readonly EnemyAction BlueScreenWipe = new(ActionId.BlueScreenFail)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "蓝屏读条结束时最终欧米茄的体力未降至 20% 以下。",
    };

    public static readonly EnemyAction WaveCannonP4Stack = new(ActionId.WaveCannonP4Stack)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.66f },
        Effects = [Damage(MagicVulns, split: Stack(4)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "P4 波动炮分摊人数不足。",
    };

    public static readonly EnemyAction DiffuseWaveCannon = new(ActionId.OmegaDiffuseWaveCannonAOE)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { Size = MathF.PI / 3f },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    // -- Omega-specific --
    public static readonly EnemyAction RunMiOmegaVersion = new(ActionId.RunMiOmegaVersion)
    {
        Cast = new() { AnimationLock = 3.1f },
        Timing = new() { DamageDelay = 1.16f },
        Effects = [Damage(MagicVulns)],
    };

    public static readonly EnemyAction Blaster = new(ActionId.BlasterAoe)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.627f },
        Effects =
        [
            Damage(MagicVulns),
            ApplyRuin(ComeRuin, 2, 10.96f),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 4.96f),
            ApplyStatus(StatusId.HPPenalty, 3f, delayToEffectResult: true),
        ],
    };

    // -- Towers --
    public static readonly EnemyAction StorageViolationSolo = StorageViolation(ActionId.StorageViolationSolo, 0.63f);
    public static readonly EnemyAction StorageViolationPair = StorageViolation(ActionId.StorageViolationPair, 0.66f);
    internal static bool CanSoakProgramLoop(SimCharacter member) => member.HasStatus(StatusId.Looper);
    internal static readonly EnemyAction ProgramLoopTower = StorageViolationSolo with
    {
        Area = new() { AdjustTargets = (_, hits) => hits.Where(CanSoakProgramLoop).ToArray() }
    };

    private static EnemyAction StorageViolation(uint actionId, float damageDelay) => new(actionId)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = damageDelay },
        Effects =
        [
            Damage(MagicVulns),
            ApplyRuin(ComeRuin, 2, 10.96f),
            RemoveStatus(StatusId.Looper),
        ],
    };

    public static readonly EnemyAction StorageViolationObliteration = new(ActionId.StorageViolationObliteration)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.67f },
        Effects = [Damage(MagicVulns, Lethal)],
        DeathExplanation = "tower unfilled",
    };

    // -- Hyper Pulse --
    public static readonly EnemyAction HyperPulseSigma = new(ActionId.HyperPulseSigma)
    {
        Cast = new() { AnimationLock = 2.1f },
        Timing = new() { DamageDelay = 0.48f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 4.96f)],
    };

    public static readonly EnemyAction HyperPulseCharging = new(ActionId.HyperPulseDeltaCharging)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction HyperPulseShoot = new(ActionId.HyperPulseDeltaShoot)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    // -- Delta-specific --
    public static readonly EnemyAction RunMiDeltaVersion = new(ActionId.RunMiDeltaVersion)
    {
        Effects = [Damage(MagicVulns)],
    };

    public static readonly EnemyAction DeltaExplosion = new(ActionId.DeltaExplosion)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction DeltaUnmitigatedExplosion = new(ActionId.DeltaUnmitigatedExplosion)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction SwivelCannonLeft = SwivelCannon(ActionId.SwivelCannonL, MathF.PI / 2);
    public static readonly EnemyAction SwivelCannonRight = SwivelCannon(ActionId.SwivelCannonR, -MathF.PI / 2);

    private static EnemyAction SwivelCannon(uint actionId, float rotation) => new(actionId)
    {
        Cast = new() { OmenDelay = 8.5f, Rotation = rotation },
        Area = new() { Size = Geometry.SwivelCannonHalfAngle },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction HwTetherBreak = new(ActionId.HwTetherBreak)
    {
        Effects =
        [
            Damage(MagicVulns),
            ApplyRuin(ComeRuin, 3, Duration.HwTetherBreakStack),
            ApplyStatus(StatusId.MagicVulnerabilityUpMini, Duration.HwTetherBreakStack),
        ],
    };

    public static readonly EnemyAction HwTetherFail = new(ActionId.HwTetherFail)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    // -- Sigma-specific --
    public static readonly EnemyAction RunMiSigmaVersion = new(ActionId.RunMiSigmaVersion)
    {
        Cast = new() { AnimationLock = 3.1f },
        Timing = new() { DamageDelay = 1.03f },
        Effects = [Damage(MagicVulns)],
    };

    public static readonly EnemyAction RearLasersCharging = new(ActionId.RearLasersCharging)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction RearLasersShoot = new(ActionId.RearLasersShoot)
    {
        Effects = [Damage(MagicVulns, Lethal)],
    };

    // -- Hello World --
    public static readonly EnemyAction HelloWorldFail = new(ActionId.HelloWorldFail)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(MagicVulns, Lethal)],
        DeathExplanation = "Failed Hello World mechanic",
    };

    public static readonly EnemyAction HelloNearWorld = HelloWorldSoak(ActionId.HelloNearWorld, 0.63f);
    public static readonly EnemyAction HelloNearWorldJump = HelloWorldSoak(ActionId.HelloNearWorldJump, 0.61f);
    public static readonly EnemyAction HelloDistantWorld = HelloWorldSoak(ActionId.HelloDistantWorld, 0.63f);
    public static readonly EnemyAction HelloDistantWorldJump = HelloWorldSoak(ActionId.HelloDistantWorldJump, 0.61f);

    private static EnemyAction HelloWorldSoak(uint actionId, float damageDelay) => new(actionId)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = damageDelay },
        Effects =
        [
            Damage(MagicVulns),
            ApplyStatus(StatusId.QuickeningDynamis, 0f),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 4.96f),
        ],
    };

    // -- Optical Unit --
    public static readonly EnemyAction OpticalLaser = new(ActionId.OpticalLaser)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    // -- P2 Party Synergy --
    public static readonly EnemyAction Spotlight = new(ActionId.Spotlight)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = 0.6f },
        Effects = [Damage(MagicVulns, split: Stack(4)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
    };

    // -- P6 Alpha Omega --
    // Tank LB statuses have an explicit source. Use the status actually
    // received at impact, including its duration and distance checks.
    private sealed class TankLimitBreakCheck : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, System.Collections.Generic.IReadOnlyList<SimCharacter> hits)
        {
            foreach (var member in hits)
            {
                var protectedMember = member.ActiveStatuses.Any(s => s.StatusId is 196 or 863 or 864 or 1931);
                Damage(protectedMember ? null : Lethal).Apply(ctx, [member]);
            }
        }
    }

    internal static readonly EnemyAction FinalMemory = new(ActionId.CosmoMemory)
    {
        Timing = new() { DamageDelay = 2 + CastSpec.ActionEffectOffset },
        Effects = [new TankLimitBreakCheck()],
        DeathExplanation = "宇宙记忆命中时未获得坦克三级极限技保护。",
    };
    internal static readonly EnemyAction MagicNumber = new(ActionId.MagicNumber)
    {
        Effects = [new TankLimitBreakCheck(), ApplyImpactStatus(StatusId.MagicNumber, 6)],
        Timing = new() { DamageDelay = 2 + CastSpec.ActionEffectOffset },
        DeathExplanation = "魔数命中时未获得坦克三级极限技保护。",
    };
    internal static readonly EnemyAction FlashGale = new(ActionId.FlashGale)
    {
        Timing = new() { DamageDelay = .625f },
        Effects = [new FlashGaleDamage(), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "闪电烈风应由主仇恨与最远的两名坦克分开承受。",
    };

    private sealed class FlashGaleDamage : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            if (ctx.Numbers is TopEncounterNumbers { ConfirmsIncomingDamage: true })
            {
                Damage(MagicVulns).Apply(ctx, hits);
                return;
            }
            OnTarget(Damage(MagicVulns, TankBuster)).Apply(ctx, hits);
            OnOthers(Damage(Lethal)).Apply(ctx, hits);
        }
    }

    internal static readonly EnemyAction CosmoDiveTank = new(ActionId.CosmoDive_7BA7)
    {
        Timing = new() { DamageDelay = .625f },
        Effects = [OnTarget(Damage(MagicVulns, TankBuster)), OnOthers(Damage(Lethal)),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "宇宙龙炎的两次单体范围攻击需要由两名坦克靠近首领并分开承受。",
    };
    internal static readonly EnemyAction CosmoDiveStack = new(ActionId.CosmoDive_7BA8)
    {
        Timing = new() { DamageDelay = .625f },
        Effects = [Damage(MagicVulns, split: Stack(6)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "宇宙龙炎以第三近的队员为中心，需要六人分摊。",
    };
    internal static readonly EnemyAction UnlimitedFirst = new(ActionId.WaveCannon_7BAD)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "未避开限制解除的移动爆炸。",
    };
    internal static readonly EnemyAction UnlimitedNext = UnlimitedFirst with { ActionId = ActionId.WaveCannon_7BAE };
    internal static readonly EnemyAction UnlimitedPuddle = new(ActionId.WaveCannon_7BAF)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "未离开限制解除的脚下范围。",
    };
    internal static readonly EnemyAction MeteorPuddle = new(ActionId.MeteorPuddle)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "未离开宇宙流星的脚下范围。",
    };
    internal static readonly EnemyAction MeteorSpread = new(ActionId.MeteorSpread)
    {
        Timing = new() { DamageDelay = .624f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)],
        DeathExplanation = "宇宙流星的两批圆形点名需要八人分散。",
    };
    internal static readonly EnemyAction MeteorStack = new(ActionId.MeteorStack)
    {
        Timing = new() { DamageDelay = .667f },
        Effects = [Damage(MagicVulns, split: Stack(5))],
        DeathExplanation = "没有距离衰减标记的五人需要分摊宇宙流星。",
    };
    internal static readonly EnemyAction MeteorFlare = new(ActionId.MeteorFlare)
    {
        Timing = new() { DamageDelay = .667f },
        Effects = [new MeteorFlareEffect()],
    };

    private sealed class MeteorFlareEffect : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            var effect = ctx.Numbers is TopEncounterNumbers numbers && numbers.Hit(ctx.Action, ctx.Caster) is { } splash
                ? new DamageEffect(VulnSpec.None, Normal, Each, null, (_, member) =>
                    member == ctx.Target ? TopEncounterNumbers.MarkedMeteor : splash)
                : Damage();
            effect.Apply(ctx, hits);
        }
    }

    internal static readonly EnemyAction MeteorExplosion = new(ActionId.MeteorExplosion)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "宇宙流星结束前未击破全部陨石。",
    };
    public static readonly EnemyAction CosmoArrow = new(ActionId.CosmoArrow)
    {
        Cast = new() { AnimationLock = 8.1f },
    };

    public static readonly EnemyAction Inhale = new(ActionId.Inhale)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    public static readonly EnemyAction CosmoArrowOmen = new(ActionId.CosmoArrowOmen)
    {
        Cast = new() { OmenDelay = 2.0f, AnimationLock = 2.1f },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction CosmoArrowLine = new(ActionId.CosmoArrowDamage)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(MagicVulns, Lethal)],
    };

    public static readonly EnemyAction AlphaOmegaWaveCannon = new(ActionId.WaveCannon_7BA9)
    {
        Cast = new() { AnimationLock = 0.2f },
    };

    public static readonly EnemyAction WaveCannonProtean = new(ActionId.WaveCannonProtean)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = .625f },
        Effects = [Damage(MagicVulns), ApplyStatus(StatusId.MagicVulnerabilityUp, 2.5f)],
    };

    public static readonly EnemyAction WaveCannonWildCharge = new(ActionId.WaveCannonWildCharge)
    {
        Cast = new() { AnimationLock = 4.1f },
        Timing = new() { DamageDelay = .8f },
        Effects = [Damage(MagicVulns, split: WildCharge(front: 2, min: 8, frontHit: TankBuster))],
    };
}
