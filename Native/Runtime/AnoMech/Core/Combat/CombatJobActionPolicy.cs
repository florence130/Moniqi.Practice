#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.Combat;

public static partial class CombatJobActionPolicy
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
        // The Lv.80 order includes every cast the movement and mana checks inspect,
        // including Fire IV. The separate Lv.90 black mage policy still needs off-list rows.
        return Select(job, model, target, metadata, held, shortCircuitAdmission: true,
            actionQueryProfile: CombatJobModelBridge.PriorityQuery80, gcdAware: true,
            moving: moving, targetLifetime: model.BossModWindow?.DowntimeIn);
    }

    public static CombatJobModelAction? Select(string job, CombatJobModelBridge model, CombatActorToken target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool>? held = null,
        bool shortCircuitAdmission = false, string? actionQueryProfile = null, bool gcdAware = false, bool moving = false,
        IReadOnlyList<string>? priorityOverride = null, bool bardRecoveryWeave = false, double? targetLifetime = null,
        double? secondTargetIn = null, (float Left, float UntilNext)? partyBurst = null, double? enrageReleaseIn = null,
        Func<uint, bool>? hitsTwoOriginals = null, double? stationaryCastWindow = null)
    {
        var query = new RotationQuery(job, shortCircuitAdmission, actionQueryProfile, gcdAware, moving, bardRecoveryWeave,
            targetLifetime, secondTargetIn, partyBurst, enrageReleaseIn, stationaryCastWindow);
        return new ActionSelection(query, model, target, metadata, held, priorityOverride, hitsTwoOriginals).Choose();
    }

    internal static IEnumerable<CombatJobModelAction> HoldSummonerDemi(CombatJobModelAction[] accepted)
    {
        static bool Demi(CombatJobModelAction a) => a.Key is "SUMMON_SOLAR_BAHAMUT" or "SUMMON_BAHAMUT" or "SUMMON_PHOENIX";
        return accepted.Any(a => !Demi(a) && a.Key is not ("RUIN_III" or "RUIN_IV"))
            ? accepted.Where(a => !Demi(a)) : accepted;
    }

    internal static double GcdRemaining(CombatJobModelBridge model) => Math.Max(0, model.Cooldowns.Find("cd_GCD")?.ReadyIn ?? 0);

    internal static double ResourceRemaining(CombatJobModelBridge model, string key, double untimed = 0)
    {
        foreach (var row in model.Snapshot.GetProperty("resources").EnumerateArray())
        {
            if (!row.GetProperty("key").ValueEquals(key)) continue;
            if (row.GetProperty("value").GetDecimal() <= 0) return 0;
            return row.TryGetProperty("remaining", out var left) && left.ValueKind == JsonValueKind.Number
                ? left.GetDouble() : untimed;
        }
        return 0;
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
