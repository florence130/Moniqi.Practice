using System;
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
// UNVERIFIED throughout: animation locks and damage delays are the framework defaults until a DSR
// replay is recorded.
public static class DragonsongActions
{
    private static readonly VulnSpec VulnToMagic = VulnerableTo(StatusId.MagicVulnerabilityUp);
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
        Effects = [Damage(TankBuster)],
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
        Effects = [Damage(VulnToMagic), MagicVuln],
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

    // Ser Grinnaux's void zones: the sheet's 3y grows to 9y by the time they go off (BossMod DSW2).
    public static readonly EnemyAction DimensionalCollapseAoe = new(ActionId.DimensionalCollapseAoe)
    {
        Area = new() { Range = 9f },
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

    // The eye beyond the wall and Thordan in the middle: whoever faces either within 45° dies.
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
        Effects = [Damage()],
    };

    public static readonly EnemyAction DiveFromGrace = new(ActionId.DiveFromGrace)
    {
        Cast = new() { AnimationLock = 2.1f },
    };

    // A drake lands on the player, 5y; the landing leaves Fire Resistance Down for 12s.
    public static readonly EnemyAction[] DarkJumps =
    [
        .. new[] { ActionId.DarkHighJump, ActionId.DarkSpineshatterDive, ActionId.DarkElusiveJump }.Select(id => new EnemyAction(id)
        {
            Effects = [Damage(VulnToFire), FireVuln],
            DeathExplanation = "caught in a drake's landing while still burnt",
        }),
    ];

