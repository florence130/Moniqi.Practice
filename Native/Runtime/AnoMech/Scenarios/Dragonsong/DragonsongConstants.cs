using System;
using System.Numerics;

namespace AnoMech.Scenarios.Dragonsong;

// Ids from BossMod's DSW1/DSW2 modules (Sources/DSR), checked against the installed CN Action sheet;
// BNpc base/name pairs from the CN BNpcLink resource (Scenarios/Dsr/DsrActorSources).
public static class DragonsongConstants
{
    public const byte Level = 90;

    // The square arenas (P1, P3, P4, P6, P7) reach 22y from the center on each axis.
    public const float SquareHalfSize = 22f;

    // Shared geometry for the default markers and the two P1 Hyperdimensional Slash waves.
    // The route is independent of a player's edits to the displayed markers.
    internal static Vector3 SlashPosition(bool first, int index)
    {
        ReadOnlySpan<float> bearings = first ? [290f, 340f, 20f, 70f] : [110f, 160f, 200f, 250f];
        return Bearing(bearings[index], 8f);
    }

    // Room replay discovers event objects by this ID class, including the
    // ground effects created through DragonsongGroundEffects.Add.
    public static class EObjId
    {
        public const uint Twister = 0x1E8910;
        public const uint LiquidHeaven = 0x1EB684;
        public const uint WingsOfSalvation = 0x1EB685;
        public const uint MeteorVisual = 0x1EB687;
        public const uint AkhMorn = 0x1EB683;
        public const uint Fire = 0x1EB686;
        public const uint Ice = 0x1EB682;
    }

    public static class BNpcBaseId
    {
        public const uint Helper = 0x233C;
        public const uint SerAdelphel = 0x3139;
        public const uint SerGrinnaux = 0x313A;
        public const uint SerCharibert = 0x313B;
        public const uint AetherialTear = 0x330F;
        public const uint Brightsphere = 0x330E;
        public const uint KingThordan = 0x313C;
        public const uint SerJanlenoux = 0x3158;
        public const uint SerVellguine = 0x3159;
        public const uint SerPaulecrain = 0x315A;
        public const uint SerIgnasse = 0x315B;
        public const uint SerHermenost = 0x315C;
        public const uint SerGuerrique = 0x315D;
        public const uint SerZephirin = 0x3130;
        public const uint Nidhogg = 0x313D;
        public const uint NidhoggDrake = 0x313E;
        public const uint LeftEye = 0x3141;
        public const uint RightEye = 0x3142;
        public const uint AzurePrice = 0x313F;
        public const uint GildedPrice = 0x3140;
        public const uint Haurchefant = 0x333D;
        public const uint KingThordanP5 = 0x3143;
        public const uint Vedrfolnir = 0x3166;
        public const uint Darkscale = 0x3156;
        public const uint Vidofnir = 0x3157;
        // The P5 opening's fallen Darkscale and Vidofnir (other models than the trio's; Vedrfolnir is the same).
        public const uint DarkscaleFallen = 0x3167;
        public const uint VidofnirFallen = 0x3168;
        // The spear Ser Zephirin leaves in Haurchefant's shield (P4.5; P1.5 spawns the same).
        public const uint SpearOfTheFury = 0x2E22;
        public const uint SerNoudenet = 0x315F;
        public const uint SerHaumeric = 0x315E;
        public const uint MeteorCircle = 0x3660;
        public const uint HolyComet = 0x312F;
        public const uint NidhoggP6 = 0x3144;
        public const uint HraesvelgrP6 = 0x3145;
        public const uint ScarletPrice = 0x33B6;
        public const uint DragonKingThordan = 0x3148;
    }

