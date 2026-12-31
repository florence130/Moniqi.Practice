using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;

namespace AnoMech.Scenarios.Tea;

// IDs and tunables shared by the phases of The Epic of Alexander (Ultimate).
public static class TeaConstants
{
    public const byte Level = 80;
    public const ushort ItemLevel = 475;

    // Estimated from the cardinal and red-dot references of the CN guide.
    public static IReadOnlyList<Waymark> CnWaymarks =>
    [
        new(WaymarkSlot.A, new(0, 0, -13.75f)), new(WaymarkSlot.B, new(17.9f, 0, 0)),
        new(WaymarkSlot.C, new(0, 0, 13.75f)), new(WaymarkSlot.D, new(-13.75f, 0, 0)),
        new(WaymarkSlot.One, new(-8, 0, 0)), new(WaymarkSlot.Two, new(8, 0, 0)),
        new(WaymarkSlot.Three, new(17.1f, 0, 3.5f)), new(WaymarkSlot.Four, new(17.1f, 0, -3.5f)),
    ];

    public static IReadOnlyList<Waymark> PfTrinesWaymarks =>
    [
        new(WaymarkSlot.A,     new Vector3(     0f, 0f, -13.75f)),
        new(WaymarkSlot.B,     new Vector3( 13.75f, 0f,  -8.25f)),
        new(WaymarkSlot.C,     new Vector3(     0f, 0f,  13.75f)),
        new(WaymarkSlot.D,     new Vector3(-13.75f, 0f,      0f)),
        new(WaymarkSlot.One,   new Vector3(     8f, 0f,      0f)),
        new(WaymarkSlot.Two,   new Vector3( 13.75f, 0f,      0f)),
        new(WaymarkSlot.Three, new Vector3(     0f, 0f,      8f)),
        new(WaymarkSlot.Four,  new Vector3(     8f, 0f,      8f)),
    ];

    public static class BNpcBaseId
    {
        public const uint LivingLiquid = 11335;
        public const uint LiquidHand = 11336;
        public const uint LiquidRage = 11337;
        public const uint JagdDoll = 11338;
        public const uint Embolus = 11339;
        public const uint PlasmaShield = 11343;
        public const uint GelidGaol = 11393;
        public const uint PerfectAlexander = 11349;
        public const uint FateProjection = 11350;
        public const uint BruteJustice = 11340;
        public const uint SteamChakram = 11341;
        public const uint CruiseChaser = 11342;
        public const uint Plasmasphere = 11344;
        public const uint Shanoa = 11345;
        public const uint TrueHeart = 11346;
        public const uint AlexanderPrime = 11347;
        public const uint Alexander = 6358;
        public const uint JudgmentCrystal = 11348;
        public const uint Helper = 9020;
    }

    public static class BNpcNameId
    {
        public const uint LivingLiquid = 9211;
        public const uint LiquidHand = 9212;
        public const uint LiquidRage = 9213;
        public const uint JagdDoll = 9214;
        public const uint Embolus = 9215;
        public const uint PlasmaShield = 8658;
        public const uint GelidGaol = 9219;
        public const uint PerfectAlexander = 9042;
        public const uint BruteJustice = 9216;
        public const uint SteamChakram = 9217;
        public const uint CruiseChaser = 9218;
        public const uint AlexanderPrime = 9220;
        public const uint Plasmasphere = 9221;
        public const uint Shanoa = 9222;
        public const uint TrueHeart = 9223;
        public const uint JudgmentCrystal = 9224;
        public const uint Alexander = 9225;
        // The countdown's speaker, an older row also named Alexander.
        public const uint AlexanderCountdown = 5174;
    }

    public static class EObjId
    {
        // The content director every real voidzone is bound to.
        public const uint DirectorEventId = 0x80037586;
        public const uint VoidzoneLiquidRage = 0x1E9998;
        public const uint EarthMissileFire = 0x1E958C;
        public const uint EarthMissileIceSmall = 0x1E958D;
        public const uint EarthMissileIceLarge = 0x1E958E;
        public const uint VoidzoneJudgmentCrystal = 0x1E9E3C;
        public const uint VoidzonePlasmasphere = 0x1EA1C9;
        // The wormholes' three sizes, radius 8, 6 and 3: each soak swaps in the next.
        public const uint Wormhole1 = 0x1EA1DF;
        public const uint Wormhole2 = 0x1EA1E0;
        public const uint Wormhole3 = 0x1EA1E1;
        public const uint CrystalVoidzonesEntityId = 0x4000EC20u;
        public const uint OrbVoidzonesEntityId = 0x4000EC24u;
        public const uint WormholesEntityId = 0x4000EC28u;
    }

