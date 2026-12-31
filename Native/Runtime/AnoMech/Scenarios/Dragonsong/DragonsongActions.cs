using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using static AnoMech.Core.EnemyActions.Distribution;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Severity;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

// Shapes and cast times come from the Action sheet; only what it lacks is set here. Damage is
// coarse (upstream Severity): a hit on someone already carrying the action's vulnerability kills.
// Unmeasured animation locks and damage delays retain the framework defaults.
public static class DragonsongActions
{
    private static readonly VulnSpec VulnToMagic = VulnerableTo(StatusId.MagicVulnerabilityUp);
    private static readonly VulnSpec VulnToPhysical = VulnerableTo(StatusId.PhysicalVulnerabilityUp);
    private static readonly IEnemyActionEffect MagicVuln = ApplyStatus(StatusId.MagicVulnerabilityUp, 1.5f);

    // -- P1 Ser Adelphel, Ser Grinnaux and Ser Charibert --

    public static readonly EnemyAction HoliestOfHoly = new(ActionId.HoliestOfHoly)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage()],
    };

    // Interruptible; the strategy's tank interrupts it.
    public static readonly EnemyAction HoliestHallowing = new(ActionId.HoliestHallowing)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // Safe within 6y of Ser Grinnaux.
    public static readonly EnemyAction EmptyDimension = new(ActionId.EmptyDimension)
    {
        Cast = new() { AnimationLock = 2.1f },
        Area = new() { Size = 6f },
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction FullDimension = new(ActionId.FullDimension)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(Lethal)],
    };

    // An 8y-wide charge at the tether holder; whoever stands in its path takes the buster too.
    public static readonly EnemyAction HolyShieldBash = new(ActionId.HolyShieldBash)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(VulnToPhysical with { MatchAnySource = true }, TankBuster)],
        DeathExplanation = "stood in Holy Shield Bash's path, or held its tether without being a tank",
    };

    // Six 90° cones from Ser Adelphel at the bashed player.
    public static readonly EnemyAction HolyBladedanceHit = new(ActionId.HolyBladedanceAoe)
    {
        Cast = new() { AnimationLock = 0.4f, FaceTarget = true },
        Area = new() { Size = MathF.PI / 4f },
        Effects = [Damage(TankBuster)],
        DeathExplanation = "caught in Holy Bladedance",
    };

    // Shared by everyone but the bashed tank.
    public static readonly EnemyAction Heavensblaze = new(ActionId.Heavensblaze)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(split: Stack(7))],
    };

    // From the center through each marked player, 8y wide; leaves a tear at the wall.
    public static readonly EnemyAction HyperdimensionalSlashLaser = new(ActionId.HyperdimensionalSlashLaser)
    {
        Cast = new() { AnimationLock = 0.6f },
        Effects = [Damage(VulnToMagic), MagicVuln],
        DeathExplanation = "hit by two Hyperdimensional Slashes",
    };

    // A 120° cone at the nearest unmarked player, shared by the unmarked four.
    public static readonly EnemyAction HyperdimensionalSlashCone = new(ActionId.HyperdimensionalSlashCone)
    {
        Cast = new() { AnimationLock = 0.6f },
        Area = new() { Size = MathF.PI / 3f },
        Effects = [Damage(VulnToMagic), MagicVuln],
        DeathExplanation = "a marked player in the Hyperdimensional Slash cone",
    };

    // A tear lashes out at anyone within 9y of it.
    public static readonly EnemyAction DimensionalTorsion = new(ActionId.DimensionalTorsion)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood within 9y of an Aetherial Tear",
    };

    // Two tears within 9y of each other wipe the raid.
    public static readonly EnemyAction DimensionalPurgation = new(ActionId.DimensionalPurgation)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "two Aetherial Tears were left within 9y of each other",
    };

    // UNVERIFIED push speed: no Knockback row is mapped for DSR yet.
    public static readonly EnemyAction FaithUnmoving = new(ActionId.FaithUnmoving)
    {
        Cast = new() { AnimationLock = 2.1f },
        KeepPracticeKnockback = true,
        Effects = [Damage(), Push(16f, 20f, resistance: KnockbackResistance.Resistible)],
    };

    // A 6y-wide charge; the spheres it leaves explode after it.
    public static readonly EnemyAction ShiningBlade = new(ActionId.ShiningBlade)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction BrightFlare = new(ActionId.BrightFlare)
    {
        Cast = new() { AnimationLock = 0.6f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in a Brightsphere's explosion",
    };

    // 5y around Ser Adelphel's target.
    public static readonly EnemyAction Execution = new(ActionId.Execution)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(TankBuster)],
        DeathExplanation = "stood within 5y of the tank at Execution",
    };

    public static readonly EnemyAction Heavensflame = new(ActionId.Heavensflame)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // 10y around every player; two overlapping kill.
    public static readonly EnemyAction HeavensflameAoe = new(ActionId.HeavensflameAoe)
    {
        Effects = [Damage(VulnToMagic), MagicVuln],
        DeathExplanation = "overlapped another player's Heavensflame",
    };

    // -- P1.5 Pure of Heart --

    public static readonly EnemyAction PlanarPrison = new(ActionId.PlanarPrison)
    {
        Effects = [Damage()],
    };

    // The prison's wall, on whoever leaves it.
    public static readonly EnemyAction PlanarPrisonWall = new(ActionId.PlanarPrisonWall)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "left the Planar Prison",
    };

    public static readonly EnemyAction PureOfHeart = new(ActionId.PureOfHeart)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage()],
    };

    // At the two players nearest Ser Charibert; the hit carry Skyblind and must not take another.
    // UNVERIFIED half-angle (BossMod's 15°).
    public static readonly EnemyAction Brightwing = new(ActionId.Brightwing)
    {
        Cast = new() { AnimationLock = 0.6f },
        Area = new() { Size = MathF.PI / 12f },
        Effects = [Damage(VulnToMagic), ApplyStatus(StatusId.Skyblind, SkyblindSeconds), ApplyStatus(StatusId.MagicVulnerabilityUp, 30f)],
        DeathExplanation = "took a second Brightwing",
    };

    // Skyblind's status, then the 2.5s puddle where it ran out: cactbot's 7.9s from cone to puddle.
    public const float SkyblindSeconds = 5.4f;

    public static readonly EnemyAction Skyblind = new(ActionId.Skyblind)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood in a Skyblind puddle",
    };

    // -- P2 King Thordan --

    public static readonly EnemyAction AscalonsMercyConcealed = new(ActionId.AscalonsMercyConcealed)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // A 30° baited ground cone locked onto each player's bearing when 25544 completes; avoidable and lethal.
    public static readonly EnemyAction AscalonsMercyConcealedAoe = new(ActionId.AscalonsMercyConcealedAoe)
    {
        Cast = new() { AnimationLock = 0.6f },
        Area = new() { Size = MathF.PI / 12f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in an Ascalon's Mercy Concealed cone",
    };

    // 60° cone at the tank. UNVERIFIED angle.
    public static readonly EnemyAction AscalonsMight = new(ActionId.AscalonsMight)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { Size = MathF.PI / 6f },
        // Heavenly Heel's physical vulnerability makes it lethal: the tank swap exists for that.
        Effects = [Damage(VulnerableTo(StatusId.PhysicalVulnerabilityUp) with { TankInvulnerabilityCoversVulnerability = true }, TankBuster)],
        DeathExplanation = "stood in front of King Thordan for Ascalon's Might, or took it with Heavenly Heel's vulnerability",
    };

    public static readonly EnemyAction StrengthOfTheWard = new(ActionId.StrengthOfTheWard)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    public static readonly EnemyAction LightningStorm = new(ActionId.LightningStorm)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // 5y on every player.
    public static readonly EnemyAction LightningStormAoe = new(ActionId.LightningStormAoe)
    {
        Effects = [Damage(VulnToMagic), MagicVuln],
        DeathExplanation = "overlapped another player's Lightning Storm",
    };

    // 52y long, 16y wide, through the middle. The three lines (the "star") show only late in the 5.7s
    // bar: video 2 has none at P2 40.3 and all three at 40.6, video 1 the same, Mogu at ~97% of the
    // bars; the casts begin at 35.9 in all three kills. Retail's ActorCast carries the delay.
    public static readonly EnemyAction SpiralThrust = new(ActionId.SpiralThrust)
    {
        Cast = new() { AnimationLock = 2.1f, OmenDelay = 4.5f },
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction HeavyImpactFirst = new(ActionId.HeavyImpactFirst)
    {
        Cast = new() { AnimationLock = 0.6f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in a Heavy Impact ring",
    };

    // The four outer rings, each 6y wide and starting where the last ended.
    public static readonly EnemyAction[] HeavyImpactRings =
    [
        .. new[] { 6f, 12f, 18f, 24f }.Select((inner, i) => new EnemyAction(ActionId.HeavyImpactFirst + 1 + (uint)i)
        {
            Area = new() { Size = inner },
            Effects = [Damage(Lethal)],
            DeathExplanation = "caught in a Heavy Impact ring",
        }),
    ];

    public static readonly EnemyAction DragonsRage = new(ActionId.DragonsRage)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // 8y, shared by everyone but the three leapers.
    public static readonly EnemyAction DragonsRageAoe = new(ActionId.DragonsRageAoe)
    {
        Effects = [Damage(split: Stack(5))],
    };

    // 24y around each blue-marked player.
    public static readonly EnemyAction SkywardLeap = new(ActionId.SkywardLeap)
    {
        // Use the short physical window of the P5 leap variant. P2 duration is approximate.
        Effects = [Damage(VulnToMagic), MagicVuln, ApplyStatus(StatusId.PhysicalVulnerabilityUp, 3f)],
        DeathExplanation = "inside another player's Skyward Leap",
    };

    public static readonly EnemyAction Conviction = new(ActionId.Conviction)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // A 3y tower; an empty one sets off Eternal Conviction.
    public static readonly EnemyAction ConvictionAoe = new(ActionId.ConvictionAoe)
    {
        Effects = [Damage()],
    };

    // The stepped tell is visible in the reference. Six 1y increments are an estimate.
    public static readonly EnemyAction DimensionalCollapseAoe = new(ActionId.DimensionalCollapseAoe)
    {
        Area = new() { Range = 9f, CircleOmenSteps = 6 },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in a Dimensional Collapse void zone",
    };

    public static readonly EnemyAction EternalConviction = new(ActionId.EternalConviction)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a Conviction tower was left empty",
    };

    public static readonly EnemyAction AncientQuaga = new(ActionId.AncientQuaga)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage()],
    };

    public static readonly EnemyAction HeavenlyHeel = new(ActionId.HeavenlyHeel)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(TankBuster), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 10f)],
    };

    // -- P2 Sanctity of the Ward --

    public static readonly EnemyAction SanctityOfTheWard = new(ActionId.SanctityOfTheWard)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    public static readonly EnemyAction DragonsGaze = new(ActionId.DragonsGaze)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // The eye beyond the wall and Thordan on the rim: whoever faces either within 45° dies.
    public static readonly EnemyAction DragonsGazeAoe = new(ActionId.DragonsGazeAoe)
    {
        Effects = [Gaze(lookAway: true)],
        DeathExplanation = "looked at the dragon's eye",
    };

    public static readonly EnemyAction DragonsGlory = new(ActionId.DragonsGlory)
    {
        Effects = [Gaze(lookAway: true)],
        DeathExplanation = "looked at King Thordan",
    };

    // A 6y-wide charge along the rim.
    public static readonly EnemyAction SanctityShiningBlade = new(ActionId.SanctityShiningBlade)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in a Shining Blade charge",
    };

    // 6y, shared by four.
    public static readonly EnemyAction SacredSever = new(ActionId.SacredSever)
    {
        Cast = new() { AnimationLock = 0.6f },
        Effects = [Damage(split: Stack(4))],
    };

    // -- P2 ending --

    public static readonly EnemyAction UltimateEndAoe = new(ActionId.UltimateEndAoe)
    {
        Effects = [Damage()],
    };

    public static readonly EnemyAction AethericBurstP2 = new(ActionId.AethericBurstP2)
    {
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction AethericBurstP5 = new(ActionId.AethericBurstP5)
    {
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction MeteorImpact = new(ActionId.MeteorImpact)
    {
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction RevengeOfTheHordeP3 = new(ActionId.RevengeOfTheHordeP3)
    {
        Effects = [Damage(Lethal)],
    };

    public static readonly EnemyAction BroadSwingRightLeft = new(ActionId.BroadSwingRightLeft)
    {
        Cast = new() { AnimationLock = 3.1f },
    };

    public static readonly EnemyAction BroadSwingLeftRight = new(ActionId.BroadSwingLeftRight)
    {
        Cast = new() { AnimationLock = 3.1f },
    };

    // 120° cones out of Thordan, three in a row.
    public static readonly EnemyAction BroadSwingAoe = new(ActionId.BroadSwingAoe)
    {
        Area = new() { Size = MathF.PI / 3f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in Broad Swing",
    };

    // -- P2 Sanctity of the Ward, meteors (FFLogs: Sources/DSR/FFLogs/*/enemy-casts.tsv, P2 121-147s) --

    public static readonly EnemyAction HeavensStake = new(ActionId.HeavensStake)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // 7y at each intercardinal, 12y out; each leaves a fire void zone.
    public static readonly EnemyAction HeavensStakeAoe = new(ActionId.HeavensStakeAoe)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood in Heavens' Stake fire",
    };

    // UNVERIFIED inner radius (BossMod's 15y).
    public static readonly EnemyAction HeavensStakeDonut = new(ActionId.HeavensStakeDonut)
    {
        Area = new() { Size = 15f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood 15y+ from the middle for Heavens' Stake",
    };

    public static readonly EnemyAction HiemalStorm = new(ActionId.HiemalStorm)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // 7y on each of four players, shared with a partner (retail: every player takes exactly one); a
    // second storm on top kills.
    public static readonly EnemyAction HiemalStormAoe = new(ActionId.HiemalStormAoe)
    {
        Timing = new() { DamageDelay = .34f },
        Effects = [Damage(VulnerableTo(StatusId.IceResistanceDown)), ApplyStatus(StatusId.IceResistanceDown, 3f)],
        DeathExplanation = "caught in two Hiemal Storms",
    };

    public static readonly EnemyAction ConvictionMeteor = new(ActionId.ConvictionMeteor)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // 3y towers; the empty-tower check is the scenario's.
    public static readonly EnemyAction ConvictionMeteorAoe = new(ActionId.ConvictionMeteorAoe)
    {
        Effects = [Damage()],
    };

    public static readonly EnemyAction HolyComet = new(ActionId.HolyComet)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // Dropped at each Prey target every 1.42s; retail's hits land for 1-2k on everyone.
    public static readonly EnemyAction HolyCometAoe = new(ActionId.HolyCometAoe)
    {
        Cast = new() { ListSelf = true },
        Effects = [Damage()],
    };

    // Two comets within 5y of each other (BossMod's link range).
    public static readonly EnemyAction HolyImpact = new(ActionId.HolyImpact)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "two Holy Comets landed within 5y of each other",
    };

    public static readonly EnemyAction ConvictionFinal = new(ActionId.ConvictionFinal)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    public static readonly EnemyAction ConvictionFinalAoe = new(ActionId.ConvictionFinalAoe)
    {
        Effects = [Damage()],
    };

    // -- P3 Nidhogg (FFLogs P3) --

    private static readonly VulnSpec VulnToFire = VulnerableTo(StatusId.FireResistanceDown);
    private static readonly IEnemyActionEffect FireVuln = ApplyStatus(StatusId.FireResistanceDown, 12f);

    public static readonly EnemyAction FinalChorusAoe = new(ActionId.FinalChorusAoe)
    {
        Timing = new() { DamageDelay = .334f },
        Effects = [Damage()],
    };

    public static readonly EnemyAction DiveFromGrace = new(ActionId.DiveFromGrace)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // The 5y jump is physical. Only its marked player can survive it. No measured
    // knockback row is available for bystanders. Both debuffs start at release.
    public static readonly EnemyAction[] DarkJumps =
    [
        .. new[] { ActionId.DarkHighJump, ActionId.DarkSpineshatterDive, ActionId.DarkElusiveJump }.Select(id => new EnemyAction(id)
        {
            Timing = new() { DamageDelay = .58f, ConfirmStatusesOnRelease = true },
            Effects = [
                OnTarget(Damage(VulnToPhysical with { MatchAnySource = true }), ApplyImpactStatus(StatusId.FireResistanceDown, 12f),
                    ApplyImpactStatus(StatusId.PhysicalVulnerabilityUp, 3f)),
                OnOthers(Damage(Lethal)),
            ],
            DeathExplanation = "caught in another player's jump or jumped on with Physical Vulnerability Up",
        }),
    ];

    // Each 5y tower deals fire damage. Both debuffs start with the released tower.
    public static readonly EnemyAction DarkdragonDive = new(ActionId.DarkdragonDive)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .49f, ConfirmStatusesOnRelease = true },
        Effects = [Damage(VulnToFire with { MatchAnySource = true }), ApplyImpactStatus(StatusId.FireResistanceDown, 12f),
            ApplyImpactStatus(StatusId.PhysicalVulnerabilityUp, 7f)],
        DeathExplanation = "soaked a Darkdragon Dive while still burnt",
    };

    public static readonly EnemyAction DarkdragonDiveFail = new(ActionId.DarkdragonDiveFail)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a Darkdragon Dive tower was left without the right number of soakers",
    };

    // The four last towers. Use one mean release-to-HP delay per count for the staggered impacts.
    public static readonly EnemyAction[] DarkdragonDiveFor =
    [
        CountedTower(ActionId.DarkdragonDiveForOne, .49f),
        CountedTower(ActionId.DarkdragonDiveForTwo, .512f),
        CountedTower(ActionId.DarkdragonDiveForThree, .534f),
        CountedTower(ActionId.DarkdragonDiveForFour, .557f),
    ];

    private static EnemyAction CountedTower(uint actionId, float impactDelay) => DarkdragonDive with
    {
        ActionId = actionId,
        Timing = DarkdragonDive.Timing with { DamageDelay = CastSpec.ActionEffectOffset + impactDelay },
    };

    public static readonly EnemyAction GnashAndLash = new(ActionId.GnashAndLash) { Cast = new() { AnimationLock = 0.6f } };
    public static readonly EnemyAction LashAndGnash = new(ActionId.LashAndGnash) { Cast = new() { AnimationLock = 0.6f } };

    // 6y around the selected player. The recorded share represents five recipients.
    public static readonly EnemyAction EyeOfTheTyrant = new(ActionId.EyeOfTheTyrant)
    {
        Timing = new() { DamageDelay = .892f },
        Effects = [new SharedDamage(5)],
    };

    public static readonly EnemyAction GnashingWheel = new(ActionId.GnashingWheel)
    {
        Cast = new() { ListSelf = true },
        Timing = new() { DamageDelay = .89f },
        CaptureActorState = true,
        Effects = [new AvoidableHit(), ApplyImpactStatus(StatusId.DamageDown, 180f)],
        OnImpactStatusConfirmed = DragonsongFight.ConfirmWheel,
        DeathExplanation = "stood within 8y of Nidhogg for Gnashing Wheel",
    };

    public static readonly EnemyAction LashingWheel = GnashingWheel with
    {
        ActionId = ActionId.LashingWheel,
        Area = new() { Size = 8f },
        DeathExplanation = "stood more than 8y from Nidhogg for Lashing Wheel",
    };

    // 62y long, 8y wide, from a drake at whoever was nearest it when the cast began.
    public static readonly EnemyAction Geirskogul = new(ActionId.Geirskogul)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "caught in Geirskogul",
    };

    public static readonly EnemyAction Drachenlance = new(ActionId.Drachenlance) { Cast = new() { AnimationLock = 0.6f } };

    // 13y, 90° in front of Nidhogg.
    public static readonly EnemyAction DrachenlanceAoe = new(ActionId.DrachenlanceAoe)
    {
        Area = new() { Size = MathF.PI / 4f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in front of Nidhogg for Drachenlance",
    };

    // 5y tank buster on each tether.
    public static readonly EnemyAction SoulTether = new(ActionId.SoulTether)
    {
        Timing = new() { DamageDelay = 1.16f },
        Effects = [Damage(TankBuster)],
        DeathExplanation = "held a Soul Tether without being a tank, or stood beside the tank",
    };

    // -- P4 Eyes (FFLogs P4, BossMod P4Hatebound) --

    private static readonly VulnSpec VulnToPiercing = VulnerableTo(StatusId.PiercingResistanceDown);

    public static readonly EnemyAction Resentment = new(ActionId.Resentment)
    {
        Effects = [Damage(), ApplyImpactStatus(2951, 6f)],
        Timing = new() { DamageDelay = 1.3f },
        CaptureActorState = true,
    };

    public static readonly EnemyAction Hatebound = new(ActionId.Hatebound) { Cast = new() { AnimationLock = 0.6f } };

    // The P6-P7 interlude's raidwides: King Thordan's Shockwave and the Dragon-king's Alternative End
    // Each has an instant release and a mean .334s delay to the HP update
    // in the public DSR captures (486 matched recipients per action).
    public static readonly EnemyAction ShockwaveP7 = new(ActionId.ShockwaveP7)
    {
        Effects = [Damage(), ApplyImpactStatus(2951, 9f)],
        Timing = new() { DamageDelay = .334f },
        CaptureActorState = true,
    };

    public static readonly EnemyAction AlternativeEnd = new(ActionId.AlternativeEnd)
    {
        Effects = [Damage()],
        Timing = new() { DamageDelay = .334f },
    };

    // A yellow orb's 6y burst, shared by the two red players who pop it; burnt for 12s.
    public static readonly EnemyAction FlareNova = new(ActionId.FlareNova)
    {
        Effects = [Damage(VulnToFire, split: Stack(2)), FireVuln],
        DeathExplanation = "popped a yellow orb alone or while still burnt",
    };

    // A blue orb's 6y burst on its one popper; burnt for 12s.
    public static readonly EnemyAction FlareStar = new(ActionId.FlareStar)
    {
        Effects = [Damage(VulnToFire), FireVuln],
        DeathExplanation = "popped a blue orb while still burnt",
    };

    public static readonly EnemyAction FlareNovaFail = new(ActionId.FlareNovaFail)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a yellow orb grew to its end unpopped",
    };

    public static readonly EnemyAction FlareStarFail = new(ActionId.FlareStarFail)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a blue orb grew to its end unpopped",
    };

    public static readonly EnemyAction MirageDive = new(ActionId.MirageDive) { Cast = new() { AnimationLock = 0.6f } };

    // A drake's 4y dive on a red player; Piercing Resistance Down for 13s.
    public static readonly EnemyAction MirageDiveAoe = new(ActionId.MirageDiveAoe)
    {
        Effects = [Damage(VulnToPiercing), ApplyStatus(StatusId.PiercingResistanceDown, 13f)],
        DeathExplanation = "dived on (or beside a dive) while still pierced",
    };

    public static readonly EnemyAction SteepInRage = new(ActionId.SteepInRage)
    {
        Effects = [Damage()],
    };

    // -- P4.5 rescue (FFLogs P4.5) --

    // Ser Zephirin's 22y x 10y line at Haurchefant, who takes it under the tank's limit break.
    public static readonly EnemyAction SpearOfTheFury = new(ActionId.SpearOfTheFury)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood in Spear of the Fury",
    };

    // 40y pulses from the spear; every logged hit dealt 0 (the party is shielded), so they only show.
    public static readonly EnemyAction Shockwave = new(ActionId.Shockwave) { Effects = [] };

    // Ser Adelphel's flight onto Ser Charibert; shown, hits nobody.
    public static readonly EnemyAction BrightwingedFlight = new(ActionId.BrightwingedFlight) { Effects = [] };

    // -- P5 Wrath of the Heavens (FFLogs P5, BossMod P5WrathOfTheHeavens) --

    private static readonly IEnemyActionEffect MagicVulnLong = ApplyStatus(StatusId.MagicVulnerabilityUp, 12f);
    private static readonly IEnemyActionEffect PhysicalVulnShort = ApplyStatus(StatusId.PhysicalVulnerabilityUp, 3f);

    public static readonly EnemyAction Incarnation = new(ActionId.Incarnation) { Cast = new() { AnimationLock = 0.6f } };
    public static readonly EnemyAction DragonsEye = new(ActionId.DragonsEye) { Cast = new() { AnimationLock = 0.6f } };
    public static readonly EnemyAction WrathOfTheHeavens = new(ActionId.WrathOfTheHeavens) { Cast = new() { AnimationLock = 0.6f } };
    public static readonly EnemyAction KnightsOfTheRound = new(ActionId.KnightsOfTheRound) { Cast = new() { AnimationLock = 0.6f } };

    // 24y spread on the blue-marked player: Magic Vulnerability Up 12s and Physical 3s (logged).
    public static readonly EnemyAction SkywardLeapP5 = new(ActionId.SkywardLeapP5)
    {
        Effects = [Damage(VulnToMagic, Lethal, split: WildCharge(1, frontHit: Normal)), MagicVulnLong, PhysicalVulnShort],
        DeathExplanation = "within 24y of the Skyward Leap target",
    };

    // A 16y-wide charge from the knight to its tethered player; Magic Vulnerability Up 12s.
    public static readonly EnemyAction SpiralPierce = new(ActionId.SpiralPierce)
    {
        Effects = [Damage(VulnToMagic), MagicVulnLong],
        DeathExplanation = "in a second magic hit while vulnerable (Spiral Pierce)",
    };

    // Vedrfolnir's 60y x 10y line across the arena.
    public static readonly EnemyAction TwistingDive = new(ActionId.TwistingDive)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in Twisting Dive's line",
    };

    // Touching a twister throws the player off the arena.
    public static readonly EnemyAction TwisterTouched = new(ActionId.Twister)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "touched a twister",
    };

    // The six recorded 27535 hits do zero damage. They grant Thunderstruck
    // about a second after the same Darkscale release. It lasts 15 seconds.
    public static EnemyAction ChainLightning(IReadOnlyList<SimCharacter> marked) => new(ActionId.ChainLightning)
    {
        Area = new() { CastTypeOverride = CastType.Circle, AdjustTargets = (_, hits) => hits.Where(marked.Contains).ToArray() },
        Timing = new() { DamageDelay = .98f },
        Effects = [ApplyImpactStatus(StatusId.Thunderstruck, 15f)],
    };

    // 5y around each Thunderstruck player; anyone else in it dies.
    public static readonly EnemyAction ChainLightningAoe = new(ActionId.ChainLightningAoe)
    {
        Area = new() { CastTypeOverride = CastType.Circle, AdjustTargets = (ctx, hits) => hits.Where(m => m != ctx.Target).ToArray() },
        Effects = [Damage(Lethal)],
        DeathExplanation = "within 5y of another player's Chain Lightning",
    };

    public static readonly EnemyAction AscalonsMercyRevealed = new(ActionId.AscalonsMercyRevealed) { Cast = new() { AnimationLock = 0.6f } };

    // One 30° cone from King Thordan at every player; Physical Vulnerability Up 3s, so a second kills.
    public static readonly EnemyAction AscalonsMercyRevealedAoe = new(ActionId.AscalonsMercyRevealedAoe)
    {
        Area = new() { Size = MathF.PI / 12f },
        Effects = [Damage(VulnToPhysical), PhysicalVulnShort],
        DeathExplanation = "in two of Ascalon's Mercy Revealed's cones",
    };

    // Darkscale's and Vidofnir's 48y x 20y dives at the green-marked player.
    public static readonly EnemyAction CauterizeDarkscale = new(ActionId.CauterizeDarkscale)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in a dragon's Cauterize lane",
    };
    public static readonly EnemyAction CauterizeVidofnir = CauterizeDarkscale with { ActionId = ActionId.CauterizeVidofnir };

    // A 6y drop on the Liquid Heaven target, five times; the pool it leaves burns later.
    public static readonly EnemyAction LiquidHeaven = new(ActionId.LiquidHeaven)
    {
        Timing = new() { DamageDelay = 1.07f },
        Effects = [Damage(VulnToMagic)],
        DeathExplanation = "under Liquid Heaven while magic-vulnerable",
    };

    public static readonly EnemyAction AltarFlare = new(ActionId.AltarFlare) { Cast = new() { AnimationLock = 0.6f } };

    // 8y puddles, 4s, where the Altar Flare target stood.
    public static readonly EnemyAction AltarFlareAoe = new(ActionId.AltarFlareAoe)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "in an Altar Flare puddle",
    };

    // -- P5 Death of the Heavens (FFLogs P5, BossMod P5DeathOfTheHeavens) --

    public static readonly EnemyAction DeathOfTheHeavens = new(ActionId.DeathOfTheHeavens) { Cast = new() { AnimationLock = 0.6f } };
    public static readonly EnemyAction Deathstorm = new(ActionId.Deathstorm) { Effects = [] };
    public static readonly EnemyAction WingsOfSalvation = new(ActionId.WingsOfSalvation) { Cast = new() { AnimationLock = 0.6f } };
    // The 4y cleanse puddles; the hit itself does nothing.
    public static readonly EnemyAction WingsOfSalvationAoe = new(ActionId.WingsOfSalvationAoe) { Effects = [Damage(Lethal)], DeathExplanation = "stood in Wings of Salvation as it struck" };

    // Ser Guerrique's cast before the rings (the rings are P2's HeavyImpactFirst/HeavyImpactRings).
    public static readonly EnemyAction HeavyImpact = new(ActionId.HeavyImpact) { Cast = new() { AnimationLock = 0.6f } };

    // Ser Zephirin's 50y x 10y line.
    public static readonly EnemyAction SpearOfTheFuryP5 = new(ActionId.SpearOfTheFuryP5)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in Spear of the Fury's line",
    };

    public static readonly EnemyAction HolyMeteor = new(ActionId.HolyMeteor) { Cast = new() { AnimationLock = 0.6f } };

    // Doom running out.
    public static readonly EnemyAction DoomExpired = new(ActionId.Deathstorm)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "Doom ran out uncleansed",
    };

    // -- P6 Nidhogg and Hraesvelgr (FFLogs P6, BossMod P6*) --

    // A death the scenario judges itself (who stood where), dealt as a single-target hit with the
    // action's own animation.
    public static EnemyAction Fatal(uint actionId, string why) => new(actionId)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = why,
    };

    public static void Surrender(SimEnemy? thordan)
    {
        if (thordan is not { IsActive: true }) return;
        thordan.StopMoving();
        var action = Shown(ActionId.ThordanDefeated, 2f);
        thordan.Cast(action with { Cast = action.Cast with { ListSelf = true, FaceTarget = false } }, thordan);
    }

    public static EnemyAction Shown(uint actionId, float animationLock = 0.6f) => new(actionId)
    {
        Cast = new() { AnimationLock = animationLock },
        Effects = [],
    };

    // 20-35y around the centre.
    public static readonly EnemyAction SwirlingBlizzard = new(ActionId.SwirlingBlizzard)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { Size = 20f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "20y or more from the centre for Swirling Blizzard",
    };

    // In the three clears the final short tether at 21.1y took 55,222 before
    // shields. Stretched tethers at 23.3y and beyond took about 31k. The exact
    // transition and the curve inside it are unknown. Use one short-line estimate.
    internal const float BreathStretch = 23f;
    internal const float WyrmsbreathDamageDelay = .625f;
    internal static bool ShortBreath(SimCharacter dragon, SimCharacter player) =>
        DragonsongHelpers.Flat(dragon.Position - player.Position).LengthSquared() < BreathStretch * BreathStretch;

    private sealed class WyrmsbreathHit(bool fire) : IEnemyActionEffect
    {
        private readonly VulnSpec sameElement = VulnerableTo(fire ? StatusId.FireResistanceDown : StatusId.IceResistanceDown);

        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            var logged = ctx.Numbers?.Hit(ctx.Action, ctx.Caster);
            var effect = logged is { } hit
                ? new DamageEffect(sameElement, Normal, Each, null, (_, m) =>
                    ShortBreath(ctx.Caster, m) ? ShortLine(hit) : hit)
                : Damage(sameElement);
            effect.Apply(ctx, hits);
            foreach (var m in hits)
            {
                if (ctx.IsKilled(m) || !m.IsAlive()) continue;
                var opposite = fire ? StatusId.Freezing : StatusId.Boiling;
                if (m.HasStatus(opposite)) m.RemoveStatus(opposite);
                else ctx.AddStatus(m, fire ? StatusId.Boiling : StatusId.Freezing, P6Dragons.DragonsongP6State.BurnSeconds);
            }
        }

        // Keep the same ratio of recorded HP loss to raw damage. Normal hits
        // use LostFor(), so replacing the raw amount alone has no effect.
        private static IncomingHit ShortLine(IncomingHit hit)
        {
            var multiplier = 55_222d / hit.Other;
            uint Scale(uint n) => (uint)Math.Round(n * multiplier);
            return hit with { Other = 55_222, Tank = Scale(hit.Tank), OtherLost = Scale(hit.OtherLost), TankLost = Scale(hit.TankLost) };
        }
    }

    // Each of the six cones has its own real hit list. The first pairs overlap
    // opposite elements, whereas the second set must carry one into the dives.
    internal static EnemyAction Wyrmsbreath(bool fire) => new(fire ? ActionId.FlameBreath : ActionId.IceBreath)
    {
        Area = new() { Size = 8f * MathF.PI / 180f },
        Timing = new() { DamageDelay = WyrmsbreathDamageDelay },
        Effects = [new WyrmsbreathHit(fire), ApplyStatus(fire ? StatusId.FireResistanceDown : StatusId.IceResistanceDown, 3f),
            ApplyStatus(StatusId.PhysicalVulnerabilityUp, 10f, delayToEffectResult: true)],
        DeathExplanation = fire ? "被火焰吐息击中" : "被寒冰吐息击中",
    };

    // Both glowing: a 6y orb on each tank, shared by the two.
    public static readonly EnemyAction DarkOrb = new(ActionId.DarkOrb)
    {
        Effects = [Damage(TankBuster, split: Stack(2))],
        DeathExplanation = "in a dragon's orb without being a tank, or a tank took it alone",
    };
    public static readonly EnemyAction HolyOrb = DarkOrb with { ActionId = ActionId.HolyOrb };

    // One glowing: the other dragon's 15y solo buster and the glowing one's 15° cone at its tank.
    public static readonly EnemyAction StaggeringBreath = new(ActionId.StaggeringBreath)
    {
        Effects = [Damage(TankBuster)],
        DeathExplanation = "within 15y of the solo tank buster",
    };
    public static readonly EnemyAction DarkBreath = new(ActionId.DarkBreath)
    {
        Area = new() { Size = MathF.PI / 12f },
        Effects = [Damage(TankBuster)],
        DeathExplanation = "in front of a glowing dragon",
    };
    public static readonly EnemyAction HolyBreath = DarkBreath with { ActionId = ActionId.HolyBreath };

    // In a numerical run the party shares the recorded total. Preserve the
    // existing pass/fail drills' tolerance when there is no HP quote.
    private sealed class SharedDamage(int practiceMinimum, VulnSpec? vulnerability = null) : IEnemyActionEffect
    {
        private readonly IEnemyActionEffect practice = Damage(vulnerability ?? VulnSpec.None, split: Stack(practiceMinimum));
        private readonly IEnemyActionEffect numerical = Damage(vulnerability ?? VulnSpec.None);

        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits) =>
            (ctx.Numbers?.Hit(ctx.Action, ctx.Caster) is { ReferenceRecipients: > 0 } ? numerical : practice).Apply(ctx, hits);
    }

    private static readonly CastSpec FixedDragonHeading = new() { FaceTarget = false, KeepCastHeading = true };
    public static readonly EnemyAction MortalVowP6 = new(ActionId.MortalVowApply)
    {
        Cast = FixedDragonHeading,
        CaptureActorState = true,
        Timing = new() { DamageDelay = .89f, ConfirmStatusesOnRelease = true },
        Effects = [Damage(), new P6Dragons.DragonsongP6Vows.VowEffect()],
        DeathExplanation = "灭杀的誓言初次点名",
    };
    internal const float MortalVowPassDelay = .31f;
    public static EnemyAction PassMortalVow(SimCharacter giver) => MortalVowP6 with
    {
        ActionId = ActionId.MortalVowPass,
        Effects = [Damage(), new P6Dragons.DragonsongP6Vows.VowEffect()],
        Timing = new() { DamageDelay = MortalVowPassDelay, ConfirmStatusesOnRelease = true },
        Area = new() { AdjustTargets = (_, hits) => hits.Where(m => m != giver).ToArray() },
        DeathExplanation = "灭杀的誓言交接",
    };

    // Each healer's 4y stack: the two groups share the dragons' damage.
    // Both actors keep the scripted heading while their targeted circles follow the designated player.
    public static readonly EnemyAction AkhAfahNidhoggAoe = new(ActionId.AkhAfahNidhoggAoe)
    {
        Cast = FixedDragonHeading,
        Timing = new() { DamageDelay = 1.27f },
        Effects = [new SharedDamage(4, VulnToMagic), ApplyStatus(StatusId.MagicVulnerabilityUp, 3f)],
        DeathExplanation = "an Akh Afah stack short of players",
    };
    public static readonly EnemyAction AkhAfahHraesvelgrAoe = AkhAfahNidhoggAoe with { ActionId = ActionId.AkhAfahHraesvelgrAoe };

    public static EnemyAction AkhAfahStack(EnemyAction stack, bool unbalanced) => unbalanced
        ? stack with { Effects = [Damage(Lethal)], DeathExplanation = "the dragons were over three percentage points apart at Akh Afah" }
        : stack;

    // Mogu P6 at 00:30. No failed-pull multiplier is in the clear logs.
    internal static EnemyAction DragonAttack(EnemyAction action, bool enraged) => enraged
        ? action with { PiercesTankProtection = true, Effects = [Damage(Lethal)], DeathExplanation = "誓言失效后的龙族狂暴攻击" }
        : action;

    // Half the arena (50y x 22y) from Hraesvelgr's side.
    public static readonly EnemyAction HallowedWingsLeft = new(ActionId.HallowedWingsAoeLeft)
    {
        Area = new() { RightOffset = -11f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "on Hraesvelgr's wing side",
    };

    public static readonly EnemyAction HallowedWingsRight = HallowedWingsLeft with
    {
        ActionId = ActionId.HallowedWingsAoeRight,
        Area = new() { RightOffset = 11f },
    };

    // 10y busters on the two nearest or farthest from Hraesvelgr.
    public static readonly EnemyAction HallowedPlume = new(ActionId.HallowedPlume)
    {
        Effects = [Damage(TankBuster)],
        DeathExplanation = "was defeated by Hallowed Plume",
    };

    // 80y x 22y dives.
    public static readonly EnemyAction CauterizeNidhoggP6 = new(ActionId.CauterizeNidhogg)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in a dragon's Cauterize lane",
    };
    public static readonly EnemyAction CauterizeHraesvelgrP6 = CauterizeNidhoggP6 with { ActionId = ActionId.CauterizeHraesvelgr };

    // The opposite element cancels on impact. Anyone without it, including
    // each front tank, gets the corresponding 27s DoT (2945/2946).
    private sealed class DiveTemperature : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            var fire = ctx.Action.ActionId == ActionId.CauterizeNidhogg;
            var opposite = fire ? StatusId.DeepFreeze : StatusId.Pyretic;
            foreach (var m in hits)
            {
                if (ctx.IsKilled(m)) continue;
                if (m.HasStatus(opposite)) ctx.RemoveStatusAtImpact(m, opposite);
                else ctx.AddImpactStatus(m, fire ? StatusId.Burns : StatusId.Frostbite,
                    P6Dragons.DragonsongP6State.DiveTickCount * P6Dragons.DragonsongP6State.DiveTickSeconds);
            }
        }
    }

    public static readonly EnemyAction CauterizeLaneNidhogg = new(ActionId.CauterizeNidhogg)
    {
        Cast = new() { AnimationLock = 1.1f },
        CaptureActorState = true,
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .88f },
        Effects = [Damage(split: WildCharge(1, frontHit: TankBuster)), new DiveTemperature()],
        DeathExplanation = "led a dragon's dive without being a tank",
    };
    public static readonly EnemyAction CauterizeLaneHraesvelgr = CauterizeLaneNidhogg with { ActionId = ActionId.CauterizeHraesvelgr };

    // Akh Morn: 6y party stack, four hits.
    public static readonly EnemyAction AkhMorn = new(ActionId.AkhMornFirst)
    {
        Cast = FixedDragonHeading,
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + 1.045f },
        Effects = [new SharedDamage(5)],
        DeathExplanation = "an Akh Morn hit",
    };
    public static readonly EnemyAction AkhMornRest = AkhMorn with
    {
        ActionId = ActionId.AkhMornRest,
        Timing = new() { DamageDelay = 1.045f },
    };

    // The marked player is the origin, never their own knockback victim.
    // DSW2 records a 15y push. The speed and fire-vulnerability duration on a clip are estimates.
    internal static EnemyAction SpreadingFlames(SimCharacter holder) => new(ActionId.SpreadingFlames)
    {
        Area = new() { AdjustTargets = (_, hits) => hits.Where(m => m != holder).ToArray() },
        Effects = [Push(15f, 20f), Damage(VulnToFire), ApplyStatus(StatusId.FireResistanceDown, 3f)],
        KeepPracticeKnockback = true,
        DeathExplanation = "受到他人的复仇之炎波及",
    };

    // All six logged releases hit two players and applied 2902 for three seconds.
    internal static readonly EnemyAction EntangledFlames = new(ActionId.EntangledFlames)
    {
        Timing = new() { DamageDelay = .625f },
        Effects = [Damage(VulnToFire), ApplyStatus(StatusId.FireResistanceDown, 3f)],
        DeathExplanation = "同归于尽之炎分摊",
    };

    internal static readonly EnemyAction EntangledPyre = new(ActionId.EntangledPyre)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "同归于尽之炎范围内不是恰好两人，引发全屏爆炎",
    };

    // Contact fails a pass/fail drill. With a damage quote, HP and mitigation decide survival.
    private sealed class AvoidableHit : IEnemyActionEffect
    {
        private static readonly IEnemyActionEffect Practice = Damage(Lethal);
        private static readonly IEnemyActionEffect Numerical = Damage();

        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits) =>
            (ctx.Numbers?.Hit(ctx.Action, ctx.Caster) == null ? Practice : Numerical).Apply(ctx, hits);
    }

    public static readonly EnemyAction FlameBlast = new(ActionId.FlameBlast)
    {
        Cast = new() { AnimationLock = 1.1f },
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .177f },
        CaptureActorState = true,
        Effects = [new AvoidableHit(), ApplyImpactStatus(StatusId.DamageDown, 180f)],
        OnImpactStatusConfirmed = DragonsongFight.ConfirmFlameBlast,
        DeathExplanation = "烈焰十字爆",
    };

    // Nidhogg's tail (16y wide through the middle) or wings (21y wide either side, 14.5y off).
    public static readonly EnemyAction HotTailAoe = new(ActionId.HotTailAoe)
    {
        Cast = new() { SilentWindup = true },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in Hot Tail's line",
    };
    public static readonly EnemyAction HotWingAoe = new(ActionId.HotWingAoe)
    {
        Cast = new() { SilentWindup = true },
        Effects = [Damage(Lethal)],
        DeathExplanation = "under a Hot Wing",
    };

    // Proximity from the landing spot.
    public static readonly EnemyAction TouchdownAoe = new(ActionId.TouchdownAoe)
    {
        Effects = [Damage(split: Falloff(10f))],
        DeathExplanation = "too close to a dragon's Touchdown",
    };

    // -- P7 Dragon-king Thordan (FFLogs P7, BossMod P7*) --

    // Both timelines bind the ground effect to the target (bindOrigin 1).
    // Keep the helper itself on the release even when every player dodges.
    public static readonly EnemyAction FlamesOfAscalon = new(ActionId.FlamesOfAscalon)
    {
        Cast = new() { ListSelf = true },
        Timing = new() { DamageDelay = .625f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "within 8y of the Dragon-king for Flames of Ascalon",
    };
    public static readonly EnemyAction IceOfAscalon = new(ActionId.IceOfAscalon)
    {
        Cast = new() { ListSelf = true },
        Timing = new() { DamageDelay = .625f },
        Area = new() { Size = 8f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "8y or more from the Dragon-king for Ice of Ascalon",
    };

    // 6y exaflare explosions.
    public static readonly EnemyAction ExaflaresEdgeFirst = new(ActionId.ExaflaresEdgeFirst)
    {
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .267f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in an Exaflare's Edge explosion",
    };
    public static readonly EnemyAction ExaflaresEdgeRest = ExaflaresEdgeFirst with
    {
        ActionId = ActionId.ExaflaresEdgeRest,
        Timing = new() { DamageDelay = .267f },
    };

    // FFLogs incoming.tsv, three clears. The first and second tank hits in each
    // pair have distinct unmitigated medians. Higher stacks are a linear estimate.
    internal static uint TrinityTankHit(ushort resistance, int stacks)
    {
        var (first, second) = resistance == StatusId.DarkResistanceDown ? (39151, 50017) : (38541, 49448);
        return (uint)(first + (second - first) * stacks);
    }

    private sealed class TrinityHit(ushort resistance) : IEnemyActionEffect
    {
        private static readonly IEnemyActionEffect Practice = Damage(TankBuster);

        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            if (ctx.Numbers?.Hit(ctx.Action, ctx.Caster) is not { } logged)
            {
                Practice.Apply(ctx, hits);
                return;
            }
            new DamageEffect(VulnSpec.None, TankBuster, Each, DamageKind.Magic,
                (_, target) => logged with { Tank = TrinityTankHit(resistance, target.FindStatus(resistance)?.Stacks ?? 0) })
                .Apply(ctx, hits);
        }
    }

    // The closest player receives both resistance downs and the one-minute
    // physical vulnerability, even if they also hold one of the two enmity hits.
    private const float TrinityResistanceSeconds = 37f;
    public static readonly EnemyAction TrinityDark = new(ActionId.TrinityDark)
    {
        Timing = new() { DamageDelay = .31f },
        Effects = [new TrinityHit(StatusId.DarkResistanceDown), ApplyStatus(StatusId.DarkResistanceDown, TrinityResistanceSeconds)],
        DeathExplanation = "in a tank's Trinity without being a tank",
    };
    public static readonly EnemyAction TrinityLight = TrinityDark with
    {
        ActionId = ActionId.TrinityLight,
        Effects = [new TrinityHit(StatusId.LightResistanceDown), ApplyStatus(StatusId.LightResistanceDown, TrinityResistanceSeconds)],
    };
    public static readonly EnemyAction TrinityBoth = new(ActionId.TrinityBoth)
    {
        Timing = new() { DamageDelay = .31f },
        Effects = [Damage(VulnToPhysical, kindOverride: DamageKind.Physical),
            ApplyStatus(StatusId.DarkResistanceDown, TrinityResistanceSeconds),
            ApplyStatus(StatusId.LightResistanceDown, TrinityResistanceSeconds),
            ApplyStatus(StatusId.PhysicalVulnerabilityUp, 60f)],
        DeathExplanation = "caught Trinity twice in a row, or beside the one catching it",
    };

    // The three bars start together. The public DSR exports average .557s
    // from each individual release to the party's HP change.
    public static readonly EnemyAction GigaflaresEdgeAoe = new(ActionId.GigaflaresEdgeAoe[0])
    {
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .557f },
        Effects = [Damage(split: Falloff(10f))],
        DeathExplanation = "too close to a Gigaflare's Edge",
    };

    // The sheet's area is Custom (CastType 6); retail hits the chained player only.
    public static readonly EnemyAction HolyChain = new(ActionId.HolyChain)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "kept a Holy Chain tether unbroken through Heavensflame",
    };
}