    public static class BNpcNameId
    {
        public const uint SerAdelphel = 3634;
        public const uint SerGrinnaux = 3639;
        public const uint SerCharibert = 3642;
        public const uint AetherialTear = 3293;
        public const uint Brightsphere = 4385;
        public const uint KingThordan = 3632;
        public const uint SerJanlenoux = 3635;
        public const uint SerVellguine = 3636;
        public const uint SerPaulecrain = 3637;
        public const uint SerIgnasse = 3638;
        public const uint SerHermenost = 3640;
        public const uint SerGuerrique = 3641;
        public const uint SerZephirin = 3633;
        public const uint Nidhogg = 3458;
        public const uint LeftEye = 11317;
        public const uint RightEye = 11318;
        public const uint AzurePrice = 11315;
        public const uint GildedPrice = 11316;
        public const uint Haurchefant = 1455;
        public const uint Vedrfolnir = 3984;
        public const uint Darkscale = 3983;
        public const uint Vidofnir = 11314;
        public const uint SpearOfTheFury = 11320;
        public const uint SerNoudenet = 3644;
        public const uint SerHaumeric = 3643;
        public const uint MeteorCircle = 4386;
        public const uint HolyComet = 11321;
        public const uint Hraesvelgr = 4954;
        public const uint ScarletPrice = 3459;
        public const uint DragonKingThordan = 11319;
    }