    public static class ActionId
    {
        // The replay catalogue harvests numeric action IDs, including the phase scripts' enum.
        internal static readonly uint[] StageActionIds = Array.ConvertAll(Enum.GetValues<TeaSkill>(), id => (uint)id);
        public const uint AlphaSword = 18484;
        public const uint LinkUp = 18495;
        public const uint EyeOfTheChakram = 18517;
        public const uint MissileCommand = 18509;
        public const uint Enumeration = 18512;
        public const uint SuperJump = 18505;
        public const uint SuperJumpLanding = 18506;
        public const uint ApocalypticRay = 18507;
        public const uint ApocalypticRayHit = 18508;
        // Temporal Stasis
        public const uint TemporalStasis = 18522;
        public const uint AlphaSwordP3 = 18539;
        public const uint FlarethrowerP3 = 18540;
        public const uint PlaintOfSeverity = 18529;
        public const uint PlaintOfSurety = 18531;
        public const uint AlexanderPrimeAttack = 18812;
        public const uint ChasteningHeat = 19072;
        public const uint DivineSpear = 19074;
        public const uint InceptionFormation = 18543;
        public const uint InceptionVisual = 18545;
        public const uint JudgmentCrystal = 18523;
        public const uint JudgmentCrystalAoe = 18524;
        public const uint UndyingAffection = 19020;
        public const uint Aetheroplasm = 18546;
        public const uint ElectromagneticBurst = 18548;
        public const uint Tetrashatter = 19080;
        public const uint TetrashatterFail = 18525;
        public const uint TetrashatterVisual = 19023;
        public const uint Inception = 18526;
        public const uint TrueHeartSuccess = 19024;
        public const uint SacramentInception = 18527;
        public const uint PlaintOfSolidarity = 18530;
        public const uint WormholeFormation = 18542;
        public const uint LimitCutP3 = 19215;
        public const uint VoidOfRepentance = 18534;
        public const uint SuperBlasstyChargeP3 = 18883;
        public const uint SacramentWormhole = 18519;
        public const uint Repentance1 = 18537;
        public const uint Repentance2 = 18536;
        public const uint Repentance3 = 18535;
        public const uint Confession = 18538;
        public const uint IncineratingHeat = 19025;
        public const uint MegaHoly = 19075;
        public const uint SummonAlexander = 19029;
        public const uint JStorm = 18550;
        public const uint JWave = 18551;
        public const uint EternalDarknessP3 = 18549;
        public const uint Burst = 18547;
        public const uint DivineJudgment = 18552;
        public const uint DivineJudgmentSuccess = 18553;
        public const uint DivineJudgmentEnrage = 19030;
        public const uint DivineJudgmentRaidwide = 18554;
        public const uint DivineJudgmentCountdown = 19034;
    }

    public static class StatusId
    {
        public const ushort MagicVulnerabilityUp = 1138;
        public const ushort PhysicalVulnerabilityUp = 695;
        public const ushort FireResistanceDownII = 2098;
        public const ushort Invincibility = 775;
        public const ushort DamageUp = 290;
        // Temporal Stasis
        public const ushort TemporalDisplacement = 1119;
        public const ushort AggravatedAssault = 1121;
        public const ushort HouseArrest = 1123;
        public const ushort RestrainingOrder = 1124;
        public const ushort SharedSentence = 1122;
        public const ushort Bleeding = 320;
        public const ushort Heavy = 1796;
        public const ushort EnigmaCodex = 2146;
        public const ushort EnigmaCodexHeart = 2147;
        public const ushort DamageDown = 1016;
        public const ushort VulnerabilityDown = 406;
        public const ushort VulnerabilityDownAlexanderPrime = 350;
        public const ushort VulnerabilityUp = 444;
        public const ushort DamageUpStacking = 443;
        public const ushort DownForTheCount = 783;
    }

    public static class TetherId
    {
        public const ushort Drainage = 3;
        public const ushort HouseArrest = 28;
        public const ushort RestrainingOrder = 29;
        public const ushort Plasmasphere = 12;
        public const ushort FateProjection = 98;
    }

    public static readonly uint[] LimitCutLockons = [79, 80, 81, 82, 83, 84, 85, 86];

    public static class LockonId
    {
        public const uint Enumeration = 65;
        public const uint JudgmentCrystal = 96;
        public const uint IncineratingHeat = 93;
    }

    public static class KnockbackId
    {
        public const uint AlphaSword = 2;
        public const uint SuperBlasstyCharge = 3;
    }

    public static class BattleTalkId
    {
        public const uint AlexanderPrimeArrives = 24005;
        public const uint TimeOfJudgment = 24006;
        public const uint ExecutingJudgment = 24007;
        public const uint FiveSeconds = 24008;
        public const uint FourSeconds = 24009;
        public const uint ThreeSeconds = 24010;
        public const uint TwoSeconds = 24011;
        public const uint OneSecond = 24012;
    }

    public static class Weather
    {
        public const byte FairSkies = 2;
        // Also named Fair Skies; the weather from J Kick on.
        public const byte FairSkiesP2 = 105;
        public const byte BeyondTime = 71;
        // Also named Beyond Time; the frozen-time look.
        public const byte BeyondTimeStopped = 72;
        // Also named Fair Skies; the P4 sky.
        public const byte FairSkiesP4 = 108;
    }

    public static class Bgm
    {
        public const ushort P1 = 706;
        public const ushort P2 = 723;
        // From Temporal Stasis' cast end, while time stands still.
        public const ushort TimeStop = 724;
        public const ushort P3 = 725;
        public const ushort P4 = 726;
    }

    // MapEffect slots 1..7 as every restart sets them.
    public static readonly ushort[] ArenaStates = [1, 4, 1, 4, 4, 4, 4];

    public static class Geometry
    {
        // Crossing it kills; the wall a knockback stops at stands past it, about 23.5y out.
        public const float ArenaRadius = 20f;

        // Scenario-local position at `radius` along compass heading `degrees` (0 = north, clockwise).
        public static Vector3 OnCompass(float degrees, float radius)
        {
            var heading = float.DegreesToRadians(degrees);
            return new Vector3(radius * MathF.Sin(heading), 0f, -radius * MathF.Cos(heading));
        }
    }
}