    // 5y tower for one; the soaker is burnt for 12s, an empty one wipes.
    public static readonly EnemyAction DarkdragonDive = new(ActionId.DarkdragonDive)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(VulnToFire), FireVuln],
        DeathExplanation = "soaked a Darkdragon Dive while still burnt",
    };

    public static readonly EnemyAction DarkdragonDiveFail = new(ActionId.DarkdragonDiveFail)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a Darkdragon Dive tower was left without the right number of soakers",
    };

    // The four last towers, for 1..4 soakers.
    public static readonly EnemyAction[] DarkdragonDiveFor =
    [
        .. Enumerable.Range(0, 4).Select(i => new EnemyAction(ActionId.DarkdragonDiveForOne + (uint)i)
        {
            Cast = new() { AnimationLock = 1.1f },
            Effects = [Damage(VulnToFire), FireVuln],
        }),
    ];

    public static readonly EnemyAction GnashAndLash = new(ActionId.GnashAndLash) { Cast = new() { AnimationLock = 0.6f } };
    public static readonly EnemyAction LashAndGnash = new(ActionId.LashAndGnash) { Cast = new() { AnimationLock = 0.6f } };

    // 6y, shared by the five not jumped on.
    public static readonly EnemyAction EyeOfTheTyrant = new(ActionId.EyeOfTheTyrant)
    {
        Effects = [Damage(split: Stack(5))],
    };

    public static readonly EnemyAction GnashingWheel = new(ActionId.GnashingWheel)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood within 8y of Nidhogg for Gnashing Wheel",
    };

    public static readonly EnemyAction LashingWheel = new(ActionId.LashingWheel)
    {
        Area = new() { Size = 8f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood 8y+ from Nidhogg for Lashing Wheel",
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
    // (FFLogs: everyone hit, Alternative End about 110k unmitigated).
    public static readonly EnemyAction ShockwaveP7 = new(ActionId.ShockwaveP7)
    {
        Effects = [Damage(), ApplyImpactStatus(2951, 9f)],
        CaptureActorState = true,
    };

    public static readonly EnemyAction AlternativeEnd = new(ActionId.AlternativeEnd)
    {
        Effects = [Damage()],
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

    private static readonly VulnSpec VulnToPhysical = VulnerableTo(StatusId.PhysicalVulnerabilityUp);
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

    public static readonly EnemyAction ChainLightning = new(ActionId.ChainLightning) { Effects = [] };

    // 5y around each Thunderstruck player; anyone else in it dies.
    public static readonly EnemyAction ChainLightningAoe = new(ActionId.ChainLightningAoe)
    {
        Area = new() { CastTypeOverride = CastType.Circle, Size = 5f },
        Effects = [Damage(Lethal, split: WildCharge(1, frontHit: Normal))],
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
        Effects = [Damage(VulnToMagic)],
        DeathExplanation = "under Liquid Heaven while magic-vulnerable",
    };
    public static readonly EnemyAction LiquidHeavenPool = new(ActionId.LiquidHeaven)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood in a Liquid Heaven pool",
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

    // Each healer's 4y stack: the two groups share the dragons' damage.
    // Both actors keep the scripted heading while their targeted circles follow the designated player.
    private static readonly CastSpec FixedDragonHeading = new() { FaceTarget = false, KeepCastHeading = true };
    public static readonly EnemyAction MortalVowP6 = new(ActionId.MortalVowApply) { Cast = FixedDragonHeading };
    public static readonly EnemyAction AkhAfahNidhoggAoe = new(ActionId.AkhAfahNidhoggAoe)
    {
        Cast = FixedDragonHeading,
        Effects = [Damage(split: Stack(4))],
        DeathExplanation = "an Akh Afah stack short of players",
    };
    public static readonly EnemyAction AkhAfahHraesvelgrAoe = AkhAfahNidhoggAoe with { ActionId = ActionId.AkhAfahHraesvelgrAoe };

    public static EnemyAction AkhAfahStack(EnemyAction stack, bool unbalanced) => unbalanced
        ? stack with { Effects = [Damage(Lethal)], DeathExplanation = "the dragons were over three percentage points apart at Akh Afah" }
        : stack;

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

    // The last double dive: the front one (a tank) takes the brunt, the rest share the rest.
    public static readonly EnemyAction CauterizeLaneNidhogg = new(ActionId.CauterizeNidhogg)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(split: WildCharge(1, frontHit: TankBuster))],
        DeathExplanation = "led a dragon's dive without being a tank",
    };
    public static readonly EnemyAction CauterizeLaneHraesvelgr = CauterizeLaneNidhogg with { ActionId = ActionId.CauterizeHraesvelgr };

    // Akh Morn: 6y party stack, four hits.
    public static readonly EnemyAction AkhMorn = new(ActionId.AkhMornFirst)
    {
        Cast = FixedDragonHeading,
        Effects = [Damage(split: Stack(5))],
        DeathExplanation = "an Akh Morn hit",
    };
    public static readonly EnemyAction AkhMornRest = AkhMorn with { ActionId = ActionId.AkhMornRest };

    // A Scarlet Price orb's cross, 44y each way, 6y wide.
    public static readonly EnemyAction FlameBlast = new(ActionId.FlameBlast)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "in a Flame Blast cross",
    };

    // Nidhogg's tail (16y wide through the middle) or wings (21y wide either side, 14.5y off).
    public static readonly EnemyAction HotTailAoe = new(ActionId.HotTailAoe)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "in Hot Tail's line",
    };
    public static readonly EnemyAction HotWingAoe = new(ActionId.HotWingAoe)
    {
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

    // Out (8y circle) or in (8-50y donut) around the Dragon-king.
    public static readonly EnemyAction FlamesOfAscalon = new(ActionId.FlamesOfAscalon)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "within 8y of the Dragon-king for Flames of Ascalon",
    };
    public static readonly EnemyAction IceOfAscalon = new(ActionId.IceOfAscalon)
    {
        Area = new() { Size = 8f },
        Effects = [Damage(Lethal)],
        DeathExplanation = "8y or more from the Dragon-king for Ice of Ascalon",
    };

    // 6y exaflare explosions.
    public static readonly EnemyAction ExaflaresEdgeFirst = new(ActionId.ExaflaresEdgeFirst)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "in an Exaflare's Edge explosion",
    };
    public static readonly EnemyAction ExaflaresEdgeRest = ExaflaresEdgeFirst with { ActionId = ActionId.ExaflaresEdgeRest };

    // 3y on the main tank (dark), the off tank (light) and the nearest other player (both); the
    // nearest is left Physical Vulnerability Up, so the same one twice dies.
    public static readonly EnemyAction TrinityDark = new(ActionId.TrinityDark)
    {
        Effects = [Damage(TankBuster)],
        DeathExplanation = "in a tank's Trinity without being a tank",
    };
    public static readonly EnemyAction TrinityLight = TrinityDark with { ActionId = ActionId.TrinityLight };
    public static readonly EnemyAction TrinityBoth = new(ActionId.TrinityBoth)
    {
        Effects = [Damage(VulnToPhysical), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 5f)],
        DeathExplanation = "caught Trinity twice in a row, or beside the one catching it",
    };

    // Proximity from each of the three spots.
    public static readonly EnemyAction GigaflaresEdgeAoe = new(ActionId.GigaflaresEdgeAoe[0])
    {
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