    public static class ActionId
    {
        public const uint GrinnauxTeleport = 25321;
        public const uint HoliestOfHoly = 25300;
        public const uint HoliestHallowing = 25296;
        public const uint EmptyDimension = 25306;
        public const uint FullDimension = 25307;
        public const uint HolyShieldBash = 25297;
        public const uint HolyShieldBashVisual = 25579;
        public const uint HolyBladedance = 25298;
        public const uint HolyBladedanceAoe = 25299;
        public const uint Heavensblaze = 25309;
        public const uint HyperdimensionalSlash = 25302;
        public const uint HyperdimensionalSlashSecond = 25365;
        public const uint HyperdimensionalSlashLaser = 25303;
        public const uint HyperdimensionalSlashCone = 25582;
        public const uint DimensionalTorsion = 25304;
        public const uint DimensionalPurgation = 25305;
        public const uint FaithUnmoving = 25308;
        public const uint ShiningBlade = 25294;
        public const uint BrightFlare = 25295;
        public const uint Execution = 25301;
        public const uint Heavensflame = 25310;
        public const uint HeavensflameAoe = 25311;
        public const uint HolyChain = 25312;
        public const uint PlanarPrison = 25313;
        public const uint PlanarPrisonWall = 25580;
        public const uint PureOfHeart = 25316;
        public const uint Brightwing = 25369;
        public const uint Skyblind = 25370;
        public const uint AscalonsMercyConcealed = 25544;
        public const uint AscalonsMercyConcealedAoe = 25545;
        public const uint AscalonsMight = 25541;
        public const uint KnightsOfTheRound = 25581;
        public const uint StrengthOfTheWard = 25555;
        public const uint LightningStorm = 25548;
        public const uint LightningStormAoe = 25549;
        public const uint SpiralThrust = 25556;
        public const uint HeavyImpact = 25557;
        public const uint HeavyImpactFirst = 25558;
        // Hits 2-5 are 25559..25562, donuts 6y wider each time.
        public const uint DragonsRage = 25550;
        public const uint DragonsRageAoe = 25551;
        public const uint SkywardLeap = 25565;
        public const uint Conviction = 25566;
        public const uint ConvictionAoe = 25567;
        public const uint EternalConviction = 25568;
        public const uint DimensionalCollapseAoe = 25564;
        public const uint AncientQuaga = 25542;
        public const uint HeavenlyHeel = 25543;
        public const uint SanctityOfTheWard = 25569;
        public const uint DragonsGaze = 25552;
        public const uint DragonsGazeAoe = 25553;
        public const uint DragonsGlory = 25554;
        public const uint SanctityShiningBlade = 25570;
        public const uint SacredSever = 25571;
        public const uint UltimateEnd = 25533;
        public const uint UltimateEndAoe = 25534;
        public const uint ThordanAdvance = 25535;
        public const uint BroadSwingRightLeft = 25536;
        public const uint BroadSwingLeftRight = 25537;
        public const uint BroadSwingAoe = 25538;
        public const uint AethericBurstP2 = 25539;
        public const uint HeavensStake = 28590;
        public const uint HeavensStakeAoe = 28591;
        public const uint HeavensStakeDonut = 28592;
        public const uint HiemalStorm = 25574;
        public const uint HiemalStormAoe = 25575;
        public const uint ConvictionMeteor = 29563;
        public const uint ConvictionMeteorAoe = 29564;
        public const uint HolyComet = 25576;
        public const uint HolyCometAoe = 25577;
        public const uint HolyImpact = 25578;
        public const uint ConvictionFinal = 28650;
        public const uint ConvictionFinalAoe = 28651;
        public const uint FinalChorus = 26376;
        public const uint FinalChorusAoe = 26377;
        public const uint DiveFromGrace = 26381;
        public const uint DarkHighJump = 26382;
        public const uint DarkSpineshatterDive = 26383;
        public const uint DarkElusiveJump = 26384;
        public const uint DarkdragonDive = 26385;
        public const uint DarkdragonDiveFail = 26395;
        public const uint GnashAndLash = 26386;
        public const uint LashAndGnash = 26387;
        public const uint EyeOfTheTyrant = 26388;
        public const uint GnashingWheel = 26389;
        public const uint LashingWheel = 26390;
        public const uint Geirskogul = 26378;
        public const uint Drachenlance = 26379;
        public const uint DrachenlanceAoe = 26380;
        // Declare each counted tower so peers can play every variant in the action array.
        public const uint DarkdragonDiveForOne = 26391;
        public const uint DarkdragonDiveForTwo = 26392;
        public const uint DarkdragonDiveForThree = 26393;
        public const uint DarkdragonDiveForFour = 26394;
        public const uint SoulTether = 26396;
        public const uint TeleportEye = 29050;
        public const uint Resentment = 26810;
        public const uint Hatebound = 26814;
        public const uint FlareStar = 26815;
        public const uint FlareStarFail = 26816;
        public const uint FlareNova = 26817;
        public const uint FlareNovaFail = 26818;
        public const uint MirageDive = 26819;
        public const uint MirageDiveAoe = 26820;
        public const uint SteepInRage = 26813;
        public const uint SpearOfTheFury = 25314;
        // The spear's enrage (11s, at Haurchefant), cut short when it dies; Haurchefant's relief after.
        public const uint Pierce = 26971;
        public const uint HaurchefantRelief = 25367;
        // King Thordan's defeat at P5's HP gate (mon_sp018).
        public const uint ThordanDefeated = 26215;
        public const uint Shockwave = 25368;
        public const uint BrightwingedFlight = 25366;
        public const uint Incarnation = 27526;
        public const uint DragonsEye = 27527;
        public const uint WrathOfTheHeavens = 27529;
        public const uint SkywardLeapP5 = 29346;
        public const uint SpiralPierce = 27530;
        public const uint TwistingDive = 27531;
        public const uint Twister = 27532;
        public const uint CauterizeDarkscale = 27533;
        public const uint CauterizeVidofnir = 27534;
        public const uint ChainLightning = 27535;
        public const uint ChainLightningAoe = 27536;
        public const uint AscalonsMercyRevealed = 25546;
        public const uint AscalonsMercyRevealedAoe = 25547;
        public const uint LiquidHeaven = 27537;
        public const uint AltarFlare = 25572;
        public const uint AltarFlareAoe = 25573;
        public const uint DeathOfTheHeavens = 27538;
        public const uint Deathstorm = 27540;
        public const uint WingsOfSalvation = 27541;
        public const uint WingsOfSalvationAoe = 27542;
        public const uint SpearOfTheFuryP5 = 27539;
        public const uint HolyMeteor = 27543;
        public const uint MeteorImpact = 27544;
        public const uint AethericBurstP5 = 27528;
        public const uint DreadWyrmsbreathNormal = 27954;
        public const uint DreadWyrmsbreathGlow = 27955;
        public const uint GreatWyrmsbreathNormal = 27956;
        public const uint GreatWyrmsbreathGlow = 27957;
        public const uint FlameBreath = 27958;
        public const uint IceBreath = 27959;
        public const uint SwirlingBlizzard = 27960;
        public const uint DarkOrb = 27961;
        public const uint HolyOrb = 27962;
        public const uint DarkBreath = 27963;
        public const uint HolyBreath = 27964;
        public const uint StaggeringBreath = 27965;
        public const uint MortalVowApply = 27952;
        public const uint MortalVowPass = 27953;
        public const uint AkhAfahHraesvelgr = 27969;
        public const uint AkhAfahHraesvelgrAoe = 27970;
        public const uint AkhAfahNidhogg = 27971;
        public const uint AkhAfahNidhoggAoe = 27972;
        public const uint HallowedWingsLeftNear = 27939;
        public const uint HallowedWingsLeftFar = 27940;
        public const uint HallowedWingsRightNear = 27942;
        public const uint HallowedWingsRightFar = 27943;
        public const uint HallowedWingsAoeLeft = 27941;
        public const uint HallowedWingsAoeRight = 27944;
        public const uint HallowedPlume = 27945;
        public const uint CauterizeNidhogg = 27966;
        public const uint CauterizeHraesvelgr = 27967;
        public const uint WrothFlames = 27973;
        public const uint AkhMornFirst = 27974;
        public const uint AkhMornRest = 27975;
        public const uint FlameBlast = 26409;
        public const uint HotWing = 27947;
        public const uint HotWingAoe = 27948;
        public const uint HotTail = 27949;
        public const uint HotTailAoe = 27950;
        public const uint SpreadingFlames = 29739;
        public const uint EntangledFlames = 29740;
        public const uint EntangledPyre = 29741;
        public const uint Touchdown = 27968;
        public const uint TouchdownAoe = 28903;
        public const uint RevengeOfTheHordeP6 = 27937;
        public const uint RevengeOfTheHordeP3 = 29750;
        public const uint FlamesOfAscalon = 28049;
        public const uint IceOfAscalon = 28050;
        public const uint ExaflaresEdge = 28059;
        public const uint ExaflaresEdgeFirst = 28060;
        public const uint ExaflaresEdgeRest = 28061;
        public const uint Trinity = 28062;
        public const uint TrinityDark = 28063;
        public const uint TrinityLight = 28064;
        public const uint TrinityBoth = 28065;
        public const uint AkhMornsEdge = 28051;
        public const uint AkhMornsEdgeTower = 29452;
        public const uint AkhMornsEdgeSecondTower = 29453;
        public const uint AkhMornsEdgeTankTower = 29454;
        public const uint AkhMornsEdgeTowerRest = 28054;
        public const uint AkhMornsEdgeTankTowerRest = 28055;
        public const uint AkhMornsEdgeFail = 28056;
        public const uint GigaflaresEdge = 28057;
        public static readonly uint[] GigaflaresEdgeAoe = [28058, 28114, 28115];
        public const uint MornAfahsEdge = 28206;
        public const uint MornAfahsEdgeFirst = 29455; // Three consecutive helper actions.
        public const uint MornAfahsEdgeRest = 28208;
        public const uint MornAfahsEdgeEmpty = 28209;
        public const uint ShockwaveP7 = 29156;
        public const uint AlternativeEnd = 29752;
    }

