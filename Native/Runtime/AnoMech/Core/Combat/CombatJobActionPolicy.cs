#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.Combat;

public static class CombatJobActionPolicy
{
    // The exported ComboReady flag only checks the preceding combo action.
    // Meikyo also enables the two area finishers in the job model.
    internal static bool ComboAvailable(CombatJobModelAction skill, bool meikyo) =>
        skill.ComboReady || meikyo && skill.Key is "GEKKO" or "KASHA" or "YUKIKAZE" or "MANGETSU" or "OKA";

    internal static string? AreaComboFor(CombatJobModelBridge model, CombatJobModelAction chosen) =>
        chosen.Key switch
        {
            "GEKKO" or "JINPU" or "KASHA" or "SHIFU" or "YUKIKAZE" when model.Resource("FUGETSU") == 0 => "MANGETSU",
            "KASHA" or "SHIFU" => "OKA",
            "GEKKO" or "JINPU" => "MANGETSU",
            _ => null
        };

    // Acknowledge these direct attacks at release. Combo routes include replacements
    // gated by a tracker. Machinist tools and shots also have a delayed impact.
    internal static bool NeedsManualAttackRelease(string job, CombatJobModelAction skill) => job switch
    {
        "PLD" => skill.HasCombo || skill.ActionId is 9 or 7381 or 16459 or 25748 or 25749 or 25750 or 16460 or 36918 or 36919,
        "DRK" => skill.HasCombo || skill.ActionId is 3617 or 3621 or 36928 or 36929 or 36930,
        "WAR" => skill.HasCombo || skill.ActionId is 31 or 41,
        "GNB" => skill.HasCombo || skill.ActionId is 16137 or 16141 or 16146 or 16147 or 16150 or 36937 or 36938 or 36939,
        "DRG" => skill.HasCombo || skill.ActionId is 75 or 86 or 16479 or 25770 or 3554 or 3556 or 36952,
        "MNK" => skill.ActionId is 53 or 54 or 56 or 61 or 62 or 66 or 70 or 74 or 16473 or 25767 or 36945 or 36946 or 36947,
        "NIN" => skill.HasCombo || skill.ActionId is 2240 or 2254,
        "SAM" => skill.HasCombo || skill.ActionId is 7477 or 7483 or 25780 or 36963,
        "RPR" => skill.HasCombo || skill.ActionId is 24373 or 24376,
        "VPR" => skill.ActionId is >= 34606 and <= 34625,
        "MCH" => skill.Kind is "weaponskill" or "ability",
        "DNC" => skill.HasCombo || skill.ActionId is 15989 or 15993,
        "RDM" => skill.ActionId is 7504 or 7512 or 7516 or 7527 or 7528 or 7529 or 7530 or 37002 or 37003
            or 45960 or 45961 or 45962,
        _ => false
    };

    internal static string? Level100Rotation(string job) => job switch
    {
        "NIN" => CombatNinja90Rotation.Level100,
        "DNC" => DancerCombo100,
        "DRK" => CombatDarkKnightActionPolicy.Level100,
        "WHM" => CombatWhiteMageActionPolicy.Level100,
        "SCH" => CombatScholarActionPolicy.Level100,
        "PLD" => CombatPaladinActionPolicy.Level100,
        "RPR" => CombatReaperActionPolicy.Level100,
        "RDM" => CombatRedMageActionPolicy.Level100,
        "MCH" => Machinist100,
        "PCT" => Pictomancer100,
        "BLM" => BlackMage100,
        "SMN" => Summoner100,
        "WAR" => Warrior100,
        "GNB" => Gunbreaker100,
        "AST" => Astrologian100,
        "SGE" => Sage100,
        "MNK" => Monk100,
        "DRG" => Dragoon100,
        "SAM" => Samurai100,
        "VPR" => Viper100,
        _ => null
    };

    internal static string? Level100GaugeProfile(string job) => job switch
    {
        "BRD" => CombatBardSongPolicy.Level100,
        "DNC" or "NIN" or "SAM" => Level100Rotation(job),
        "PLD" or "WAR" or "DRK" or "GNB" or "WHM" or "SCH" or "AST" or "SGE" or
        "MNK" or "DRG" or "RPR" or "VPR" or "MCH" or "BLM" or "SMN" or "RDM" or "PCT" => "cn-manual-job-gauge100-v1",
        _ => null
    };

    // In these selected rotations the job owns ordinary single-target GCDs. Other
    // buttons (including mobility, healers' spenders, and party support) retain their assignments.
    internal static uint OrdinaryAttackButton(string? rotation) => rotation switch
    {
        CombatRedMageActionPolicy.Level100 => 37004,
        CombatWhiteMageActionPolicy.Level100 => 25859,
        CombatScholarActionPolicy.Level100 => 25865,
        CombatPaladinActionPolicy.Level100 => 9,
        CombatDarkKnightActionPolicy.Level100 => 3617,
        _ => 0
    };

    internal static bool IsOrdinaryAttack(string? rotation, uint action) => rotation switch
    {
        CombatRedMageActionPolicy.Level100 => action != 16528 && CombatRedMageActionPolicy.IsAttackGcd(action),
        CombatWhiteMageActionPolicy.Level100 => action is 25859 or 16532,
        CombatScholarActionPolicy.Level100 => action is 25865 or 16540,
        CombatPaladinActionPolicy.Level100 => action is 9 or 15 or 3539,
        CombatDarkKnightActionPolicy.Level100 => action is 3617 or 3623 or 3632,
        _ => false
    };

    internal static bool IsOrdinaryWeave(string? rotation, uint action) =>
        rotation == CombatRedMageActionPolicy.Level100 && action is 7517 or 7519 or 7506 or 16527 or 7518 or 7521 or 7520 or 7561 or 7562 or 37005 or 37007;

    internal static bool FitsBeforeAssignment(CombatJobModelAction action, double seconds, bool needsGcd) =>
        seconds >= (needsGcd ? Math.Max(action.RecastSeconds, action.CastSeconds) : Math.Max(DefaultAbilityLock, action.CastSeconds) + WeaveSafety);

    internal const string Warrior100 = "cn-2026.10.06-war-rotation100-v1";
    internal const string Gunbreaker100 = "cn-2026.10.06-gnb-rotation100-v1";
    internal const string Astrologian100 = "cn-2026.10.06-ast-rotation100-v1";
    internal const string Sage100 = "cn-2026.10.06-sge-rotation100-v1";
    internal const string Monk100 = "cn-2026.10.06-mnk-rotation100-v1";
    internal const string Machinist100 = "cn-2026.10.06-mch-rotation100-v1";
    internal const string Summoner100 = "cn-2026.10.06-smn-rotation100-v1";
    internal const string Dragoon100 = "cn-2026.10.06-drg-rotation100-v1";
    internal const string BlackMage100 = "cn-2026.10.06-blm-rotation100-v1";
    internal const string Pictomancer100 = "cn-2026.10.06-pct-rotation100-v1";
    internal const string Samurai100 = "cn-2026.10.06-sam-rotation100-v1";
    internal const string Viper100 = "cn-2026.10.06-vpr-rotation100-v1";
    internal const string DancerCombo100 = "cn-2026.10.06-dnc-combo100-v1";

    internal static uint CurrentComboButton(CombatJobModelBridge model, uint planned) => (model.JobRotationProfile, planned) switch
    {
        (CombatNinja90Rotation.Level100, 2240 or 2242 or 2255 or 3563)
            when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 =>
            model.Resource("NIN_COMBO_TRACKER") switch
            {
                1 => 2242, 2 => CombatNinja90Rotation.ComboFinisher(model.Resource("KAZEMATOI")), _ => 2240
            },
        (CombatReaperActionPolicy.Level100, 24373 or 24374 or 24375) =>
            model.Resource("RPR_COMBO") switch { 1 => 24374, 2 => 24375, _ => 24373 },
        (DancerCombo100, >= 15989 and <= 15996 or 16005) when model.Resource("FLOURISHING_STARFALL") > 0 &&
            model.Actions(25792).Any(a => a.ActionId == 25792 && a.Ready) => 25792,
        (DancerCombo100, 25790 or 25792) when model.Resource(planned == 25790 ? "FLOURISHING_FINISH" : "FLOURISHING_STARFALL") == 0 &&
            model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0 =>
            model.Resource("ESPRIT_GAUGE") >= 50 ? (model.Resource("DANCE_OF_THE_DAWN_READY") > 0 ? 36985u : 16005u) : DancerFiller(model),
        (DancerCombo100, 15989 or 15990) => DancerFiller(model),
        // Saber Dance is replaced while Dawn is earned. A recorded Dawn may also arrive
        // before enough Esprit was generated, even though its proc is still present.
        (DancerCombo100, 16005) when model.Resource("DANCE_OF_THE_DAWN_READY") > 0 &&
            model.Resource("ESPRIT_GAUGE") >= 50 => 36985,
        (DancerCombo100, 36985) when model.Resource("ESPRIT_GAUGE") < 50 &&
            model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0 => DancerFiller(model),
        (DancerCombo100, 36985) when model.Resource("DANCE_OF_THE_DAWN_READY") == 0 => 16005,
        (DancerCombo100, 36983 or 36984) when
            (model.Resource("ESPRIT_GAUGE") == 100 || model.Resource("ESPRIT_GAUGE") >= 50 && model.Resource("FLOURISHING_FINISH") > 0) &&
            model.Resource(planned == 36983 ? "LAST_DANCE_READY" : "FINISHING_MOVE_READY") == 0 =>
            model.Resource("DANCE_OF_THE_DAWN_READY") > 0 ? 36985u : 16005u,
        (CombatDarkKnightActionPolicy.Level100, 3617 or 3623 or 3632) =>
            model.Resource("DRK_COMBO_TRACKER") switch { 1 => 3623, 2 => 3632, _ => 3617 },
        _ => planned
    };

    private static uint DancerFiller(CombatJobModelBridge model)
    {
        // Step aliases share button IDs. Only a ready, untransformed attack spends the proc.
        if (model.Actions(15992).Any(action => action.ActionId == 15992 && action.Ready)) return 15992;
        if (model.Actions(15991).Any(action => action.ActionId == 15991 && action.Ready)) return 15991;
        return model.Resource("CASCADE_COMBO") > 0 ? 15990u : 15989u;
    }

    internal static CombatJobModelAction? RecoverDancerAreaProc(CombatJobModelBridge model, uint planned)
    {
        if (model.JobRotationProfile != DancerCombo100 || planned is not (15995 or 15996) ||
            model.Resource("STANDARD_STEP") > 0 || model.Resource("TECHNICAL_STEP") > 0 ||
            model.Actions(planned).Any(a => a.ActionId == planned && a.Ready)) return null;
        var replacement = DancerFiller(model);
        return model.Actions(replacement).FirstOrDefault(a => a.ActionId == replacement && a.Ready && (!a.HasCombo || a.ComboReady));
    }

    // Each pair spends the same earned resource. Two full AoE hits exceed one single-target hit.
    internal static uint DancerAreaButton(uint attack, bool windmillCombo) => attack switch
    {
        15989 => windmillCombo ? 15994u : 15993u,
        15990 when windmillCombo => 15994,
        15991 => 15995, 15992 => 15996, 16007 => 16008, _ => 0
    };