    public static class StatusId
    {
        public const ushort GenericMechanic = 2056;
        public const ushort MagicVulnerabilityUp = 2941;
        public const ushort PhysicalVulnerabilityUp = 2940;
        public const ushort LightResistanceDown = 3135;
        public const ushort DarkResistanceDown = 3136;
        public const ushort Skyblind = 2661;
        public const ushort Prey = 562;
        public const ushort IceResistanceDown = 2903;
        public const ushort FireResistanceDown = 2902;
        public const ushort FirstInLine = 3004;
        public const ushort SecondInLine = 3005;
        public const ushort ThirdInLine = 3006;
        public const ushort HighJumpTarget = 2755;
        public const ushort SpineshatterDiveTarget = 2756;
        public const ushort ElusiveJumpTarget = 2757;
        public const ushort Clawbound = 2775;
        public const ushort Fangbound = 2776;
        public const ushort BoundAndDetermined = 2777;
        public const ushort PiercingResistanceDown = 3131;
        public const ushort Thunderstruck = 2833;
        public const ushort Doom = 2976;
        public const ushort SolemnVow = 2895;
        public const ushort MortalVow = 2896;
        public const ushort MortalAtonement = 2897;
        public const ushort Suppuration = 3133;
        public const ushort SpreadingFlames = 2758;
        public const ushort EntangledFlames = 2759;
        public const ushort DamageDown = 3166;
        public const ushort Boiling = 2898;
        public const ushort Freezing = 2899;
        public const ushort Pyretic = 960;
        public const ushort DeepFreeze = 3480;
        public const ushort Burns = 2945;
        public const ushort Frostbite = 2946;
        public const ushort BurningChains = 769;
    }

    public static class TetherId
    {
        public const ushort HolyShieldBash = 84;
        public const ushort HolyChain = 9;
        public const ushort SpiralPierce = 5;
        public const ushort FlameBreath = 194;
        public const ushort IceBreath = 195;
        public const ushort ShortWyrmsbreath = 196;
        // P4 colour tethers (BossMod TetherID).
        public const ushort Fangbound = 51;
        public const ushort Clawbound = 52;
        // Incarnation: each fallen dragon to King Thordan (FFLogs tetherID 165).
        public const ushort Incarnation = 165;
        // The P6-P7 interlude: each eye to Estinien (FFLogs 178/179).
        public const ushort LeftEyeToEstinien = 178;
        public const ushort RightEyeToEstinien = 179;
    }

    // NpcYell rows: the client shows and voices each as its row says. Speakers and moments from the clears.
    public static class NpcYellId
    {
        public const uint AdelphelOpening = 2519;
        public const uint AdelphelFollowup = 2520;
        public const uint GrinnauxOpening = 2522;
        public const uint AdelphelCharge = 2523;
        // P4.5, Haurchefant once the spear falls: "You...you are unharmed? Thank goodness..."
        public const uint HaurchefantUnharmed = 13580;
        // P5, King Thordan as Incarnation lands: "Vile dragons! My reign begins with your end!"
        public const uint VileDragons = 13599;
        // The revived trio answers: "What is thy bidding?" / "In the name of King Thordan..." /
        // "Glory be to the Fury...".
        public const uint ThyBidding = 13600;
        public const uint InTheNameOfThordan = 13601;
        public const uint GloryBeToTheFury = 13602;
        // Knights of the Round: "降临吧！我的骑士、我的龙啊！"; after Wrath of the Heavens "帝王的荣耀！"
        // (13582 and 13584 both read so; the clear's voice 8201185 follows 13584's moment); after Death of
        // the Heavens "我乃人中之神！" (13583/13585; voice 8201187 at Death block 10.0s). CN texts read from
        // the client's own NpcYell sheet.
        public const uint ToMeMyServants = 13581;
        public const uint ImperialGlory = 13584;
        // P2's copies of the two lines (P5 uses 13584/13585; the voices are the same).
        public const uint ImperialGloryP2 = 13582;
        public const uint SummonRoundTable = 2545;
        public const uint AscalonDragonEye = 2546;
        // The P6-P7 interlude (moeshen p7a, video 2's chat): Alphinaud's "埃斯蒂尼安阁下！", Estinien's
        // cry, then Alphinaud.
        public const uint CallEstinien = 13590;
        public const uint EstinienCry = 13592;
        public const uint ThatIsThordan = 13587;
        public const uint FusionPath = 13591;
        public const uint CarryEstinien = 13597;
        public const uint GodAmongMenP2 = 13583;
        public const uint GodAmongMen = 13585;
        // P5's end, King Thordan beaten (26215): "I yield... Have mercy, I beg you..."
        public const uint IYield = 13586;
        // Then, before his defeat (video 2, P5 164.5): "天真啊，光之使徒……你可不要为这份天真而后悔……"
        public const uint Naive = 13588;
    }

    // The vo_line voices retail plays with those lines, matched against clear 2's audio (cosine score of
    // the log spectrum around each line's moment): 0.82, 0.68 and 0.71. Knights of the Round's line and the trio's answers match none (unvoiced).
    public static class VoiceLineId
    {
        public const uint GrinnauxPull = 8201205;
        public const uint GrinnauxFirstSlash = 8201209;
        public const uint GrinnauxSecondSlash = 8201207;
        public const uint GrinnauxPrison = 8201208;
        public const uint CharibertChains = 8201212;
        public const uint CharibertFlame = 8201214;
        public const uint CharibertPrison = 8201215;
        public const uint ThordanSummonsKnights = 8201188;
        public const uint ThordanUltimateEnd = 8201189;
        public const uint ThordanAethericBurst = 8201183;
        public const uint VileDragons = 8201184;
        public const uint ImperialGlory = 8201185;
        public const uint GodAmongMen = 8201187;
    }