    internal static CombatJobModelAction? RecoverAttackGcd(CombatJobModelBridge model, uint planned,
        CombatJobModelAction? available, Func<uint, bool> inRange, Func<float, bool> canCast)
    {
        // Recheck a delayed ranged filler against the current target. Do not replace
        // earned ranged attacks or enter the weaponskill chain during a mudra sequence.
        if (model.JobRotationProfile == CombatNinja90Rotation.Level100 && planned == 2247 &&
            model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 ||
            model.JobRotationProfile == CombatReaperActionPolicy.Level100 && planned == 24386 &&
            model.Resource("ENSHROUDED") == 0)
        {
            uint melee = planned == 2247
                ? CombatNinja90Rotation.SpendRaiju(model) ? 25778u : CurrentComboButton(model, 2240)
                : CombatReaperActionPolicy.EarnedStrike(model) is > 0 and var earned ? earned : CurrentComboButton(model, 24373);
            return inRange(melee) ? model.Actions(melee).FirstOrDefault(a => a.Ready &&
                (!a.HasCombo || a.ComboReady) && canCast(a.CastSeconds)) : null;
        }
        ReadOnlySpan<uint> options = (model.JobRotationProfile, planned) switch
        {
            (CombatDarkKnightActionPolicy.Level100, 3617 or 3623 or 3632 or 7392 or 36928 or 36929 or 36930) =>
                [36930, 36929, 36928, 7392, 3632, 3623, 3617, 3624],
            (CombatNinja90Rotation.Level100, 2240 or 2242 or 2255 or 3563 or 25774 or 25778)
                when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 =>
                [25778, 25774, CurrentComboButton(model, 2240), 2247],
            // Any other GCD consumes every earned stack. Keep the follow-up available
            // while the target is out of reach and retry it when melee resumes.
            (CombatReaperActionPolicy.Level100, 36970 or 36971) when model.Resource("EXECUTIONER") > 0 => [],
            (CombatReaperActionPolicy.Level100, 24382 or 24383) when model.Resource("SOUL_REAVER") > 0 => [],
            (CombatReaperActionPolicy.Level100, 24373 or 24374 or 24375 or 24380 or 24382 or 24383 or 24388 or 36970 or 36971) =>
                [36970, 36971, 24382, 24383, 24380, 24375, 24374, 24373, 24388, 24386],
            _ => []
        };
        if (options.IsEmpty || available is { Ready: true } && (!available.HasCombo || available.ComboReady) &&
            inRange(available.ActionId) && canCast(available.CastSeconds)) return null;
        foreach (var id in options)
        {
            if (!inRange(id)) continue;
            var action = model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && (!a.HasCombo || a.ComboReady));
            if (action != null && canCast(action.CastSeconds)) return action;
        }
        return null;
    }

    internal static CombatJobModelAction? HealInjury(CombatJobModelBridge model, int injured, Func<CombatJobModelAction, bool> held)
    {
        bool group = injured >= 3;
        (uint ability, uint spell) = model.JobRotationProfile switch
        {
            Astrologian100 => group ? (16553u, 3600u) : (3614u, 3610u),
            Sage100 => group ? (24299u, 24286u) : (24296u, 24284u),
            _ => (0u, 0u)
        };
        if (spell == 0) return null;
        var instant = model.Actions(ability).FirstOrDefault(a => a.ActionId == ability && a.Ready && !held(a));
        return instant ?? model.Actions(spell).FirstOrDefault(a => a.ActionId == spell && a.Ready && !held(a));
    }

    internal static uint HealerDamageSpell(CombatJobModelBridge model, uint planned, CombatActorToken target,
        double? targetableFor, bool fillerFitsMovement)
    {
        var (filler, periodic, effect, minimumWindow) = model.JobRotationProfile switch
        {
            CombatWhiteMageActionPolicy.Level100 => (25859u, 16532u, "DIA", 12d),
            CombatScholarActionPolicy.Level100 => (25865u, 16540u, "BIOLYSIS", 15d),
            _ => (0u, 0u, "", 0d)
        };
        if (planned == 17870 && filler == 25865 && fillerFitsMovement) planned = filler;
        if (filler == 0 || planned != filler && planned != periodic) return planned;
        var remaining = model.HostileEffectRemaining(effect, target);
        // Compare conservative whole three-second ticks with a filler GCD. A short-lived
        // enemy can still take an instant Dia while the White Mage is running.
        if (remaining > 3 || targetableFor is { } life && life < minimumWindow)
            return planned == periodic && fillerFitsMovement ? filler : planned;
        return model.Actions(periodic).Any(a => a.ActionId == periodic && a.Ready) ? periodic : planned;
    }

    private const double GcdReadyEpsilon = .05;
    private const double WeaveSafety = .05;
    private const double DefaultAbilityLock = .7;
    internal static bool RequiresMeleeTarget(CombatJobModelBridge? model) =>
        model is { Faulted: false } &&
        (CombatRedMageActionPolicy.RequiresMeleeTarget(model) || model.Resource("CRIMSON_STRIKE_READY") > 0);

    internal static bool CanFundRedMageCombo(decimal white, decimal black, decimal swordplay)
    {
        // Swordplay pays the next weaponskill first. The three steps cost 20, 15 and 15 of each colour.
        var remaining = swordplay switch { >= 3 => 0, 2 => 15, 1 => 30, _ => 50 };
        return Math.Min(white, black) >= remaining;
    }

    private static readonly IReadOnlyDictionary<string,string[]> Priorities=new Dictionary<string,string[]>
    {
        ["PLD"]="FIGHT_OR_FLIGHT REQUIESCAT EXPIACION CIRCLE_OF_SCORN GORING_BLADE CONFITEOR BLADE_OF_FAITH BLADE_OF_TRUTH BLADE_OF_VALOR ATONEMENT SUPPLICATION SEPULCHRE HOLY_SPIRIT ROYAL_AUTHORITY RIOT_BLADE FAST_BLADE".Split(' '),
        ["WAR"]="INNER_RELEASE INFURIATE UPHEAVAL INNER_CHAOS PRIMAL_REND FELL_CLEAVE STORMS_EYE STORMS_PATH MAIM HEAVY_SWING".Split(' '),
        ["DRK"]="DELIRIUM LIVING_SHADOW EDGE_OF_SHADOW CARVE_AND_SPIT SALTED_EARTH SALT_AND_DARKNESS SHADOWBRINGER BLOODSPILLER SOULEATER SYPHON_STRIKE HARD_SLASH".Split(' '),
        ["GNB"]="NO_MERCY BLOODFEST BLASTING_ZONE BOW_SHOCK HYPERVELOCITY JUGULAR_RIP ABDOMEN_TEAR EYE_GOUGE DOUBLE_DOWN SONIC_BREAK GNASHING_FANG SAVAGE_CLAW WICKED_TALON BURST_STRIKE SOLID_BARREL BRUTAL_SHELL KEEN_EDGE".Split(' '),
        ["WHM"]="PRESENCE_OF_MIND ASSIZE AFFLATUS_MISERY DIA GLARE_III".Split(' '),
        ["SCH"]="AETHERFLOW CHAIN_STRATAGEM ENERGY_DRAIN BIOLYSIS BROIL_IV".Split(' '),
        ["AST"]="ASTRAL_DRAW UMBRAL_DRAW DIVINATION LIGHTSPEED LORD_OF_CROWNS ORACLE COMBUST_III FALL_MALEFIC".Split(' '),
        ["SGE"]="PHLEGMA_III TOXIKON_II PNEUMA DOSIS_III".Split(' '),
        ["MNK"]="RIDDLE_OF_FIRE BROTHERHOOD PERFECT_BALANCE THE_FORBIDDEN_CHAKRA PHANTOM_RUSH RISING_PHOENIX ELIXIR_FIELD CELESTIAL_REVOLUTION DRAGON_KICK BOOTSHINE TWIN_SNAKES TRUE_STRIKE DEMOLISH SNAP_PUNCH".Split(' '),
        // DRG: inside a burst the bots weave about one oGCD per GCD, so the order decides which are used. Stardiver (720) and Nastrond (720)
        // follow Geirskogul (which opens their Life of the Dragon window) ahead of Mirage Dive and High Jump (~380-400), as a player takes them;
        // High Jump and Mirage Dive led, and both Dragoons ended the third P2 burst with Stardiver and Dragonfire Dive unused (game run 2026-11-15 02:04).
        ["DRG"]="LANCE_CHARGE BATTLE_LITANY GEIRSKOGUL NASTROND STARDIVER MIRAGE_DIVE HIGH_JUMP DRAGONFIRE_DIVE WYRMWIND_THRUST RAIDEN_THRUST DRAKESBANE WHEELING_THRUST FANG_AND_CLAW CHAOTIC_SPRING HEAVENS_THRUST DISEMBOWEL VORPAL_THRUST TRUE_THRUST".Split(' '),
        ["NIN"]="MUG DOKUMORI BUNSHIN KASSATSU ASSASSINATE DREAM_WITHIN_A_DREAM BHAVACAKRA HELLFROG_MEDIUM FUMA_SHURIKEN RAITON SUITON HYOSHO_RANRYU PHANTOM_KAMAITACHI FLEETING_RAIJU FORKED_RAIJU ARMOR_CRUSH AEOLIAN_EDGE GUST_SLASH SPINNING_EDGE".Split(' '),
        ["SAM"]="MEIKYO_SHISUI IKISHOTEN HISSATSU_SENEI HISSATSU_SHINTEN OGI_NAMIKIRI KAESHI_NAMIKIRI MIDARE_SETSUGEKKA KAESHI_SETSUGEKKA HIGANBANA GEKKO KASHA YUKIKAZE JINPU SHIFU HAKAZE".Split(' '),
        ["RPR"]="ARCANE_CIRCLE GLUTTONY ENSHROUD LEMURES_SLICE COMMUNIO VOID_REAPING CROSS_REAPING GIBBET GALLOWS BLOOD_STALK SOUL_SLICE PLENTIFUL_HARVEST SHADOW_OF_DEATH INFERNAL_SLICE WAXING_SLICE SLICE".Split(' '),
        ["VPR"]="SERPENTS_IRE REAWAKEN UNCOILED_FURY VICEWINDER HUNTERS_COIL SWIFTSKINS_COIL DEATH_RATTLE LAST_LASH FLANKSTING_STRIKE FLANKSBANE_FANG HINDSTING_STRIKE HINDSBANE_FANG HUNTERS_STING SWIFTSKINS_STING REAVING_FANGS STEEL_FANGS".Split(' '),
        ["BRD"]="WANDERERS_MINUET MAGES_BALLAD ARMYS_PAEON RAGING_STRIKES BATTLE_VOICE RADIANT_FINALE BARRAGE EMYPREAL_ARROW SIDEWINDER PITCH_PERFECT BLOODLETTER BLAST_ARROW APEX_ARROW REFULGENT_ARROW CAUSTIC_BITE STORMBITE BURST_SHOT".Split(' '),
        ["MCH"]="REASSEMBLE BARREL_STABILIZER HYPERCHARGE WILDFIRE AUTOMATON_QUEEN GAUSS_ROUND RICOCHET DRILL AIR_ANCHOR CHAIN_SAW BLAZING_SHOT HEATED_CLEAN_SHOT HEATED_SLUG_SHOT HEATED_SPLIT_SHOT".Split(' '),
        ["DNC"]="TECHNICAL_STEP STANDARD_STEP EMBOITE ENTRECHAT JETE PIROUETTE QUADRUPLE_TECHNICAL_FINISH DOUBLE_STANDARD_FINISH DEVILMENT FLOURISH FAN_DANCE_IV FAN_DANCE_III FAN_DANCE STARFALL_DANCE SABER_DANCE REVERSE_CASCADE FOUNTAINFALL FOUNTAIN CASCADE".Split(' '),
        ["BLM"]="LEY_LINES TRIPLECAST AMPLIFIER XENOGLOSSY PARADOX THUNDER_III DESPAIR FIRE_IV FIRE FIRE_III BLIZZARD_IV BLIZZARD_III BLIZZARD".Split(' '),
        ["SMN"]="SEARING_LIGHT ENERGY_DRAIN FESTER ENKINDLE_BAHAMUT ENKINDLE_PHOENIX DEATHFLARE REKINDLE ASTRAL_IMPULSE FOUNTAIN_OF_FIRE RUBY_RITE TOPAZ_RITE EMERALD_RITE SUMMON_BAHAMUT SUMMON_PHOENIX SUMMON_IFRIT SUMMON_TITAN SUMMON_GARUDA CRIMSON_CYCLONE CRIMSON_STRIKE MOUNTAIN_BUSTER SLIPSTREAM RUIN_IV RUIN_III".Split(' '),
        ["RDM"]="EMBOLDEN MANAFICATION FLECHE CONTRE_SIXTE ENGAGEMENT CORPS_A_CORPS VERHOLY VERFLARE SCORCH RESOLUTION ENCHANTED_REDOUBLEMENT ENCHANTED_ZWERCHHAU ENCHANTED_RIPOSTE VERSTONE VERFIRE VERAERO_III VERTHUNDER_III JOLT_II".Split(' '),
        ["PCT"]="STARRY_MUSE STRIKING_MUSE MOG_OF_THE_AGES POM_MUSE WINGED_MUSE HAMMER_STAMP HAMMER_BRUSH POLISHING_HAMMER SUBTRACTIVE_PALETTE COMET_IN_BLACK HOLY_IN_WHITE BLIZZARD_IN_CYAN STONE_IN_YELLOW THUNDER_IN_MAGENTA WATER_IN_BLUE AERO_IN_GREEN FIRE_IN_RED".Split(' '),
    };
    public static IReadOnlyList<string> Priority(string job)=>Priorities.TryGetValue(job,out var keys)?keys:[];
    public static CombatJobModelAction? SelectUniversalMitigation(string job,CombatJobModelBridge model,
        CombatJobNativeData data,Func<uint,CombatJobActionMetadata?> metadata)
    {
        return model.Actions().Where(action=>action.Ready&&action.Kind=="ability"&&action.CastSeconds==0&&
            action.GrantedResource is{} key&&model.Resource(key)==0&&data.Status(job,key) is{} status&&
            Mitigation.ByStatusId.TryGetValue(status,out var effect)&&effect.Damage is >0 and <1&&
            effect.Magic==0&&effect.Physical==0&&!effect.IsShield&&effect.MaxHp==0&&
            metadata(action.ActionId) is{CanTargetSelf:true}).OrderBy(action=>action.RecastSeconds).FirstOrDefault();
    }
    // The source encodes Opo, Raptor and Coeurl beast chakra as 1, 2 and 3. A Lunar Nadi
    // needs three identical forms, a Solar Nadi needs three distinct forms. The source
    // resolves which Blitz is legal and consumes the gauge when that attack confirms.
    internal static int MonkBlitzPriority(string action, int desiredForm) => action switch
    {
        "ELIXIR_FIELD" or "ELIXIR_BURST" or "RISING_PHOENIX" or "PHANTOM_RUSH" or "CELESTIAL_REVOLUTION" => 2,
        "DRAGON_KICK" or "BOOTSHINE" or "LEAPING_OPO" when desiredForm == 1 => 1,
        "TWIN_SNAKES" or "TRUE_STRIKE" or "RISING_RAPTOR" when desiredForm == 2 => 1,
        "DEMOLISH" or "SNAP_PUNCH" or "POUNCING_COEURL" when desiredForm == 3 => 1,
        _ => 0,
    };

    // Spend a different legal GCD if this stack can reach a stronger hit without overflow.
    private static bool BankPolyglot(CombatJobModelBridge model, double windowIn, double targetClosesIn, double recast)
    {
        const double xenoglossyApplicationDelay = .63;
        if (recast <= 0 || Math.Ceiling(windowIn / recast) * recast + xenoglossyApplicationDelay >= targetClosesIn) return false;
        var gauge = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").ValueEquals("POLYGLOT"));
        var held = gauge.GetProperty("value").GetInt32();
        var cap = gauge.GetProperty("max").GetInt32();
        var period = gauge.GetProperty("timeout").GetDouble();
        var horizon = windowIn + recast;
        if (held <= 0 || period <= 0 || horizon > cap * period || gauge.GetProperty("remaining") is not { ValueKind: JsonValueKind.Number } timer) return false;
        // A full gauge can safely wait one or two GCDs when the next stack comes after the planned burst.
        if (held == cap && windowIn > 2 * recast) return false;
        var natural = NaturalStacksBefore(horizon, timer.GetDouble(), period);
        var gains = natural + (model.SecondsToNextCharge("cd_AMPLIFIER") <= horizon ? 1 : 0);
        return held + gains <= cap;
    }

    private static int NaturalStacksBefore(double horizon, double next, double interval) =>
        horizon < next ? 0 : 1 + (int)Math.Floor((horizon - next) / interval);

    internal static bool ReserveLeyLines((float Left, float UntilNext)? burst, int charges, int capacity,
        double nextCharge, double? targetableFor)
    {
        if (burst is not { Left: <= 0, UntilNext: > 1 } window || charges != 1 || charges >= capacity) return false;
        var wait = window.UntilNext - 1;
        return wait <= 1.5 * CombatDsrLeyLinesRules.Duration && nextCharge > wait &&
            (targetableFor == null || wait + CombatDsrLeyLinesRules.Duration <= targetableFor);
    }

    internal static uint CountdownSpell(uint job, int level) => (job, level) switch
    {
        (24, 100) => 25859,
        (28, 100) => 25865,
        (33, 100) => 25871,
        (40, 100) => 24312,
        (35, 100) => 25856,
        (25, 100) => 154,
        (27, 100) => 3579,
        (42, 100) => 34688,
        _ => 0,
    };

    internal static bool CanTransposeForFirestarter(CombatJobModelBridge model) =>
        model.Resource("UMBRAL_ICE") == 3 && model.Resource("UMBRAL_HEART") == 3 && model.Resource("MANA") >= 10000 &&
        model.Resource("PARADOX") == 0 && model.Resource("FIRESTARTER") > 0;

    internal static CombatJobModelAction? PrepareTargetReturn(CombatJobModelBridge model, double targetReturnsIn,
        Func<CombatJobModelAction, bool> held)
    {
        if (model.JobRotationProfile == BlackMage100)
        {
            if (targetReturnsIn <= Math.Max(0, GcdRemaining(model))) return null;
            var gauge = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").ValueEquals("POLYGLOT"));
            if (gauge.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } tick &&
                targetReturnsIn >= DefaultAbilityLock && model.Resource("POLYGLOT") + 1 +
                NaturalStacksBefore(targetReturnsIn, tick.GetDouble(), gauge.GetProperty("timeout").GetDouble()) <= gauge.GetProperty("max").GetInt32() &&
                model.Actions(25796).FirstOrDefault(a => a.Key == "AMPLIFIER" && a.Ready && !held(a)) is { } amplifier) return amplifier;
            if (model.Resource("ASTRAL_FIRE") > 0 && model.Resource("ASTRAL_SOUL") < 6 &&
                model.Resource("MANA") < 6000 && targetReturnsIn > 10)
                return model.Actions(149).FirstOrDefault(a => a.Key == "TRANSPOSE" && a.Ready && !held(a));
            if (model.Resource("UMBRAL_ICE") > 0 && targetReturnsIn >= 2.5 &&
                (model.Resource("UMBRAL_HEART") < 3 || model.Resource("MANA") < 10000))
                return model.Actions(16506).FirstOrDefault(a => a.Key == "UMBRAL_SOUL" && a.Ready && !held(a));
            return null;
        }
        if (targetReturnsIn is <= 0 or > 15) return null;
        if (model.JobRotationProfile == Machinist100)
        {
            if (model.Resource("HYPERCHARGED") > 0 || model.Resource("FULL_METAL_MACHINIST") > 0) return null;
            return model.Actions(7414).FirstOrDefault(a => a.Key == "BARREL_STABILIZER" && a.Ready && !held(a));
        }
        if (model.JobRotationProfile == Viper100)
        {
            if (model.Resource("RATTLING_COIL") >= 3 || model.Resource("READY_TO_REAWAKEN") > 0 ||
                model.Resource("REAWAKENED") > 0) return null;
            return model.Actions(34647).FirstOrDefault(a => a.Key == "SERPENTS_IRE" && a.Ready && !held(a));
        }
        var samurai90 = model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            model.Snapshot.GetProperty("job").ValueEquals("SAM");
        if (model.JobRotationProfile != Samurai100 && !samurai90) return null;
        if (samurai90 && (!double.IsFinite(targetReturnsIn) || targetReturnsIn < DefaultAbilityLock)) return null;
        // Restore a missing damage buff with a real combo finisher as soon as the boss returns.
        if (targetReturnsIn <= 5 && model.Resource("FUGETSU") == 0 && model.Resource("MEIKYO_SHISUI") == 0 &&
            model.Actions(7499).FirstOrDefault(a => a.Key == "MEIKYO_SHISUI" && a.Ready && !held(a)) is { } meikyo) return meikyo;
        // Leave at least half of Ogi's 30s duration after the return. Only
        // the level 100 rotation can also have a pending Zanshin.
        if (model.Resource("KENKI") > 50 || model.Resource("OGI_READY") > 0 ||
            !samurai90 && model.Resource("ZANSHIN_READY") > 0) return null;
        return model.Actions(16482).FirstOrDefault(a => a.Key == "IKISHOTEN" && a.Ready && !held(a));
    }

    internal static bool ReserveHypercharge(double wildfireIn, decimal heat, double? freeChargeRemaining, double? targetableFor)
    {
        // One Hypercharge supplies five 1.5s weaponskills. Keep the last available
        // use for Wildfire if there is no time to earn another 50 heat beforehand.
        if (wildfireIn is <= 0 or > 16 || targetableFor <= wildfireIn + 1.5 || heat >= 90) return false;
        return freeChargeRemaining == null || heat < 50 && freeChargeRemaining > wildfireIn + DefaultAbilityLock;
    }

    internal static bool InsidePictomancerLandscape(Vector3 position, Vector3 center)
    {
        var offset = position - center;
        return offset.X * offset.X + offset.Z * offset.Z <= 7.5f * 7.5f;
    }

    // Paint missing canvases during target downtime. Readiness on the real motif rows
    // enforces depiction order and prevents repainting a canvas that is already full.
    internal static CombatJobModelAction? PreparePictomancerCanvas(CombatJobModelBridge model, Func<CombatJobModelAction, bool> held)
    {
        if (model.JobRotationProfile != Pictomancer100 &&
            !(model.Snapshot.GetProperty("job").ValueEquals("PCT") && model.Snapshot.GetProperty("level").GetInt32() == 90) ||
            GcdRemaining(model) > GcdReadyEpsilon) return null;
        ReadOnlySpan<uint> motifs = [34669, 34668, 34664, 34665, 34666, 34667];
        foreach (var id in motifs)
            if (model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && !held(a)) is { } motif) return motif;
        return null;
    }

    internal static int NextMonkBlitzForm(bool lunar, bool solar, int first, int second)
    {
        if (!lunar || solar || first != 1 && second != 1) return 1;
        return first != 2 && second != 2 ? 2 : 3;
    }

    // `held`: actions the caller's duty plan keeps for later (Dragonsong's burst windows).
    internal static CombatJobModelAction? Select80(CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> held, bool moving)
    {
        if (model.NumericProfileId != CombatHitSettlement.Level80 || model.BaseNumericProfile.Level != 80)
            throw new InvalidOperationException("The level 80 selector requires an owned level 80 model.");
        if (!model.SourceCanAct) return null;
        var job = model.Snapshot.GetProperty("job").GetString()!;
        return Select(job, model, target, metadata, held, shortCircuitAdmission: true, gcdAware: true,
            moving: moving, targetLifetime: model.BossModWindow?.DowntimeIn);
    }

    public static CombatJobModelAction? Select(string job,CombatJobModelBridge model,CombatActorToken target,Func<uint,CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction,bool>? held=null,bool shortCircuitAdmission=false,string? actionQueryProfile=null,bool gcdAware=false, bool moving=false,
        IReadOnlyList<string>? priorityOverride=null, bool bardRecoveryWeave=false, double? targetLifetime=null, double? secondTargetIn=null,
        (float Left, float UntilNext)? partyBurst=null, double? enrageReleaseIn=null, Func<uint, bool>? hitsTwoOriginals=null, double? stationaryCastWindow=null)
    {
        var order=(priorityOverride ?? Priority(job)).ToArray();
        var level = model.Snapshot.GetProperty("level").GetInt32();
        bool summoner100 = gcdAware && model.JobRotationProfile == Summoner100;
        bool dragoon100 = gcdAware && model.JobRotationProfile == Dragoon100;
        if (summoner100) order = ["SEARING_LIGHT", "SEARING_FLASH", "ENERGY_DRAIN", "NECROTIZE",
            "ENKINDLE_SOLAR_BAHAMUT", "SUNFLARE", "ENKINDLE_BAHAMUT", "DEATHFLARE", "ENKINDLE_PHOENIX",
            "MOUNTAIN_BUSTER", "SUMMON_SOLAR_BAHAMUT", "SUMMON_BAHAMUT", "SUMMON_PHOENIX", "UMBRAL_IMPULSE",
            "ASTRAL_IMPULSE", "FOUNTAIN_OF_FIRE", "CRIMSON_STRIKE", "CRIMSON_CYCLONE", "SLIPSTREAM",
            "RUBY_RITE", "TOPAZ_RITE", "EMERALD_RITE", "SUMMON_TITAN_II", "SUMMON_IFRIT_II", "SUMMON_GARUDA_II", "RUIN_IV", "RUIN_III"];
        if (dragoon100) order = ["STARCROSS", "RISE_OF_THE_DRAGON", ..order, "LANCE_BARRAGE", "SPIRAL_BLOW"];
        var summoner90 = gcdAware && job == "SMN" && level == 90;
        var garudaFavor = (summoner90 || summoner100) && model.Resource("GARUDAS_FAVOR") > 0;
        if (garudaFavor && model.Resource("SWIFTCAST") == 0)
            order = [..order, "SWIFTCAST"];
        var redMageShared = gcdAware && job == "RDM";
        if (redMageShared)
            order = level >= 100
                ? ["PREFULGENCE", "VICE_OF_THORNS", "EMBOLDEN", "MANAFICATION", "FLECHE", "CONTRE_SIXTE", "ACCELERATION", "SWIFTCAST",
                   "ENGAGEMENT", "CORPS_A_CORPS", "RESOLUTION", "SCORCH", "VERHOLY", "VERFLARE", "ENCHANTED_REDOUBLEMENT",
                   "ENCHANTED_ZWERCHHAU", "ENCHANTED_RIPOSTE", "VERAERO_III", "VERTHUNDER_III", "GRAND_IMPACT", "VERSTONE", "VERFIRE", "JOLT_III", "JOLT_II"]
                : [..order, "ACCELERATION", "SWIFTCAST"];
        var blackMage100 = gcdAware && model.JobRotationProfile == BlackMage100;
        var synced80 = gcdAware && level == 80 && model.NumericProfileId == CombatHitSettlement.Level80;
        var blackMage80 = synced80 && job == "BLM";
        if (blackMage80)
            order = ["MANAFONT", "LEY_LINES", "TRIPLECAST", "SWIFTCAST", "THUNDER_III", "XENOGLOSSY",
                "DESPAIR", "FIRE_IV", "BLIZZARD_IV", "FIRE_III", "BLIZZARD_III", "BLIZZARD"];
        if (blackMage100) order = ["TRANSPOSE", "LEY_LINES", "MANAFONT", "AMPLIFIER", "TRIPLECAST", "SWIFTCAST", "HIGH_THUNDER", "FLARE_STAR",
            "XENOGLOSSY", "PARADOX", "DESPAIR", "FIRE_IV", "BLIZZARD_IV", "FIRE_III", "BLIZZARD_III"];
        bool cleaveFire = blackMage100 && hitsTwoOriginals?.Invoke(162) == true;
        bool cleaveFoul = blackMage100 && hitsTwoOriginals?.Invoke(7422) == true;
        bool cleaveThunder = blackMage100 && hitsTwoOriginals?.Invoke(36987) == true;
        if (cleaveFire || cleaveFoul || cleaveThunder) order = [..order, "FLARE", "FOUL", "HIGH_THUNDER_II"];
        // At level 100 Despair is an instant. Spend the last affordable fire GCD before the target disappears.
        var lastFireGcd = blackMage100 && targetLifetime is > .56 and <= 3 && model.Resource("ASTRAL_FIRE") == 3;
        // While the final cast is visible, instant fire spells also open a weave for the last Amplifier.
        var finalBlackMageCast = blackMage100 && enrageReleaseIn > GcdRemaining(model) + DefaultAbilityLock;
        var machinist = gcdAware && model.JobRotationProfile == Machinist100;
        if (machinist) order = ["EXCAVATOR", "FULL_METAL_FIELD", "QUEEN_OVERDRIVE", ..order];
        // Overdrive starts Pile Bunker on the next tick, including the gap after the third punch.
        bool finishQueen = machinist && enrageReleaseIn is > 0 and <= 4 && model.Resource("QUEEN_FINISHERS") == 2;
        bool finalWildfire = machinist && targetLifetime is > 0 and <= 1.5 && model.Resource("WILDFIRE_HITS") > 0;
        if (finalWildfire) order = ["DETONATOR", ..order];
        var pct100 = gcdAware && model.JobRotationProfile == Pictomancer100;
        var pctCanvas = pct100 || gcdAware && job == "PCT" && (level == 90 || synced80);
        if (pctCanvas) order = [..order, "HAMMER_MOTIF", "POM_MOTIF", "WING_MOTIF", "STARRY_SKY_MOTIF"];
        if (pct100) order = ["STAR_PRISM", "RAINBOW_DRIP", "RETRIBUTION_OF_THE_MADEEN", "MOG_OF_THE_AGES", "CLAWED_MUSE", "FANGED_MUSE", ..order, "CLAW_MOTIF", "MAW_MOTIF"];
        var pctTravel = pctCanvas && model.BossModWindow?.Phase == "P6";
        if (pctTravel && moving && model.Resource("SWIFTCAST") == 0) order = [..order, "SWIFTCAST"];
        var inspire = pctCanvas && model.Resource("HYPERPHANTASIA") > 0 && model.Snapshot.GetProperty("resources").EnumerateArray()
            .Any(r => r.GetProperty("key").ValueEquals("INSPIRATION") && r.GetProperty("enabled").GetBoolean() && r.GetProperty("value").GetInt32() > 0);
        var pctInBurst = pctCanvas && (model.Resource("STARRY_MUSE") > 0 || partyBurst is { Left: > 3 } || (model.BossModWindow?.RaidBuffsLeft ?? 0) > 3);
        int CanvasPriority(CombatJobModelAction action)
        {
            if (!pctCanvas) return 0;
            if (pct100 && action.Key is "STAR_PRISM" or "RAINBOW_DRIP") return 6;
            // At the final release a banked instant can land before a new colour cast.
            if (pct100 && targetLifetime is > 0 and <= 2.5 && action.CastSeconds == 0 && action.DamagePotency > 0) return 5;
            if (pctCanvas && action.Key == "HOLY_IN_WHITE" && !moving && model.Resource("PAINT") < 5) return -1;
            if (inspire && action.Key is "BLIZZARD_IN_CYAN" or "STONE_IN_YELLOW" or "THUNDER_IN_MAGENTA" or
                "FIRE_IN_RED" or "AERO_IN_GREEN" or "WATER_IN_BLUE" or "COMET_IN_BLACK" or "HOLY_IN_WHITE") return 5;
            // Keep one white paint for a moving GCD if an ordinary spell can hit now.
            if (pctTravel && !moving && action.Key == "HOLY_IN_WHITE" && model.Resource("PAINT") == 1) return -1;
            // A Swiftcast finisher supplies the next moving GCD when the palette is empty.
            if (pctTravel && moving && model.Resource("PAINT") == 0 && model.Resource("SWIFTCAST") > 0 &&
                action.Key is "WATER_IN_BLUE" or "THUNDER_IN_MAGENTA") return 4;
            if (action.Key is "HAMMER_STAMP" or "HAMMER_BRUSH" or "POLISHING_HAMMER") return 3;
            var muse = action.Key switch
            {
                "HAMMER_MOTIF" => "cd_STEEL_MUSE",
                "POM_MOTIF" or "WING_MOTIF" or "CLAW_MOTIF" or "MAW_MOTIF" => "cd_LIVING_MUSE",
                "STARRY_SKY_MOTIF" => "cd_SCENIC_MUSE",
                _ => null,
            };
            if (muse == null) return 0;
            if (pctInBurst) return -1;
            var charge = model.Snapshot.GetProperty("cooldowns").EnumerateArray().FirstOrDefault(c => c.GetProperty("key").GetString() == muse);
            return charge.ValueKind == JsonValueKind.Object && (charge.GetProperty("stacks").GetInt32() > 0 ||
                charge.GetProperty("nextStack").GetDouble() <= action.RecastSeconds) ? 2 : -1;
        }
        var monk90 = gcdAware && job == "MNK" && level == 90;
        bool monk100 = gcdAware && model.JobRotationProfile == Monk100;
        if (monk100) order = ["FIRES_REPLY", "WINDS_REPLY", "ELIXIR_BURST", ..order, "RIDDLE_OF_WIND", "LEAPING_OPO", "RISING_RAPTOR", "POUNCING_COEURL"];
        if (model.JobRotationProfile == Warrior100) order = ["PRIMAL_WRATH", "PRIMAL_RUINATION", ..order];
        if (model.JobRotationProfile == Gunbreaker100) order = ["LION_HEART", "NOBLE_BLOOD", "REIGN_OF_BEASTS", ..order];
        if (model.JobRotationProfile == Sage100) order = ["EUKRASIAN_DOSIS_III", "EUKRASIA", "PSYCHE", ..order];
        if (synced80 && job == "SGE") order = ["EUKRASIAN_DOSIS_II", "EUKRASIA", ..order];
        if (model.JobRotationProfile == Astrologian100) order = ["THE_BALANCE", "THE_SPEAR", ..order];
        var monkForm = (monk90 || monk100) && model.Resource("PERFECT_BALANCE") > 0
            ? NextMonkBlitzForm(model.Resource("LUNAR_NADI") > 0, model.Resource("SOLAR_NADI") > 0,
                (int)model.Resource("BEAST_CHAKRA_1"), (int)model.Resource("BEAST_CHAKRA_2")) : 0;
        var reaper100 = gcdAware && model.JobRotationProfile == CombatReaperActionPolicy.Level100;
        var maintainReaperMark = gcdAware && job == "RPR" && (reaper100 || level == 90 || synced80);
        if (maintainReaperMark)
            order = ["PERFECTIO", "SACRIFICIUM", "EXECUTIONERS_GIBBET", "EXECUTIONERS_GALLOWS", ..order,
                "UNVEILED_GIBBET", "UNVEILED_GALLOWS", "HARVEST_MOON", "HARPE"];
        var viper = job == "VPR";
        if (gcdAware && job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN" or "RDM" or "PCT") &&
            (level >= 100 || model.BossModWindow?.Phase is ("P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7")) &&
            model.Resource("MANA") < 6000)
            order = [..order, "LUCID_DREAMING"];
        var viper100 = viper && level >= 100;
        var coilsFull = viper && level >= 82 && model.Resource("RATTLING_COIL") >= (viper100 ? 3 : 2);
        var missingViperHaste = viper && model.Resource("SWIFTSCALED") == 0;
        var establishViperBuffs = viper && (missingViperHaste || model.Resource("HUNTERS_INSTINCT") == 0);
        if (viper && level >= 75) order = ["TWINFANG_BITE", "TWINBLOOD_BITE", ..order];
        if (viper && level >= 90) order = ["FIRST_GENERATION", "SECOND_GENERATION", "THIRD_GENERATION", "FOURTH_GENERATION", ..order];
        if (viper && level >= 92) order = ["UNCOILED_TWINFANG", "UNCOILED_TWINBLOOD", ..order];
        if (viper && level >= 96) order = ["OUROBOROS", ..order];
        var viperReach = viper && (gcdAware || viper100);
        if (viper && level >= 15) order = [..order, "WRITHING_SNAP"];
        if (viper100) order = ["FIRST_LEGACY", "SECOND_LEGACY", "THIRD_LEGACY", "FOURTH_LEGACY", ..order];
        if (monk90) order = [..order, "RIDDLE_OF_WIND"];
        var scholarMovement = gcdAware && job == "SCH" && level is 80 or 90 &&
            (model.BossModWindow?.HasMovementPlan == true || CombatDragonsong90ActionPolicy.ScholarMovementPhase(model.BossModWindow?.Phase));
        if (scholarMovement)
            order = [..order, "RUIN_II"];
        var samurai90 = gcdAware && job == "SAM" && level == 90;
        var samurai100 = gcdAware && model.JobRotationProfile == Samurai100;
        var samurai = samurai90 || samurai100 || synced80 && job == "SAM";
        if (samurai100) order = ["ZANSHIN", "TENDO_KAESHI_SETSUGEKKA", "TENDO_SETSUGEKKA", ..order, "GYOFU"];
        if (samurai100 && enrageReleaseIn > 0)
            order = ["TENDO_KAESHI_GOKEN", "KAESHI_GOKEN", "TENDO_GOKEN", "TENKA_GOKEN", ..order];
        var meikyo = samurai && model.Resource("MEIKYO_SHISUI") > 0;
        if (samurai) order = ["SHOHA", ..order];
        var redMageDive = redMageShared && model.BossModWindow?.Phase == "P3" && level == 90;
        var checkReach = samurai || viperReach || maintainReaperMark || redMageShared;
        var caster = checkReach ? model.BossModActor(model.SourceActor) : null;
        var enemy = checkReach ? model.BossModActor(target) : null;
        var samuraiMeleeRange = samurai ? metadata(7477)?.EffectiveRange ?? 3 : 3;
        var inMelee = (samurai || viperReach || maintainReaperMark) && caster != null && enemy != null &&
            System.Numerics.Vector3.Distance(caster.Position, enemy.Position) <=
                samuraiMeleeRange + caster.HitboxRadius + enemy.HitboxRadius;
        if (samurai) order = [..order, "ENPI"];
        // During a dive route, prepare a real instant cast when movement prevents the next hardcast.
        if (redMageDive && moving && !CombatRedMageActionPolicy.HasInstantSpellGrant(model))
            order = ["ACCELERATION", ..order];
        order = order.Distinct(StringComparer.Ordinal).ToArray();
        var all=model.RotationActions(actionQueryProfile,order);
        var ranks=order.Select((key,index)=>(key,index)).ToDictionary(entry=>entry.key,entry=>entry.index);
        if (redMageShared && CombatRedMageActionPolicy.ChooseWhiteLongSpell(
                model.Resource("WHITE_MANA"), model.Resource("BLACK_MANA"),
                model.Resource("VERSTONE_READY") > 0, model.Resource("VERFIRE_READY") > 0))
        {
            if (ranks.ContainsKey("VERTHUNDER_III") && ranks.ContainsKey("VERAERO_III"))
                (ranks["VERTHUNDER_III"], ranks["VERAERO_III"]) = (ranks["VERAERO_III"], ranks["VERTHUNDER_III"]);
            if (ranks.ContainsKey("VERFLARE") && ranks.ContainsKey("VERHOLY"))
                (ranks["VERFLARE"], ranks["VERHOLY"]) = (ranks["VERHOLY"], ranks["VERFLARE"]);
        }
        if (synced80)
            foreach (var row in all)
                if (row.LevelResolvedKey is { } tier && tier != row.Key && ranks.TryGetValue(row.Key, out var rank))
                    ranks[tier] = Math.Min(rank, ranks.GetValueOrDefault(tier, int.MaxValue));
        foreach(var alias in all)
        {
            if(!alias.HotbarEntry||alias.ResolvedKey==null||!ranks.TryGetValue(alias.Key,out var rank)||order.Contains(alias.ResolvedKey))continue;
            ranks[alias.ResolvedKey]=Math.Min(rank,ranks.GetValueOrDefault(alias.ResolvedKey,int.MaxValue));
        }
        var admission=shortCircuitAdmission?new Dictionary<string,bool>():null;
        bool Admitted(CombatJobModelAction action)
        {
            if(admission?.TryGetValue(action.Key,out var cached)==true)return cached;
            var allowed=metadata(action.ActionId)!=null&&held?.Invoke(action)!=true;
            if (allowed && checkReach && caster != null && enemy != null)
                allowed = CombatAttackTarget.CanSubmit(action, metadata(action.ActionId),
                    caster.Position, caster.HitboxRadius, enemy.Position, enemy.HitboxRadius, (redMageDive || samurai100) && moving);
            if(admission!=null)admission[action.Key]=allowed;
            return allowed;
        }
        var candidates=all.Where(a=>a.Ready&&ComboAvailable(a,meikyo)&&a.Kind!="limitbreak"&&ranks.ContainsKey(a.Key));
        var actions=(shortCircuitAdmission?candidates:candidates.Where(Admitted)).ToArray();
        var higanbanaWindow = Math.Min(targetLifetime ?? double.PositiveInfinity, model.BossModWindow?.DowntimeIn ?? float.MaxValue);
        var closingSamuraiWindow = samurai90 && model.BossModWindow is { HasMovementPlan: true } &&
            higanbanaWindow is > 0 and <= 10;
        var expiringOgi = samurai90 && model.BossModWindow is { HasMovementPlan: true } &&
            ResourceRemaining(model, "OGI_READY") is > 0 and < 6;
        // During Meikyo, establish both personal buffs and spend the three distinct Sen
        // on Tendo before diverting the opening Meikyo stacks to a one-Sen DoT.
        var buildTendo = samurai100 && meikyo && model.Resource("TENDO") > 0;
        // At 90 a short refresh costs a Sen and can displace the last Midare
        // and its return. Allow the cast, application and seven full DoT ticks.
        var minimumBana = samurai90 && model.BossModWindow is { HasMovementPlan: true } ? 23 : 15;
        var maintainHiganbana = samurai && !buildTendo && model.Resource("FUGETSU") > 0 && higanbanaWindow >= minimumBana;
        var preserveHiganbanaSen = maintainHiganbana &&
            actions.Any(a => a.Key == "HIGANBANA" && Admitted(a) && !model.EffectActive(a, target) &&
                (!samurai90 || model.BossModWindow is not { HasMovementPlan: true } window || window.CastFits(a.CastSeconds)));
        // Another primal clears Ifrit's Favor and Crimson Strike Ready. Finish the melee pair
        // when the caster is already in range and the mechanic does not require travel.
        var finishIfrit = (summoner90 || summoner100) && !moving &&
            (model.Resource("IFRITS_FAVOR") > 0 || model.Resource("CRIMSON_STRIKE_READY") > 0) &&
            model.BossModActor(model.SourceActor) is { } summoner && model.BossModActor(target) is { } boss &&
            metadata(25885) is { } strike && System.Numerics.Vector3.Distance(summoner.Position, boss.Position) <=
                summoner.HitboxRadius + boss.HitboxRadius + strike.EffectiveRange &&
            actions.Any(a => a.Key is ("CRIMSON_CYCLONE" or "CRIMSON_STRIKE") && Admitted(a));
        var gcdRemaining = gcdAware ? GcdRemaining(model) : 0;
        var activeDemiLeft = (summoner90 || summoner100) && model.Resource("ACTIVE_DEMI") > 0
            ? ResourceRemaining(model, "ACTIVE_DEMI") : 0;
        var furtherRuinLeft = summoner100 && model.Resource("FURTHER_RUIN") > 0
            ? ResourceRemaining(model, "FURTHER_RUIN") : 0;
        bool urgentRuinIv = summoner100 && activeDemiLeft <= 0 && furtherRuinLeft > 0 &&
            (furtherRuinLeft <= 15 || model.SecondsToNextCharge("cd_ENERGY_DRAIN") <= 5 ||
             enrageReleaseIn is > 0 and <= 6 || targetLifetime is > 0 and <= 6 ||
             partyBurst is { Left: > 0 } && model.Resource("FIRE_ATTUNEMENT") == 0 &&
                 model.Resource("EARTH_ATTUNEMENT") == 0 && model.Resource("WIND_ATTUNEMENT") == 0 &&
                 model.Resource("CRIMSON_STRIKE_READY") == 0 && model.Resource("IFRITS_FAVOR") == 0);
        // After the last fire spender, an instant Blizzard III in Umbral Ice avoids the opposing-element penalty.
        var spentFire = (blackMage100 || blackMage80) && !cleaveFire && model.Resource("ASTRAL_FIRE") == 3 &&
            model.Resource("MANA") < 800 && model.Resource("ASTRAL_SOUL") < 6;
        var manaFontIn = spentFire ? model.SecondsToNextCharge("cd_MANAFONT") : double.PositiveInfinity;
        // A paid instant can bridge the short gap to Manafont without starting an ice phase.
        var extendFire = spentFire && (targetLifetime == null || targetLifetime > manaFontIn + 2.5) &&
            (manaFontIn == 0 && actions.Any(a => a.Key == "MANAFONT" && Admitted(a)) ||
             actions.FirstOrDefault(a => a.Key == "XENOGLOSSY" && Admitted(a)) is { } instant &&
             manaFontIn <= gcdRemaining + (double)model.Resource("POLYGLOT") * instant.RecastSeconds - DefaultAbilityLock);
        var instantIceEntry = spentFire && !extendFire && manaFontIn > gcdRemaining &&
            (targetLifetime == null || targetLifetime > gcdRemaining + 3) &&
            (enrageReleaseIn == null || enrageReleaseIn > gcdRemaining + 3);
        // The next hardcast starts only after recast. Prepare the instant during the preceding weave.
        bool blackMageTravel = moving;
        if (blackMage100 && stationaryCastWindow is { } available)
        {
            string spell = model.Resource("ASTRAL_SOUL") == 6 ? "FLARE_STAR" : spentFire ? "BLIZZARD_III" :
                model.Resource("ASTRAL_FIRE") > 0 ? "FIRE_IV" : model.Resource("UMBRAL_ICE") > 0 && model.Resource("UMBRAL_HEART") < 3 ? "BLIZZARD_IV" : "FIRE_III";
            blackMageTravel |= all.FirstOrDefault(a => a.Key == spell) is { CastSeconds: > 0 } next &&
                available < gcdRemaining + next.CastSeconds;
        }
        bool SpendBlackMageInstant(string key)
        {
            if (model.Resource("TRIPLECAST") > 0 || model.Resource("SWIFTCAST") > 0) return false;
            if (blackMageTravel || finalBlackMageCast && model.Resource("ASTRAL_FIRE") == 3) return true;
            if (key == "SWIFTCAST" && instantIceEntry && WeaveFits(gcdRemaining, 2 * DefaultAbilityLock) &&
                actions.Any(a => a.Key == "TRANSPOSE" && Admitted(a))) return true;
            // Use a free weave before an ordinary fire cast. Keep one Triplecast charge for movement.
            if (model.Resource("ASTRAL_FIRE") != 3 || spentFire || !WeaveFits(gcdRemaining, DefaultAbilityLock) ||
                targetLifetime <= gcdRemaining + DefaultAbilityLock || !all.Any(a => a.Key == "FIRE_IV" && a.CastSeconds > 0 && a.ManaCost <= model.Resource("MANA"))) return false;
            var triple = model.Snapshot.GetProperty("cooldowns").EnumerateArray().First(cd => cd.GetProperty("key").ValueEquals("cd_TRIPLECAST"));
            var charges = triple.GetProperty("stacks").GetInt32();
            bool atCap = charges == triple.GetProperty("maxStacks").GetInt32() || charges > 0 && triple.GetProperty("nextStack").GetDouble() <= gcdRemaining;
            return key == "TRIPLECAST" ? atCap : charges > 0 && !atCap;
        }
        bool Viable(CombatJobModelAction action)
        {
            if (job == "PLD" && level == 90 && action.Kind == "ability" &&
                CombatPaladinActionPolicy.WaitForCleave90(action.Key, action.RecastSeconds, model.BossModWindow))
                return false;
            if (scholarMovement && moving && action.Key == "RUIN_II" &&
                model.BossModWindow is { HasMovementPlan: true, CastWindowAfterArrival: > 0 } stop &&
                all.Any(a => a.Key == "BROIL_IV" && a.Ready && a.CastSeconds > 0 &&
                    a.CastSeconds <= stop.CastWindowAfterArrival &&
                    a.CastSeconds + .55f < stop.DowntimeIn && metadata(a.ActionId) != null))
                return false;
            // A full blood lily can hit both targets once their filters expire.
            // A short delay must leave time to land the spell before either leaves.
            if (job == "WHM" && level == 90 && action.Key == "AFFLATUS_MISERY" &&
                model.BossModWindow is { SecondTargetIn: > 0 and <= 21 and var opens, DowntimeIn: var until } &&
                until > opens + action.RecastSeconds && model.Resource("LILLIES") < 3) return false;
            // Chain is bound to its victim. Save it for the next enemy only
            // when confirmed damage predicts a kill before the time limit.
            if (job == "SCH" && level == 90 && action.Key == "CHAIN_STRATAGEM" &&
                model.BossModWindow is { TargetWillChange: true, DowntimeIn: < 10 }) return false;
            if (job == "WHM" && level == 90 && action.Key == "ASSIZE" &&
                model.BossModWindow is { HasMovementPlan: true, TargetWillChange: true, DowntimeIn: <= 1.5f })
                return false;
            if (gcdAware && job == "DRG" && (action.ResolvedKey ?? action.Key) is "SPIRAL_BLOW" or "LANCE_BARRAGE" or "DISEMBOWEL" or "VORPAL_THRUST")
            {
                bool refresh = CombatDragonsongP1Offense.RefreshDragoonBranch(model, target, action.RecastSeconds);
                return (action.ResolvedKey ?? action.Key) is "SPIRAL_BLOW" or "DISEMBOWEL" ? refresh : !refresh;
            }
            if ((summoner90 || summoner100) && (action.Key is "SUMMON_SOLAR_BAHAMUT" or "SUMMON_BAHAMUT" or "SUMMON_PHOENIX" || action.ActionId is 7427 or 25831) && !model.HasReadyCarbuncle()) return false;
            if (summoner100 && action.ActionId is 25838 or 25839 or 25840 &&
                (enrageReleaseIn is > 0 and <= 4.2 || targetLifetime is > 0 and <= 3.5) &&
                actions.Any(other => other.Kind != "ability" && other.DamagePotency > 0 && Admitted(other) &&
                    OutputFits(other, model) && !(other.Key == "CRIMSON_CYCLONE" && moving))) return false;
            if (finishIfrit && action.ActionId is 25839 or 25840) return false;
            if ((summoner90 || summoner100) && action.Key == "CRIMSON_CYCLONE" &&
                (moving || !finishIfrit && model.BossModActor(model.SourceActor) != null && model.BossModActor(target) != null)) return false;
            if ((model.JobRotationProfile == Sage100 || synced80 && job == "SGE") && action.Key == "EUKRASIA")
                return model.HostileEffectRemaining(synced80 ? "EUKRASIAN_DOSIS_II" : "EUKRASIAN_DOSIS_III", target) <= 3 && targetLifetime is not (<= 12);
            if (monk100 && action.Key switch
                {
                    "DRAGON_KICK" => model.Resource("OPO_OPOS_FURY") > 0,
                    "TWIN_SNAKES" => model.Resource("RAPTORS_FURY") > 0,
                    "DEMOLISH" => model.Resource("COEURLS_FURY") > 0,
                    _ => false
                }) return false;
            if (synced80 && action.Key == "CHAOS_THRUST" && action.ComboReady) return true;
            if(model.EffectActive(action,target))return false;
            // Swiftcast is a fallback for movement after legal instant damage and Muse buttons.
            if (pctTravel && action.Key == "SWIFTCAST" &&
                (model.Resource("HAMMER_TIME") > 0 || model.Resource("PAINT") > 0 ||
                 actions.Any(other => other.Kind != "ability" && other.CastSeconds == 0 &&
                     other.DamagePotency > 0 && Admitted(other)))) return false;
            if (machinist)
            {
                if ((action.ResolvedKey ?? action.Key) == "QUEEN_OVERDRIVE" && !finishQueen) return false;
                if ((action.ResolvedKey ?? action.Key) == "DETONATOR" && !finalWildfire) return false;
                bool toolReadySoon = model.Resource("EXCAVATOR_READY") > 0 ||
                    model.SecondsToNextCharge("cd_AIR_ANCHOR") <= gcdRemaining + .1 ||
                    model.SecondsToNextCharge("cd_CHAINSAW") <= gcdRemaining + .1;
                if (action.Key == "WILDFIRE" && action.ResolvedKey is null or "WILDFIRE" &&
                    targetLifetime is not (> 0 and <= 15) && model.Resource("OVERHEATED") == 0 &&
                    ((model.Resource("HYPERCHARGED") == 0 && model.Resource("HEAT_GAUGE") < 50) ||
                     toolReadySoon || partyBurst is { Left: <= 0, UntilNext: > 0 and <= 8 })) return false;
                if (action.Key == "HYPERCHARGE")
                {
                    if (targetLifetime is not (> 0 and <= 10) && toolReadySoon) return false;
                    var freeCharge = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").ValueEquals("HYPERCHARGED"));
                    double? expires = freeCharge.GetProperty("value").GetInt32() > 0 && freeCharge.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } left ? left.GetDouble() : null;
                    if (ReserveHypercharge(model.SecondsToNextCharge("cd_WILDFIRE"), model.Resource("HEAT_GAUGE"), expires, targetLifetime)) return false;
                }
                // Reassemble is consumed by the next weaponskill. Check its actual GCD boundary.
                if (action.Key == "REASSEMBLE")
                {
                    var nextGcd = GcdRemaining(model) + GcdReadyEpsilon;
                    if (model.Resource("OVERHEATED") > 0 || model.Resource("REASSEMBLED") > 0 ||
                        model.Resource("EXCAVATOR_READY") == 0 && model.SecondsToNextCharge("cd_DRILL") > nextGcd &&
                        model.SecondsToNextCharge("cd_AIR_ANCHOR") > nextGcd && model.SecondsToNextCharge("cd_CHAINSAW") > nextGcd) return false;
                }
                // Avoid summoning Queen right before an untargetable vanish; still summon before lethal enrage.
                if (action.Key == "AUTOMATON_QUEEN" && enrageReleaseIn == null && targetLifetime is > 0 and < 9) return false;
                // Leave room for the next 20 battery tool. A larger Queen finishes inside the party window.
                if (action.Key == "AUTOMATON_QUEEN" && model.Resource("BATTERY_GAUGE") < 80 &&
                    targetLifetime is not (>= 0 and <= 20) && partyBurst is not { Left: > 0 } &&
                    partyBurst is not { UntilNext: > 0 and < 6 }) return false;
            }
            if (pct100 && action.Key == "RAINBOW_DRIP" && model.Resource("RAINBOW_BRIGHT") == 0) return false;
            if (pctCanvas && action.Key == "SUBTRACTIVE_PALETTE" && model.Resource("MONOCHROME_TONES") > 0) return false;
            if (pctCanvas && action.Key is ("POM_MUSE" or "WINGED_MUSE" or "CLAWED_MUSE" or "FANGED_MUSE") &&
                (model.Resource("PORTRAIT") > 0 || actions.Any(a => a.Key is ("MOG_OF_THE_AGES" or "RETRIBUTION_OF_THE_MADEEN") && Admitted(a)))) return false;
            bool level100TeamBuff = pct100 && action.Key == "STARRY_MUSE" ||
                summoner100 && action.Key == "SEARING_LIGHT" ||
                monk100 && action.Key == "BROTHERHOOD" ||
                model.JobRotationProfile == Astrologian100 && action.Key == "DIVINATION" ||
                dragoon100 && action.Key == "BATTLE_LITANY";
            if (level100TeamBuff && partyBurst is { } raid &&
                CombatRaidBurstPlanner.ReserveForWindow(raid, action.RecastSeconds, targetLifetime)) return false;
            // Activate fresh raid and hammer windows when both originals can take their area hits.
            // Already-earned procs keep their normal expiry and spending priority.
            if ((level100TeamBuff || pct100 && action.Key == "STRIKING_MUSE") && secondTargetIn is > 0 and <= 30) return false;
            if (summoner100 && partyBurst is { Left: <= 0, UntilNext: > 0 and <= 6.5f } nukeBurst &&
                (targetLifetime == null || targetLifetime > nukeBurst.UntilNext + 4) &&
                (model.BossModWindow?.DowntimeIn ?? float.MaxValue) > nukeBurst.UntilNext + 4)
            {
                if (action.Key is ("ENKINDLE_SOLAR_BAHAMUT" or "ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX" or "SUNFLARE" or "DEATHFLARE") &&
                    activeDemiLeft > nukeBurst.UntilNext + 3.5) return false;
                if (action.Key == "SEARING_FLASH" && ResourceRemaining(model, "RUBYS_GLIMMER") > nukeBurst.UntilNext + 3.5) return false;
                if (action.Key == "NECROTIZE" && model.SecondsToNextCharge("cd_ENERGY_DRAIN") > nukeBurst.UntilNext + 3.5) return false;
            }
            if ((summoner90 || summoner100) && action.Kind == "ability" && activeDemiLeft > 0)
            {
                double demiWeaveMargin = activeDemiLeft <= 2.7 &&
                    action.Key is not ("ENKINDLE_SOLAR_BAHAMUT" or "ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX" or "SUNFLARE" or "DEATHFLARE" or "REKINDLE")
                    ? .45 : .15;
                if (!WeaveFits(gcdRemaining, AbilityLock(action) + demiWeaveMargin)) return false;
            }
            if (pctCanvas && (!pct100 && moving && action.CastSeconds > 0 || action.Key is "HAMMER_MOTIF" or "POM_MOTIF" or "WING_MOTIF" or "STARRY_SKY_MOTIF" or "CLAW_MOTIF" or "MAW_MOTIF" &&
                (CanvasPriority(action) < 0 || (model.BossModWindow?.DowntimeIn ?? double.MaxValue) < action.RecastSeconds + 2.5))) return false;
            if (job == "DNC" && action.Key is "EMBOITE" or "ENTRECHAT" or "JETE" or "PIROUETTE" && gcdAware &&
                (synced80 || level == 90 && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase)) &&
                model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0) return false;
            if (action.Key == "DETONATOR" && job == "MCH" && gcdAware && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
                model.Snapshot.GetProperty("level").GetInt32() == 90) return false;
            if (maintainReaperMark && action.Key == "SHADOW_OF_DEATH" && model.HostileEffectRemaining("DEATHS_DESIGN", target) > action.RecastSeconds + .1) return false;
            if (maintainReaperMark)
            {
                if (action.Key == "HARPE" && inMelee) return false;
                if (action.Key == "HARVEST_MOON" && inMelee && !moving && partyBurst is not { Left: > 0 } &&
                    (model.BossModWindow?.RaidBuffsLeft ?? 0) <= 0 && targetLifetime is not (> 0 and <= 5)) return false;
                if (action.Key == "COMMUNIO" && model.Resource("LEMURE_SHROUD") > 1 && targetLifetime is not (> 1.3 and <= 2.8)) return false;
                if (action.Key is ("VOID_REAPING" or "CROSS_REAPING") && model.Resource("LEMURE_SHROUD") == 1 &&
                    actions.Any(a => a.Key == "COMMUNIO" && Admitted(a))) return false;
                if ((model.Resource("SOUL_REAVER") > 0 || model.Resource("EXECUTIONER") > 0) &&
                    action.Key is ("BLOOD_STALK" or "UNVEILED_GIBBET" or "UNVEILED_GALLOWS" or "GRIM_SWATHE" or
                        "GLUTTONY" or "ENSHROUD" or "PLENTIFUL_HARVEST" or "SOUL_SLICE")) return false;
                if (action.Key == "SOUL_SLICE" && (model.Resource("ENSHROUDED") > 0 || model.Resource("SOUL") > 50)) return false;
                if (action.Key == "ENSHROUD" && model.Resource("PERFECTIO_PARATA") > 0) return false;
            }
            if (viper && action.Key == "DEATH_RATTLE" && model.Resource("DEATH_RATTLE_READY") == 0) return false;
            if (viper && action.Key == "LAST_LASH" && model.Resource("LAST_LASH_READY") == 0) return false;
            if (gcdAware && model.BossModWindow is { } castWindow && (scholarMovement || castWindow.Phase == "P7") &&
                model.Snapshot.GetProperty("level").GetInt32() == 90 &&
                !castWindow.CastFits(action.CastSeconds)) return false;
            // Bank one earned chain for raid buffs when there is time to finish it and gauge space to keep attacking.
            if (viper100 && action.Key == "REAWAKEN" && partyBurst is { Left: <= 0, UntilNext: > 0 and <= 22 } burst &&
                targetLifetime > burst.UntilNext + 15 && model.Resource("READY_TO_REAWAKEN") == 0 && model.Resource("SERPENT_OFFERINGS") <= 70)
                return false;
            if (viper100 && action.Key == "REAWAKEN" && secondTargetIn is > 0 and <= 15 && model.Resource("SERPENT_OFFERINGS") <= 80)
            {
                var proc = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").ValueEquals("READY_TO_REAWAKEN"));
                if (proc.GetProperty("value").GetInt32() == 0 || proc.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } left &&
                    left.GetDouble() > secondTargetIn + 3) return false;
            }
            if (viper100 && !coilsFull && action.Key == "UNCOILED_FURY" && inMelee &&
                (secondTargetIn is > 0 and <= 16 || targetLifetime is > 15 && partyBurst is { Left: <= 0, UntilNext: > 0 and < 120 }))
                return false;
            if (viper && !viper100 && gcdAware && !coilsFull && action.Key == "UNCOILED_FURY" && inMelee &&
                targetLifetime is not (> 0 and <= 9)) return false;
            if (coilsFull && action.Key == "SERPENTS_IRE") return false;
            if (viperReach && action.Key == "WRITHING_SNAP" && inMelee) return false;
            if (samurai)
            {
                if (action.Key == "ENPI" && inMelee) return false;
                if (samurai90 && action.Key == "SHOHA" &&
                    model.BossModWindow is { HasMovementPlan: true, SecondTargetIn: > 0 and <= 10 and var secondIn } &&
                    higanbanaWindow > secondIn + 1 && model.Resource("OGI_READY") == 0 &&
                    (model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") < 3 ||
                        gcdRemaining > secondIn + DefaultAbilityLock + WeaveSafety))
                    return false;
                if (samurai100 && action.Key is ("TENKA_GOKEN" or "TENDO_GOKEN"))
                {
                    if (enrageReleaseIn is not { } deadline || model.Resource("MEDITATION") != 2 ||
                        model.SecondsToNextCharge("cd_SHOHA") > action.CastSeconds || !inMelee) return false;
                    bool nextFinisher = meikyo || model.SecondsToNextCharge("cd_MEIKYO_SHISUI") <= action.RecastSeconds ||
                        model.Resource("GETSU") == 0 && model.Resource("GEKKO_READY") > 0 ||
                        model.Resource("KA_SEN") == 0 && model.Resource("KASHA_READY") > 0 ||
                        model.Resource("SETSU") == 0 && model.Resource("SAM_TWO_READY") > 0;
                    // The third Sen and a Midare need at least one more GCD than spending two Sen now.
                    if (deadline >= action.CastSeconds + (nextFinisher ? 1 : 2) * action.RecastSeconds ||
                        deadline <= action.CastSeconds + DefaultAbilityLock + .58) return false;
                }
                if (model.BossModWindow?.CastFits(action.CastSeconds) == false) return false;
                if (meikyo && action.Key is "GYOFU" or "HAKAZE" or "JINPU" or "SHIFU") return false;
                if (action.Key is ("HAKAZE" or "GYOFU") && model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3) return false;
                if (action.Key == "MEIKYO_SHISUI")
                {
                    if (meikyo || samurai100 && model.Resource("TENDO") > 0) return false;
                    // Do not spend Meikyo with all three Sen in the last
                    // short window before an extended targetless interval.
                    if (samurai90 && model.BossModWindow is
                        { HasMovementPlan: true, UntargetableDuration: > 15, DowntimeIn: > 0 and <= 15 } &&
                        model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3)
                        return false;
                    // Finish the earned normal combo before spending a bypass stack on its finisher.
                    if (samurai && model.Resource("FUGETSU") > 0 && model.Resource("FUKA") > 0 && inMelee &&
                        (model.Resource("GEKKO_READY") > 0 && model.Resource("GETSU") == 0 ||
                         model.Resource("KASHA_READY") > 0 && model.Resource("KA_SEN") == 0 ||
                         model.Resource("SAM_TWO_READY") > 0 && (model.Resource("SETSU") == 0 || model.Resource("GETSU") == 0 || model.Resource("KA_SEN") == 0))) return false;
                    return true;
                }
                if (preserveHiganbanaSen && action.Key is "GEKKO" or "KASHA" or "YUKIKAZE") return false;
                if (samurai100 && meikyo && action.Key == "GEKKO" && model.Resource("FUGETSU") == 0) return true;
                if (action.Key is "GEKKO" or "JINPU") return model.Resource("GETSU") == 0;
                if (action.Key is "KASHA" or "SHIFU") return model.Resource("KA_SEN") == 0;
                if (action.Key == "YUKIKAZE") return model.Resource("SETSU") == 0;
                // Both attacks cost 25 Kenki. Keep the last 25 if Senei returns within one normal GCD.
                if ((samurai100 || closingSamuraiWindow) && (action.Key == "HISSATSU_SHINTEN" && model.Resource("KENKI") < 50 ||
                    action.Key == "ZANSHIN" && model.Resource("KENKI") < 75 && ResourceRemaining(model, "ZANSHIN_READY") > 5))
                {
                    var seneiIn = model.SecondsToNextCharge("cd_SENEI_GUREN");
                    if (seneiIn <= 2.5 && seneiIn < (closingSamuraiWindow ? higanbanaWindow - .67 : targetLifetime ?? double.PositiveInfinity) &&
                        !(closingSamuraiWindow && model.BossModWindow?.ProjectedKillMargin < 1 &&
                            model.ActionByKey("HISSATSU_SENEI") is { } senei && held?.Invoke(senei) == true)) return false;
                }
                if (action.Key == "HIGANBANA") return maintainHiganbana;
                if (action.Key == "OGI_NAMIKIRI") return (model.Resource("FUGETSU") > 0 || expiringOgi) &&
                    !(samurai100 && model.Resource("TENDO") > 0 && (meikyo || model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3));
            }
            if (job == "WAR")
            {
                var tempestRow = model.Snapshot.GetProperty("resources").EnumerateArray().FirstOrDefault(r => r.GetProperty("key").ValueEquals("SURGING_TEMPEST"));
                var tempestLeft = tempestRow.ValueKind == JsonValueKind.Object && tempestRow.GetProperty("value").GetDecimal() > 0 &&
                    tempestRow.TryGetProperty("remaining", out var left) && left.ValueKind == JsonValueKind.Number ? left.GetDouble() : 0;
                if (action.Key == "STORMS_EYE") return tempestLeft <= (gcdAware ? 6 * action.RecastSeconds : 0);
                if (gcdAware && action.Key == "INNER_RELEASE") return tempestLeft > 0 && model.Resource("NASCENT_CHAOS") == 0;
                if (gcdAware && action.Key == "INFURIATE") return tempestLeft > 0 && model.Resource("BEAST_GAUGE") <= 50 &&
                    model.Resource("NASCENT_CHAOS") == 0 && model.Resource("INNER_RELEASE") == 0;
                if (gcdAware && action.Key == "UPHEAVAL") return tempestLeft > 0;
            }
            if (blackMage100 || blackMage80)
            {
                var fire = model.Resource("ASTRAL_FIRE");
                var ice = model.Resource("UMBRAL_ICE");
                var mana = model.Resource("MANA");
                var key = action.ResolvedKey ?? action.Key;
                if (key == "LEY_LINES" && partyBurst is { Left: <= 0, UntilNext: > 1 and <= 31 })
                {
                    var cd = model.Snapshot.GetProperty("cooldowns").EnumerateArray().First(c => c.GetProperty("key").ValueEquals("cd_LEY_LINES"));
                    if (ReserveLeyLines(partyBurst, cd.GetProperty("stacks").GetInt32(), cd.GetProperty("maxStacks").GetInt32(),
                        cd.GetProperty("nextStack").GetDouble(), targetLifetime)) return false;
                }
                return key switch
                {
                    "TRANSPOSE" => CanTransposeForFirestarter(model) || instantIceEntry && WeaveFits(gcdRemaining, DefaultAbilityLock) &&
                        (model.Resource("SWIFTCAST") > 0 || model.Resource("TRIPLECAST") > 0),
                    "AMPLIFIER" => model.Resource("POLYGLOT") < 3,
                    "RETRACE" => !moving && model.AwayFromOwnLeyLines,
                    "MANAFONT" => fire > 0 && mana < 800 && model.Resource("ASTRAL_SOUL") < 6,
                    "THUNDER_III" => model.HostileEffectRemaining("THUNDER_III", target) < 3,
                    "BLIZZARD" => ice == 0 && fire == 0 && mana < 800,
                    "HIGH_THUNDER" or "HIGH_THUNDER_II" => (key == "HIGH_THUNDER_II") == cleaveThunder &&
                        Math.Max(model.HostileEffectRemaining("HIGH_THUNDER", target), model.HostileEffectRemaining("HIGH_THUNDER_II", target)) < 3,
                    "FOUL" => cleaveFoul,
                    "XENOGLOSSY" => !cleaveFoul,
                    "FLARE" => cleaveFire && fire == 3 && model.Resource("ASTRAL_SOUL") <= 3 &&
                        (model.Resource("UMBRAL_HEART") > 0 || model.Resource("ASTRAL_SOUL") == 3),
                    "TRIPLECAST" or "SWIFTCAST" => SpendBlackMageInstant(key),
                    "DESPAIR" => fire > 0 && (mana <= 1600 || lastFireGcd) && model.Resource("ASTRAL_SOUL") < 6 &&
                        (lastFireGcd || !actions.Any(a => a.Key == "FIRE_IV" && a.Ready && Admitted(a) &&
                            (mana >= a.ManaCost + 800 || model.Resource("ASTRAL_SOUL") == 5))),
                    "BLIZZARD_IV" => ice > 0 && model.Resource("UMBRAL_HEART") < 3,
                    "FIRE_III" => ice == 0 && (fire < 3 || moving || blackMageTravel) && model.Resource("FIRESTARTER") > 0 ||
                        ice > 0 && model.Resource("UMBRAL_HEART") == 3 && mana >= 9000,
                    "BLIZZARD_III" => fire == 0 && ice < 3 || fire > 0 && mana < 800 && model.Resource("ASTRAL_SOUL") < 6 && !extendFire,
                    _ => true
                };
            }
            if (redMageShared)
            {
                var rdmHorizon = Math.Min(targetLifetime ?? double.PositiveInfinity, model.BossModWindow?.DowntimeIn ?? float.MaxValue);
                return CombatRedMageActionPolicy.ViableSharedAction(model, action, rdmHorizon, moving, caster, enemy, metadata,
                    actions.Any(a => a.Key == "ACCELERATION"));
            }
            if(job=="RDM"&&action.Key is "VERAERO_III" or "VERTHUNDER_III")return model.Resource("DUALCAST")>0||model.Resource("SWIFTCAST")>0||model.Resource("ACCELERATION")>0;
            if(job=="PLD"&&action.Key=="HOLY_SPIRIT")return model.Resource("DIVINE_MIGHT")>0||model.Resource("REQUIESCAT")>0;
            return true;
        }
        // Both ordinary NPCs and encounter AI must finish the active chain before spending coils.
        int ViperPriority(CombatJobModelAction action) => !viper || action.Kind == "ability" ? 0 : action.Key switch
        {
            "FIRST_GENERATION" or "SECOND_GENERATION" or "THIRD_GENERATION" or "FOURTH_GENERATION" when action.Availability.GetProperty("highlight").GetBoolean() => 7,
            "OUROBOROS" => 6,
            "HUNTERS_COIL" or "SWIFTSKINS_COIL" => 5,
            "UNCOILED_FURY" when viper100 && targetLifetime is > 0 and <= 9 => 4,
            "UNCOILED_FURY" when coilsFull => 3,
            "VICEWINDER" when establishViperBuffs => 2,
            "REAWAKEN" when establishViperBuffs => -1,
            "REAWAKEN" => 2,
            "VICEWINDER" => 1,
            _ => 0,
        };
        bool ViperHaste(CombatJobModelAction action) => missingViperHaste && action.Key == "SWIFTSKINS_COIL";
        bool RaidBuffPriority(CombatJobModelAction action) => level == 90 &&
            (model.BossModWindow?.Phase == "P7" || model.BossModWindow is { HasMovementPlan: true } &&
                (job != "BRD" || model.Resource("WANDERERS_MINUET") > 0 ||
                    model.Resource("MAGES_BALLAD") > 0 || model.Resource("ARMYS_PAEON") > 0)) &&
            (action.Key is "BATTLE_VOICE" or "RADIANT_FINALE" or "CHAIN_STRATAGEM" or "BATTLE_LITANY" ||
                job == "BRD" && action.Key == "WANDERERS_MINUET" &&
                model.BossModWindow is { HasMovementPlan: true, DowntimeIn: > 4 } &&
                model.Resource("ARMYS_PAEON") > 0 && model.Resource("WANDERERS_CODA") == 0 &&
                model.Resource("MAGES_CODA") > 0 && model.Resource("ARMYS_CODA") > 0);
        if (!gcdAware)
            return shortCircuitAdmission
                ? actions.OrderByDescending(a=>a.Kind=="ability")
                    .ThenByDescending(RaidBuffPriority).ThenByDescending(ViperPriority).ThenByDescending(ViperHaste).ThenByDescending(a=>a.Availability.GetProperty("highlight").GetBoolean()).ThenBy(a=>ranks[a.Key])
                    .FirstOrDefault(a=>Admitted(a)&&Viable(a))
                : actions.Where(Viable).OrderByDescending(a=>a.Kind=="ability")
                    .ThenByDescending(RaidBuffPriority).ThenByDescending(ViperPriority).ThenByDescending(ViperHaste).ThenByDescending(a=>a.Availability.GetProperty("highlight").GetBoolean()).ThenBy(a=>ranks[a.Key]).FirstOrDefault();

        bool Accepted(CombatJobModelAction action) => (shortCircuitAdmission ? Admitted(action) : true) &&
            OutputFits(action, model) && Viable(action) && !ReserveForBurst(action, model.BossModWindow, gcdRemaining);
        if (samurai && gcdRemaining <= GcdReadyEpsilon && !meikyo &&
            model.Resource("FUGETSU") == 0 && model.Resource("FUKA") == 0 &&
            model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 0 &&
            actions.FirstOrDefault(a => a.Key == "MEIKYO_SHISUI" && Accepted(a)) is { } preparation)
            return preparation;
        // Spend a different legal GCD just before Phoenix when Further Ruin will last into the trance.
        // Ruin IV stays available during movement, and remains selectable if it is the only legal GCD.
        bool saveRuin = false;
        if (summoner90 && model.BossModWindow?.Phase == "P3" && model.Resource("ACTIVE_DEMI") == 0 &&
            model.Resource("NEXT_DEMI_CYCLE") % 2 == 1 && model.Resource("FURTHER_RUIN") > 0)
        {
            var demi = model.Snapshot.GetProperty("cooldowns").EnumerateArray().First(c => c.GetProperty("key").GetString() == "cd_DEMI_SUMMON");
            var buff = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").GetString() == "FURTHER_RUIN");
            var next = demi.GetProperty("stacks").GetInt32() > 0 ? 0 : demi.GetProperty("nextStack").GetDouble();
            saveRuin = next <= 5 && buff.GetProperty("remaining").ValueKind == JsonValueKind.Number &&
                buff.GetProperty("remaining").GetDouble() > next + 5 && (model.BossModWindow.DowntimeIn > next + 5);
        }
        if (samurai100 && enrageReleaseIn is > 0 and <= 2 * DefaultAbilityLock + .58 &&
            actions.FirstOrDefault(a => FinalShoha(a, enrageReleaseIn) && Accepted(a)) is { } lastShoha) return lastShoha;
        // The return after Ogi is instant. A small clip here still leaves time for
        // its 0.49 s application, whereas waiting until after it can lose Senei.
        if (closingSamuraiWindow && gcdRemaining is >= .4 and < DefaultAbilityLock + WeaveSafety &&
            higanbanaWindow > DefaultAbilityLock + .49 + WeaveSafety &&
            higanbanaWindow <= gcdRemaining + DefaultAbilityLock + .67 + .5 &&
            model.Resource("KAESHI_OGI_READY") > 0 && model.Resource("KENKI") >= 25 &&
            actions.FirstOrDefault(a => a.Key == "HISSATSU_SENEI" && Accepted(a)) is { } lastSenei)
            return lastSenei;
        var readyGcds = actions.Where(a => a.Kind != "ability" && Accepted(a));
        // A ready offensive GCD is the hard cadence boundary.  The old ability-first order
        // consumed every available oGCD before returning the ready GCD, which is legal in a
        // dummy but produces the large opener and burst drift seen in the DSR party traces.
        if (gcdRemaining <= GcdReadyEpsilon)
        {
            // Highlighted generators and their follow-ups can otherwise delay the first
            // mark until the entire opener has landed. Never break an earned sequence.
            if (maintainReaperMark && level == 90 && model.Resource("SOUL_REAVER") == 0 &&
                model.Resource("ENSHROUDED") == 0 && targetLifetime is not (< 9) &&
                model.BossModWindow is not { DowntimeIn: < 9 } &&
                actions.FirstOrDefault(a => a.Key == "SHADOW_OF_DEATH" && Accepted(a)) is { } mark)
                return mark;
            // A primal filtered by the end-of-phase or movement rules cannot fill a
            // burst hold. Decide only after every candidate passed the same admission.
            if (summoner100 && activeDemiLeft <= 0 &&
                partyBurst is { Left: <= 0, UntilNext: > 0 and <= 7.5f } demiBurst &&
                (targetLifetime == null || targetLifetime > demiBurst.UntilNext + 20) &&
                (model.BossModWindow?.DowntimeIn ?? float.MaxValue) > demiBurst.UntilNext + 20)
            {
                var accepted = readyGcds.ToArray();
                readyGcds = HoldSummonerDemi(accepted);
            }
            var bankXeno = false;
            if (blackMage100 && !extendFire && !cleaveFoul && actions.FirstOrDefault(a => a.Key == "XENOGLOSSY") is { } xeno)
            {
                var burstIn = CombatRaidBurstPlanner.TimeUntilBurstEffect(partyBurst, model.HasActiveBurstEffect(target), xeno.RecastSeconds);
                var windowIn = Math.Min(burstIn, secondTargetIn ?? double.PositiveInfinity);
                var targetClosesIn = Math.Min(targetLifetime ?? double.PositiveInfinity, enrageReleaseIn ?? double.PositiveInfinity);
                if (windowIn > 0 && double.IsFinite(windowIn))
                    bankXeno = BankPolyglot(model, windowIn, targetClosesIn, xeno.RecastSeconds);
            }
            // High Thunder lands after .757s. With less than two tick intervals left it can add at most two ticks.
            // Keep it as an instant fallback if a fully powered Fire IV cannot actually land.
            bool shortThunder = blackMage100 && enrageReleaseIn is > 0 and < 6.757 && model.Resource("ASTRAL_FIRE") == 3 &&
                readyGcds.Any(a => a.Key == "FIRE_IV" && a.CastSeconds + 1.159 <= enrageReleaseIn);
            var gcd = readyGcds
                .OrderByDescending(a => (summoner90 || summoner100) && a.Key is ("SUMMON_SOLAR_BAHAMUT" or "SUMMON_BAHAMUT" or "SUMMON_PHOENIX"))
                .ThenByDescending(a => urgentRuinIv && a.Key == "RUIN_IV")
                .ThenBy(a => summoner90 || summoner100 ? ranks[a.Key] : 0)
                .ThenByDescending(a => redMageShared ? CombatRedMageActionPolicy.SharedGcdPriority(model, a.ResolvedKey ?? a.Key) : 0)
                // Preserve Firestarter for the next ice exit when another legal GCD fits this move.
                .ThenBy(a => blackMage100 && a.Key == "FIRE_III" && model.Resource("ASTRAL_FIRE") == 3)
                .ThenByDescending(a => blackMage100 && (cleaveFire || cleaveFoul || cleaveThunder) ? a.Key switch
                {
                    "FLARE_STAR" => 5, "HIGH_THUNDER_II" => 4, "FOUL" => 3, "FLARE" => 2, _ => 0
                } : 0)
                .ThenByDescending(a => blackMage100 && a.Key == "BLIZZARD_III" && a.CastSeconds == 0 && model.Resource("UMBRAL_ICE") is 1 or 2)
                .ThenByDescending(a => blackMage100 && a.Key == "FIRE_III" && model.Resource("ASTRAL_FIRE") is > 0 and < 3 && model.Resource("FIRESTARTER") > 0)
                .ThenBy(a => saveRuin && a.Key == "RUIN_IV")
                .ThenBy(a => bankXeno && a.Key == "XENOGLOSSY")
                .ThenByDescending(a => finalBlackMageCast && lastFireGcd && a.Key == "XENOGLOSSY")
                .ThenByDescending(a => lastFireGcd && a.Key == "DESPAIR")
                .ThenBy(a => shortThunder && a.Key == "HIGH_THUNDER")
                .ThenByDescending(a => garudaFavor && a.Key == "SLIPSTREAM" && a.CastSeconds == 0)
                .ThenByDescending(a => machinist ? a.Key switch
                {
                    "BLAZING_SHOT" when model.Resource("OVERHEATED") > 0 => 6,
                    "DRILL" when model.Snapshot.GetProperty("cooldowns").EnumerateArray()
                        .FirstOrDefault(cd => cd.GetProperty("key").ValueEquals("cd_DRILL")) is { ValueKind: JsonValueKind.Object } drillCd &&
                        drillCd.GetProperty("stacks").GetInt32() >= drillCd.GetProperty("maxStacks").GetInt32() => 5,
                    "AIR_ANCHOR" => 4,
                    "CHAIN_SAW" or "EXCAVATOR" => 3,
                    "FULL_METAL_FIELD" => 2,
                    "DRILL" => 1,
                    _ => 0
                } : 0)
                .ThenByDescending(CanvasPriority)
                .ThenByDescending(a => samurai100 && enrageReleaseIn > 0 &&
                    a.Key is ("TENKA_GOKEN" or "TENDO_GOKEN" or "KAESHI_GOKEN" or "TENDO_KAESHI_GOKEN"))
                .ThenByDescending(a => samurai && a.Key is ("KAESHI_NAMIKIRI" or "TENDO_KAESHI_SETSUGEKKA" or "KAESHI_SETSUGEKKA"))
                .ThenByDescending(a => (closingSamuraiWindow || expiringOgi) && a.Key == "OGI_NAMIKIRI")
                .ThenByDescending(a => samurai && a.Key == "HIGANBANA")
                .ThenByDescending(ViperPriority).ThenByDescending(ViperHaste)
                .ThenByDescending(a => monk90 || monk100 ? MonkBlitzPriority(a.Key, monkForm) : 0)
                .ThenByDescending(a => samurai100 && meikyo && model.Resource("FUGETSU") == 0 && a.Key == "GEKKO")
                .ThenByDescending(a => samurai && meikyo && model.Resource("FUGETSU") > 0 && model.Resource("FUKA") == 0 && a.Key == "KASHA")
                .ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                .ThenBy(a => ranks[a.Key])
                .FirstOrDefault();
            // With a carried Firestarter, use the hardcast first. The instant ice Paradox then
            // leaves a legal weave for Transpose before Fire III, after the hearts and MP arrive.
            if (blackMage100 && gcd?.Key == "PARADOX" && model.Resource("UMBRAL_ICE") == 3 &&
                model.Resource("FIRESTARTER") > 0 && readyGcds.FirstOrDefault(a => a.Key == "BLIZZARD_IV") is { } ice)
                return ice;
            if (gcd != null) return gcd;
            // Only fill a lost GCD when movement blocks an otherwise legal Midare. Keep all normal GCDs first.
            if (samurai90 && inMelee && actionQueryProfile == CombatJobModelBridge.PriorityQuery90 &&
                model.BossModWindow is { } samWindow && (samWindow.HasMovementPlan || CombatJobModelBridge.SelectedDsrPhase(samWindow.Phase)) &&
                model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3 &&
                actions.Any(a => a.Key == "MIDARE_SETSUGEKKA" && !samWindow.CastFits(a.CastSeconds) &&
                    Admitted(a) && OutputFits(a, model)))
            {
                // Enpi preserves Meikyo stacks and an earned finisher. Never overwrite a Sen.
                var preserveCombo = meikyo || model.Resource("GEKKO_READY") > 0 || model.Resource("KASHA_READY") > 0;
                var secondStep = model.Resource("SAM_TWO_READY") > 0;
                // Wait out the last fraction of a step if Midare can actually
                // finish at the stop. Enpi would delay it by a whole recast.
                if (preserveCombo && moving && samWindow.HasMovementPlan && samWindow.CastWindowAfterArrival > 0 &&
                    model.Resource("ENHANCED_ENPI") == 0 &&
                    actions.Any(a => a.Key == "MIDARE_SETSUGEKKA" && Admitted(a) &&
                        a.CastSeconds <= samWindow.CastWindowAfterArrival))
                    return null;
                var senFiller = actions.Where(a => a.CastSeconds == 0 && (a.Key == "ENPI" ||
                        !preserveCombo && (secondStep ? a.Key is "JINPU" or "SHIFU" : a.Key == "HAKAZE")))
                    .Where(a => Admitted(a) && OutputFits(a, model))
                    .OrderBy(a => a.Key == "ENPI" && model.Resource("ENHANCED_ENPI") == 0)
                    .ThenBy(a => ranks[a.Key]).FirstOrDefault();
                if (senFiller != null) return senFiller;
            }
            if (samurai100 && model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3)
            {
                // A full gauge can survive an instant combo until the next safe Iaijutsu.
                var filler = actions.Where(a => a.Key is "GYOFU" or "JINPU" or "SHIFU" or "GEKKO" or "KASHA" or "YUKIKAZE" or "ENPI")
                    .Where(a => Admitted(a) && OutputFits(a, model))
                    .OrderBy(a => a.Key == "ENPI" && model.Resource("ENHANCED_ENPI") == 0)
                    .ThenBy(a => a.Key == "GYOFU")
                    .ThenBy(a => ranks[a.Key]).FirstOrDefault();
                if (filler != null) return filler;
            }
        }

        // During a GCD, only spend an instant ability when its animation lock plus a small
        // scheduling margin fits before the next GCD.  Returning null once that budget is
        // exhausted lets the scheduler ask again at the GCD boundary instead of chaining a
        // last ability into the next weapon/spell action.
        // Empyreal Arrow starts its next 15-second recovery and supplies song resources.
        // Start its recovery in each selected phase before optional personal opener buffs.
        // Spend capped Pitch first so the guaranteed repertoire is not overwritten.
        int BardRecoveryPriority(CombatJobModelAction action) => job == "BRD" &&
            (bardRecoveryWeave ||
             CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) && model.Snapshot.GetProperty("level").GetInt32() == 90) &&
            (model.Resource("WANDERERS_MINUET") > 0 || model.Resource("MAGES_BALLAD") > 0 || model.Resource("ARMYS_PAEON") > 0)
            ? bardRecoveryWeave && action.Key == "WANDERERS_MINUET" && action.ResolvedKey is null or "WANDERERS_MINUET" &&
                model.Resource("ARMYS_PAEON") > 0 ? 3
                : action.Key == "PITCH_PERFECT" && model.Resource("PITCH_PERFECT") >= 3 ? 2
                : action.Key == "EMYPREAL_ARROW" ? 1 : 0
            : 0;
        if (WeaveFits(gcdRemaining, DefaultAbilityLock))
        {
            // Two confirmed Enpi during a long rotation can leave the next combo finisher
            // blocked by a full Sen gauge. Keep Sen when an actual cast window is near.
            if (samurai90 && inMelee && !meikyo && actionQueryProfile == CombatJobModelBridge.PriorityQuery90 &&
                model.BossModWindow is { HasMovementPlan: true, DowntimeIn: > 8 } travel &&
                model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3 &&
                model.Resource("KENKI") <= 70 && model.Resource("ENHANCED_ENPI") == 0 &&
                model.RepeatedRecently("ENPI", 4.8) &&
                all.Any(a => a.Key == "MIDARE_SETSUGEKKA" && !travel.CastFits(a.CastSeconds) &&
                    travel.CastWindowAfterArrival < a.CastSeconds) &&
                model.Actions(7495).FirstOrDefault(a => a.Key == "HAGAKURE" && a.Ready && a.ComboReady &&
                    a.Kind == "ability" && WeaveFits(gcdRemaining, AbilityLock(a)) && Admitted(a)) is { } hagakure)
                return hagakure;
            var ability = actions.Where(a => a.Kind == "ability" && WeaveFits(gcdRemaining, AbilityLock(a)) && Accepted(a))
                .OrderByDescending(RaidBuffPriority)
                .ThenByDescending(a => blackMage100 && blackMageTravel && a.Key is ("TRIPLECAST" or "SWIFTCAST"))
                .ThenByDescending(a => blackMage100 && a.Key == "TRANSPOSE")
                .ThenByDescending(a => closingSamuraiWindow ? a.Key switch
                {
                    "IKISHOTEN" when model.Resource("KENKI") <= 50 && higanbanaWindow > gcdRemaining + 2 => 3,
                    "HISSATSU_SENEI" => 2,
                    "IKISHOTEN" when model.Resource("KENKI") < 25 => 1,
                    _ => 0
                } : 0)
                .ThenByDescending(a => samurai100 ? a.Key == "HISSATSU_SENEI" ? 2 : a.Key == "ZANSHIN" ? 1 : 0 : 0)
                .ThenByDescending(a => finalWildfire && (a.ResolvedKey ?? a.Key) == "DETONATOR")
                .ThenByDescending(a => machinist && a.Key == "WILDFIRE" && a.ResolvedKey is null or "WILDFIRE" && (targetLifetime is > 0 and < 15 || model.Resource("HYPERCHARGED") > 0 || model.Resource("HEAT_GAUGE") >= 50))
                .ThenByDescending(a => finishQueen && (a.ResolvedKey ?? a.Key) == "QUEEN_OVERDRIVE")
                .ThenByDescending(a => machinist && a.Key == "BARREL_STABILIZER" && model.Resource("HYPERCHARGED") == 0)
                .ThenByDescending(BardRecoveryPriority)
                .ThenByDescending(a => garudaFavor && a.Key == "SWIFTCAST")
                .ThenByDescending(a => (summoner90 || summoner100) && a.Key is ("ENKINDLE_SOLAR_BAHAMUT" or "ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX"))
                .ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                .ThenBy(a => ranks[a.Key])
                .FirstOrDefault();
            if (ability != null) return ability;
        }

        // If a source has no ready GCD (for example a resource preparation state) retain the
        // original priority fallback.  Normal combat never reaches this path with a ready GCD.
        return gcdRemaining <= GcdReadyEpsilon
            ? actions.OrderByDescending(a => a.Kind == "ability")
                .ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                .ThenBy(a => ranks[a.Key]).FirstOrDefault(Accepted)
            : null;
    }

    internal static IEnumerable<CombatJobModelAction> HoldSummonerDemi(CombatJobModelAction[] accepted)
    {
        static bool Demi(CombatJobModelAction a) => a.Key is "SUMMON_SOLAR_BAHAMUT" or "SUMMON_BAHAMUT" or "SUMMON_PHOENIX";
        return accepted.Any(a => !Demi(a) && a.Key is not ("RUIN_III" or "RUIN_IV"))
            ? accepted.Where(a => !Demi(a)) : accepted;
    }

    internal static double GcdRemaining(CombatJobModelBridge model)
    {
        var row = model.Snapshot.GetProperty("cooldowns").EnumerateArray()
            .FirstOrDefault(c => c.GetProperty("key").GetString() == "cd_GCD");
        return row.ValueKind == System.Text.Json.JsonValueKind.Undefined || row.GetProperty("stacks").GetInt32() > 0
            ? 0 : Math.Max(0, row.GetProperty("nextStack").GetDouble());
    }

    internal static double ResourceRemaining(CombatJobModelBridge model, string key)
    {
        var row = model.Snapshot.GetProperty("resources").EnumerateArray().FirstOrDefault(r => r.GetProperty("key").ValueEquals(key));
        return row.ValueKind == JsonValueKind.Object && row.GetProperty("value").GetDecimal() > 0 &&
            row.TryGetProperty("remaining", out var left) && left.ValueKind == JsonValueKind.Number ? left.GetDouble() : 0;
    }

    internal static bool GcdRecoveredSinceUpdate(CombatJobModelBridge model, double elapsed)
    {
        if (elapsed <= 0) return false;
        var remaining = GcdRemaining(model);
        return remaining > 0 && elapsed + 1e-4 >= remaining;
    }

    // Cast tax and animation lock are engine events, separate from the GCD.
    // A due event permits a clock advance only. The refreshed model still admits the action.
    internal static bool InputRecoveryDue(CombatJobModelBridge model, double elapsed) =>
        elapsed is > 0 and <= 30 && !model.Faulted &&
        (!model.SourceCanAct && model.EventDue(elapsed) || GcdRecoveredSinceUpdate(model, elapsed));

    // Shoha applies after 0.58 s. Waiting through two animation locks can lose the hit entirely.
    internal static bool FinalShoha(CombatJobModelAction action, double? targetClosesIn) =>
        action.Key == "SHOHA" && targetClosesIn is > .58 and <= 2 * DefaultAbilityLock + .58;

    internal static bool WeaveFits(double remaining, double animationLock) =>
        double.IsFinite(remaining) && double.IsFinite(animationLock) && animationLock > 0 &&
        remaining >= animationLock + WeaveSafety;

    private static double AbilityLock(CombatJobModelAction action)
        => action.CastSeconds > 0 ? action.CastSeconds : DefaultAbilityLock;

    private static bool OutputFits(CombatJobModelAction action, CombatJobModelBridge model)
    {
        var downtime = model.BossModWindow?.DowntimeIn ?? double.MaxValue;
        if (!double.IsFinite(downtime) || downtime == float.MaxValue) return true;
        if (downtime <= 0) return false;
        var required = action.Kind == "ability" ? AbilityLock(action) : Math.Max(.1, action.CastSeconds);
        return required <= downtime + WeaveSafety;
    }

    internal static bool ReserveForBurst(CombatJobModelAction action, CombatBossModWindow? window, double gcdRemaining)
    {
        if (action.Kind != "ability" || action.DamagePotency < 300 ||
            action.Key is not ("ASSIZE" or "UPHEAVAL" or "EXPIACION")) return false;
        if (window is null || window.RaidBuffsLeft > 0 || !double.IsFinite(window.RaidBuffsIn) ||
            window.RaidBuffsIn == float.MaxValue) return false;

        // Waiting is admitted only when the finite output horizon preserves the number of uses.
        var untilOpen = window.RaidBuffsIn;
        if (untilOpen <= 0 || action.RecastSeconds <= 0) return false;
        if (untilOpen > gcdRemaining + WeaveSafety) return false;
        var downtime = window.DowntimeIn;
        if (double.IsFinite(downtime) && downtime != float.MaxValue && downtime > 0 && downtime < untilOpen)
            return false;
        if (!float.IsFinite(downtime) || downtime == float.MaxValue) return false;
        var latest = downtime - AbilityLock(action);
        if (latest < untilOpen) return false;
        var usesNow = 1 + Math.Floor(latest / action.RecastSeconds);
        var usesHeld = 1 + Math.Floor((latest - untilOpen) / action.RecastSeconds);
        return usesHeld == usesNow;
    }

}