    // Speech-box lines (DragonsongZone.Talk): InstanceContentTextData 32600 + the value.
    public static class BattleTalkLine
    {
        public const uint RewindNarration = 0;     // "常言道历史不存在“如果”……"
        public const uint WarriorsOfLight = 1;     // "反抗神明的光之战士啊……看我将你的异能消除掉！"
        public const uint HumanThought = 2;        // "这就是人类的思想……我……"
        public const uint AscalonDevour = 4;       // "吞噬龙眼的圣剑阿斯卡隆啊……"
        public const uint EndWithstood = 5;        // "不可能……竟然扛住了神指引的终结？！"
        public const uint LightsPower = 6;         // "这、这就是光之力？！"
        public const uint FinalChorus = 7;         // "这就是灭绝的龙诗！"
        public const uint ChorusWithstood = 8;     // "竟然能抵御我的龙诗……赫拉斯瓦尔格！是你的力量吗？！"
        public const uint FilthyHumans = 10;       // "肮脏的人类！我要把你们撕成碎片！"
        public const uint ShivaVow = 11;           // "我向希瓦起誓过……"
        public const uint ThankYou = 12;           // "谢谢你，海德林的使徒……"
        public const uint MiracleNarration = 13;
        public const uint EnrageRoar = 14;         // "吼啊啊啊啊啊啊啊啊！！"
        public const uint Witness = 15;            // "哈哈哈哈！见证吧！畏惧吧！……"
        public const uint EdgeSorrow = 17;         // "吞噬龙眼的圣剑啊！用你悲叹的光辉……" (Exaflare's Edge)
        public const uint EdgeResentment = 18;     // "……用你怨念的光辉……" (Akh Morn's Edge)
        public const uint EdgeRegret = 19;         // "……用你悔恨的光辉……" (Gigaflare's Edge)
        public const uint MornAfahsEdge = 20;      // "坠入深渊吧！"
        // The foreign poet's narration before P2, P3, P6 and P7.
        public const uint P2Narration = 23;
        public const uint P3Narration = 24;
        public const uint P6Narration = 25;
        public const uint P7Narration = 26;
        public const uint IAsk = 27;               // "光之使徒啊，我在此发问。……"
        public const uint ThousandYears = 28;      // "难道你真心认为只要除掉我……"
    }

    public static class MapEffectId
    {
        public const uint EyeReveal = 0x00020001;
        public const uint EyeHide = 0x00040004;

        public static byte EyeSlotForBearing(float degrees)
            => (byte)(((int)MathF.Round(degrees / 45f) % 8 + 8) % 8);
    }

    public static class ModelStateId
    {
        // event_base/event_base_sleep: the fallen dragons lie in it until Incarnation; 0 lets them rise.
        // UNVERIFIED in game (the other lying rows: 16 battle_dead_1, 54 normal/dead_pose, 83 battle/dead_pose).
        public const byte Lying = 43;
    }

    public static class LockonId
    {
        public const uint HyperdimensionalSlash = 234;
        public const uint SkywardLeap = 330;
        public const uint SacredSeverFirst = 50;
        public const uint SacredSeverSecond = 51;
        public const uint Prey = 285;
        // Dive from Grace order 1, 2 and 3: 319..321.
        public const uint FirstInLine = 319;
        public const uint HeavensflameCircle = 281;
        public const uint HeavensflameTriangle = 282;
        public const uint HeavensflameSquare = 283;
        public const uint HeavensflameCross = 284;
        // P5 (FFLogs headmarkers): Skyward Leap and the Cauterize (green) bait.
        public const uint SkywardLeapP5 = 14;
        public const uint Cauterize = 20;
    }

    // Weather and BGM per phase, as the existing DSR environment table carries them (unverified
    // against a retail recording).
    public static class PhaseEnvironment
    {
        public const byte KnightsWeather = 2;
        public const ushort KnightsBgm = 920;
        public const byte ThordanWeather = 45;
        public const ushort ThordanBgm = 921;
        public const byte NidhoggWeather = 3;
        public const ushort NidhoggBgm = 922;
        public const byte EvilSkyWeather = 170;
    }

    // Scenario-local direction for a clock bearing in degrees, clockwise from north (-Z).
    public static Vector3 Bearing(float degrees, float radius)
    {
        var r = degrees * MathF.PI / 180f;
        return new Vector3(MathF.Sin(r) * radius, 0, -MathF.Cos(r) * radius);
    }

    // Where a ray from the center along `direction` meets the square arena's wall.
    public static Vector3 SquareWall(Vector3 direction)
    {
        var scale = SquareHalfSize / MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Z));
        return new Vector3(direction.X * scale, 0, direction.Z * scale);
    }
}
