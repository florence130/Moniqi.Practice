#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.Combat;

public static class CombatJobActionPolicy
{
    private const double GcdReadyEpsilon = .05;
    private const double WeaveSafety = .05;
    private const double DefaultAbilityLock = .7;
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
        ["NIN"]="MUG DOKUMORI BUNSHIN KASSATSU ASSASSINATE DREAM_WITHIN_A_DREAM BHAVACAKRA HELLFROG_MEDIUM FUMA_SHURIKEN RAITON SUITON HYOSHO_RANRYU PHANTOM_KAMAITACHI FORKED_RAIJU FLEETING_RAIJU ARMOR_CRUSH AEOLIAN_EDGE GUST_SLASH SPINNING_EDGE".Split(' '),
        ["SAM"]="MEIKYO_SHISUI IKISHOTEN HISSATSU_SENEI HISSATSU_SHINTEN OGI_NAMIKIRI KAESHI_NAMIKIRI MIDARE_SETSUGEKKA KAESHI_SETSUGEKKA HIGANBANA GEKKO KASHA YUKIKAZE JINPU SHIFU HAKAZE".Split(' '),
        ["RPR"]="ARCANE_CIRCLE GLUTTONY ENSHROUD LEMURES_SLICE COMMUNIO VOID_REAPING CROSS_REAPING GIBBET GALLOWS BLOOD_STALK SOUL_SLICE PLENTIFUL_HARVEST SHADOW_OF_DEATH INFERNAL_SLICE WAXING_SLICE SLICE".Split(' '),
        ["VPR"]="SERPENTS_IRE REAWAKEN UNCOILED_FURY VICEWINDER HUNTERS_COIL SWIFTSKINS_COIL DEATH_RATTLE LAST_LASH FLANKSTING_STRIKE FLANKSBANE_FANG HINDSTING_STRIKE HINDSBANE_FANG HUNTERS_STING SWIFTSKINS_STING REAVING_FANGS STEEL_FANGS".Split(' '),
        ["BRD"]="WANDERERS_MINUET MAGES_BALLAD ARMYS_PAEON RAGING_STRIKES BATTLE_VOICE RADIANT_FINALE BARRAGE EMYPREAL_ARROW SIDEWINDER PITCH_PERFECT BLOODLETTER BLAST_ARROW APEX_ARROW REFULGENT_ARROW CAUSTIC_BITE STORMBITE BURST_SHOT".Split(' '),
        ["MCH"]="REASSEMBLE BARREL_STABILIZER HYPERCHARGE WILDFIRE AUTOMATON_QUEEN GAUSS_ROUND RICOCHET DRILL AIR_ANCHOR CHAIN_SAW BLAZING_SHOT HEATED_CLEAN_SHOT HEATED_SLUG_SHOT HEATED_SPLIT_SHOT".Split(' '),
        ["DNC"]="TECHNICAL_STEP STANDARD_STEP EMBOITE ENTRECHAT JETE PIROUETTE QUADRUPLE_TECHNICAL_FINISH DOUBLE_STANDARD_FINISH DEVILMENT FLOURISH FAN_DANCE_IV FAN_DANCE_III FAN_DANCE STARFALL_DANCE SABER_DANCE REVERSE_CASCADE FOUNTAINFALL FOUNTAIN CASCADE".Split(' '),
        ["BLM"]="LEY_LINES TRIPLECAST AMPLIFIER XENOGLOSSY PARADOX THUNDER_III DESPAIR FIRE_IV FIRE FIRE_III BLIZZARD_IV BLIZZARD_III BLIZZARD".Split(' '),
        ["SMN"]="SEARING_LIGHT ENERGY_DRAIN FESTER ENKINDLE_BAHAMUT ENKINDLE_PHOENIX DEATHFLARE REKINDLE ASTRAL_IMPULSE FOUNTAIN_OF_FIRE RUBY_RITE TOPAZ_RITE EMERALD_RITE SUMMON_BAHAMUT SUMMON_PHOENIX SUMMON_IFRIT SUMMON_TITAN SUMMON_GARUDA CRIMSON_CYCLONE CRIMSON_STRIKE MOUNTAIN_BUSTER SLIPSTREAM RUIN_IV RUIN_III".Split(' '),
        ["RDM"]="EMBOLDEN MANAFICATION FLECHE CONTRE_SIXTE ENGAGEMENT CORPS_A_CORPS VERHOLY VERFLARE SCORCH RESOLUTION ENCHANTED_REDOUBLEMENT ENCHANTED_ZWERCHHAU ENCHANTED_RIPOSTE VERSTONE VERFIRE VERAERO_III VERTHUNDER_III JOLT_II".Split(' '),
        ["PCT"]="STARRY_MUSE STRIKING_MUSE POM_MUSE WINGED_MUSE MOG_OF_THE_AGES HAMMER_STAMP HAMMER_BRUSH POLISHING_HAMMER SUBTRACTIVE_PALETTE COMET_IN_BLACK HOLY_IN_WHITE BLIZZARD_IN_CYAN STONE_IN_YELLOW THUNDER_IN_MAGENTA WATER_IN_BLUE AERO_IN_GREEN FIRE_IN_RED".Split(' '),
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
        "ELIXIR_FIELD" or "RISING_PHOENIX" or "PHANTOM_RUSH" or "CELESTIAL_REVOLUTION" => 2,
        "DRAGON_KICK" or "BOOTSHINE" when desiredForm == 1 => 1,
        "TWIN_SNAKES" or "TRUE_STRIKE" when desiredForm == 2 => 1,
        "DEMOLISH" or "SNAP_PUNCH" when desiredForm == 3 => 1,
        _ => 0,
    };

    internal static int NextMonkBlitzForm(bool lunar, bool solar, int first, int second)
    {
        if (!lunar || solar || first != 1 && second != 1) return 1;
        return first != 2 && second != 2 ? 2 : 3;
    }

    // `held`: actions the caller's duty plan keeps for later (Dragonsong's burst windows).
    public static CombatJobModelAction? Select(string job,CombatJobModelBridge model,CombatActorToken target,Func<uint,CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction,bool>? held=null,bool shortCircuitAdmission=false,string? actionQueryProfile=null,bool gcdAware=false, bool moving=false)
    {
        var order=Priority(job).ToArray();
        var summoner90 = gcdAware && job == "SMN" && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        var garudaFavor = summoner90 && model.Resource("GARUDAS_FAVOR") > 0;
        if (garudaFavor && model.Resource("SWIFTCAST") == 0)
            order = [..order, "SWIFTCAST"];
        var pctCanvas = gcdAware && job == "PCT" && model.BossModWindow?.Phase is ("P3" or "P6" or "P7") &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        if (pctCanvas) order = [..order, "HAMMER_MOTIF", "POM_MOTIF", "WING_MOTIF", "STARRY_SKY_MOTIF"];
        var pctTravel = pctCanvas && model.BossModWindow!.Phase == "P6";
        if (pctTravel && moving && model.Resource("SWIFTCAST") == 0) order = [..order, "SWIFTCAST"];
        int CanvasPriority(CombatJobModelAction action)
        {
            if (!pctCanvas) return 0;
            // Keep one white paint for a moving GCD if an ordinary spell can hit now.
            if (pctTravel && !moving && action.Key == "HOLY_IN_WHITE" && model.Resource("PAINT") == 1) return -1;
            // A Swiftcast finisher supplies the next moving GCD when the palette is empty.
            if (pctTravel && moving && model.Resource("PAINT") == 0 && model.Resource("SWIFTCAST") > 0 &&
                action.Key is "WATER_IN_BLUE" or "THUNDER_IN_MAGENTA") return 4;
            if (action.Key is "HAMMER_STAMP" or "HAMMER_BRUSH" or "POLISHING_HAMMER") return 3;
            var muse = action.Key switch
            {
                "HAMMER_MOTIF" => "cd_STEEL_MUSE",
                "POM_MOTIF" or "WING_MOTIF" => "cd_LIVING_MUSE",
                "STARRY_SKY_MOTIF" => "cd_SCENIC_MUSE",
                _ => null,
            };
            if (muse == null) return 0;
            var charge = model.Snapshot.GetProperty("cooldowns").EnumerateArray().FirstOrDefault(c => c.GetProperty("key").GetString() == muse);
            return charge.ValueKind == JsonValueKind.Object && (charge.GetProperty("stacks").GetInt32() > 0 ||
                charge.GetProperty("nextStack").GetDouble() <= action.RecastSeconds) ? 2 : -1;
        }
        var monk90 = gcdAware && job == "MNK" && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        var monkForm = monk90 && model.Resource("PERFECT_BALANCE") > 0
            ? NextMonkBlitzForm(model.Resource("LUNAR_NADI") > 0, model.Resource("SOLAR_NADI") > 0,
                (int)model.Resource("BEAST_CHAKRA_1"), (int)model.Resource("BEAST_CHAKRA_2")) : 0;
        var reaper90 = gcdAware && job == "RPR" && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        var viper90 = gcdAware && job == "VPR" && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        if (gcdAware && job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN" or "RDM" or "PCT") &&
            model.BossModWindow?.Phase is ("P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7") &&
            model.Snapshot.GetProperty("level").GetInt32() == 90 && model.Resource("MANA") < 6000)
            order = [..order, "LUCID_DREAMING"];
        if (viper90) order = ["TWINFANG_BITE", "TWINBLOOD_BITE", ..order];
        if (monk90) order = [..order, "RIDDLE_OF_WIND"];
        var scholarMovement = gcdAware && job == "SCH" && CombatDragonsong90ActionPolicy.ScholarMovementPhase(model.BossModWindow?.Phase) &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        if (scholarMovement)
            order = [..order, "RUIN_II"];
        var samurai90 = gcdAware && job == "SAM" && model.BossModWindow?.Phase is "P1" or "P1.5" or "P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7" &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        var meikyo = samurai90 && model.Resource("MEIKYO_SHISUI") > 0;
        if (samurai90) order = ["SHOHA", ..order];
        var redMageDive = gcdAware && job == "RDM" && model.BossModWindow?.Phase == "P3" &&
            model.Snapshot.GetProperty("level").GetInt32() == 90;
        var checkReach = samurai90 || redMageDive;
        var caster = checkReach ? model.BossModActor(model.SourceActor) : null;
        var enemy = checkReach ? model.BossModActor(target) : null;
        var samuraiMeleeRange = samurai90 ? metadata(7477)?.EffectiveRange ?? 3 : 3;
        var samuraiInMelee = samurai90 && caster != null && enemy != null &&
            System.Numerics.Vector3.Distance(caster.Position, enemy.Position) <=
                samuraiMeleeRange + caster.HitboxRadius + enemy.HitboxRadius;
        if (samurai90) order = [..order, "ENPI"];
        // During a dive route, prepare a real instant cast when movement prevents the next hardcast.
        if (redMageDive && moving && model.Resource("DUALCAST") == 0 && model.Resource("SWIFTCAST") == 0 &&
            model.Resource("ACCELERATION") == 0) order = ["ACCELERATION", ..order];
        var all=actionQueryProfile==null?model.Actions():model.ActionsForPriority(actionQueryProfile,order);
        var ranks=order.Select((key,index)=>(key,index)).ToDictionary(entry=>entry.key,entry=>entry.index);
        if (gcdAware && job == "RDM" && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
            model.Snapshot.GetProperty("level").GetInt32() == 90 && model.Resource("WHITE_MANA") > model.Resource("BLACK_MANA"))
        {
            (ranks["VERTHUNDER_III"], ranks["VERAERO_III"]) = (ranks["VERAERO_III"], ranks["VERTHUNDER_III"]);
            (ranks["VERFLARE"], ranks["VERHOLY"]) = (ranks["VERHOLY"], ranks["VERFLARE"]);
        }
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
                allowed = CombatDragonsongP1Offense.CanSubmit(action, metadata(action.ActionId),
                    caster.Position, caster.HitboxRadius, enemy.Position, enemy.HitboxRadius, redMageDive && moving);
            if(admission!=null)admission[action.Key]=allowed;
            return allowed;
        }
        var candidates=all.Where(a=>a.Ready&&(a.ComboReady||meikyo&&a.Key is "GEKKO" or "KASHA" or "YUKIKAZE")&&a.Kind!="limitbreak"&&ranks.ContainsKey(a.Key));
        var actions=(shortCircuitAdmission?candidates:candidates.Where(Admitted)).ToArray();
        var preserveHiganbanaSen = samurai90 && model.Resource("FUGETSU") > 0 &&
            (model.BossModWindow?.DowntimeIn ?? float.MaxValue) >= 15 &&
            actions.Any(a => a.Key == "HIGANBANA" && Admitted(a) && !model.EffectActive(a, target));
        // Another primal clears Ifrit's Favor and Crimson Strike Ready. Finish the melee pair
        // when the caster is already in range and the mechanic does not require travel.
        var finishIfrit = summoner90 && !moving &&
            (model.Resource("IFRITS_FAVOR") > 0 || model.Resource("CRIMSON_STRIKE_READY") > 0) &&
            model.BossModActor(model.SourceActor) is { } summoner && model.BossModActor(target) is { } boss &&
            metadata(25885) is { } strike && System.Numerics.Vector3.Distance(summoner.Position, boss.Position) <=
                summoner.HitboxRadius + boss.HitboxRadius + strike.EffectiveRange &&
            actions.Any(a => a.Key is ("CRIMSON_CYCLONE" or "CRIMSON_STRIKE") && Admitted(a));
        bool Viable(CombatJobModelAction action)
        {
            if (finishIfrit && action.ActionId is 25839 or 25840) return false;
            if (action.ActionId is 7427 or 25831 && job == "SMN" && gcdAware &&
                CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
                !model.HasReadyCarbuncle()) return false;
            if(model.EffectActive(action,target))return false;
            // Swiftcast is a fallback for movement after legal instant damage and Muse buttons.
            if (pctTravel && action.Key == "SWIFTCAST" &&
                (model.Resource("HAMMER_TIME") > 0 || model.Resource("PAINT") > 0 ||
                 actions.Any(other => other.Kind != "ability" && other.CastSeconds == 0 &&
                     other.DamagePotency > 0 && Admitted(other)))) return false;
            if (pctCanvas && (moving && action.CastSeconds > 0 || action.Key is "HAMMER_MOTIF" or "POM_MOTIF" or "WING_MOTIF" or "STARRY_SKY_MOTIF" &&
                (CanvasPriority(action) < 0 || (model.BossModWindow?.DowntimeIn ?? double.MaxValue) < action.RecastSeconds + 2.5))) return false;
            if (job == "DNC" && action.Key is "EMBOITE" or "ENTRECHAT" or "JETE" or "PIROUETTE" && gcdAware &&
                CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
                model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0) return false;
            if (action.Key == "DETONATOR" && job == "MCH" && gcdAware && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) &&
                model.Snapshot.GetProperty("level").GetInt32() == 90) return false;
            if (reaper90 && action.Key == "SHADOW_OF_DEATH" && model.HostileEffectRemaining("DEATHS_DESIGN", target) > action.RecastSeconds + .1) return false;
            if (viper90 && action.Key == "DEATH_RATTLE" && model.Resource("DEATH_RATTLE_READY") == 0) return false;
            if (viper90 && action.Key == "LAST_LASH" && model.Resource("LAST_LASH_READY") == 0) return false;
            if (gcdAware && model.BossModWindow is { } castWindow && (scholarMovement || castWindow.Phase == "P7") &&
                model.Snapshot.GetProperty("level").GetInt32() == 90 &&
                Math.Max(0, action.CastSeconds - .5f) > castWindow.MaxCastTime) return false;
            if (samurai90)
            {
                if (action.Key == "ENPI" && samuraiInMelee) return false;
                if (Math.Max(0, action.CastSeconds - .5f) > (model.BossModWindow?.MaxCastTime ?? float.MaxValue)) return false;
                if (meikyo && action.Key is "HAKAZE" or "JINPU" or "SHIFU") return false;
                if (action.Key == "HAKAZE" && model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU") == 3) return false;
                if (action.Key == "MEIKYO_SHISUI") return !meikyo;
                if (preserveHiganbanaSen && action.Key is "GEKKO" or "KASHA" or "YUKIKAZE") return false;
                if (action.Key is "GEKKO" or "JINPU") return model.Resource("GETSU") == 0;
                if (action.Key is "KASHA" or "SHIFU") return model.Resource("KA_SEN") == 0;
                if (action.Key == "YUKIKAZE") return model.Resource("SETSU") == 0;
                if (action.Key == "HIGANBANA") return model.Resource("FUGETSU") > 0 && (model.BossModWindow?.DowntimeIn ?? float.MaxValue) >= 15;
                if (action.Key == "OGI_NAMIKIRI") return model.Resource("FUGETSU") > 0;
            }
            if(job=="WAR"&&action.Key=="STORMS_EYE"&&model.Resource("SURGING_TEMPEST")>0)return false;
            if(job=="BLM")
            {
                var fire=model.Resource("ASTRAL_FIRE");var ice=model.Resource("UMBRAL_ICE");var mana=model.Resource("MANA");
                if(action.Key is "BLIZZARD" or "BLIZZARD_III")return fire==0&&ice==0||fire>0&&mana<800;
                if(action.Key=="BLIZZARD_IV")return ice>0&&model.Resource("UMBRAL_HEART")<3;
                if(action.Key=="FIRE_III")return ice>0&&mana>=9000||fire==0&&ice==0;
                if(action.Key=="FIRE")return fire>0&&!actions.Any(a=>a.Key=="FIRE_IV"&&(!shortCircuitAdmission||Admitted(a)));
                if(action.Key=="DESPAIR")return fire>0&&mana<=1600;
                if(action.Key=="FIRE_IV")return fire>0;
            }
            if (job == "RDM" && action.Key == "ENCHANTED_RIPOSTE" && gcdAware &&
                model.Snapshot.GetProperty("level").GetInt32() == 90 && CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase))
                return model.Resource("RDM_MELEE_COUNTER") == 0 && CanFundRedMageCombo(model.Resource("WHITE_MANA"),
                    model.Resource("BLACK_MANA"), model.Resource("MAGICKED_SWORDPLAY"));
            // Manafication resets all three original combo counters on application.
            if (job == "RDM" && action.Key == "MANAFICATION" && gcdAware &&
                CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
                (model.Resource("RDM_MELEE_COUNTER") > 0 || model.Resource("RDM_AOE_COUNTER") > 0 ||
                 model.Resource("RDM_FINISHER_COUNTER") > 0 || model.Resource("MANA_STACKS") == 3)) return false;
            if(job=="RDM"&&action.Key is "VERAERO_III" or "VERTHUNDER_III")return model.Resource("DUALCAST")>0||model.Resource("SWIFTCAST")>0||model.Resource("ACCELERATION")>0;
            if(job=="PLD"&&action.Key=="HOLY_SPIRIT")return model.Resource("DIVINE_MIGHT")>0||model.Resource("REQUIESCAT")>0;
            return true;
        }
        bool SharedP7Buff(CombatJobModelAction action) => model.BossModWindow?.Phase == "P7" &&
            model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            action.Key is "BATTLE_VOICE" or "RADIANT_FINALE" or "CHAIN_STRATAGEM" or "BATTLE_LITANY";
        if (!gcdAware)
            return shortCircuitAdmission
                ? actions.OrderByDescending(a=>a.Kind=="ability")
                    .ThenByDescending(SharedP7Buff).ThenByDescending(a=>a.Availability.GetProperty("highlight").GetBoolean()).ThenBy(a=>ranks[a.Key])
                    .FirstOrDefault(a=>Admitted(a)&&Viable(a))
                : actions.Where(Viable).OrderByDescending(a=>a.Kind=="ability")
                    .ThenByDescending(SharedP7Buff).ThenByDescending(a=>a.Availability.GetProperty("highlight").GetBoolean()).ThenBy(a=>ranks[a.Key]).FirstOrDefault();

        var gcdRemaining = GcdRemaining(model);
        bool Accepted(CombatJobModelAction action) => (shortCircuitAdmission ? Admitted(action) : true) &&
            OutputFits(action, model) && Viable(action) && !ReserveForBurst(action, model.BossModWindow, gcdRemaining);
        if (samurai90 && gcdRemaining <= GcdReadyEpsilon && !meikyo &&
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
        var readyGcds = actions.Where(a => a.Kind != "ability" && Accepted(a));
        // A ready offensive GCD is the hard cadence boundary.  The old ability-first order
        // consumed every available oGCD before returning the ready GCD, which is legal in a
        // dummy but produces the large opener and burst drift seen in the DSR party traces.
        if (gcdRemaining <= GcdReadyEpsilon)
        {
            var gcd = readyGcds
                .OrderByDescending(a => summoner90 && a.Key is ("SUMMON_BAHAMUT" or "SUMMON_PHOENIX" or "ASTRAL_IMPULSE" or "FOUNTAIN_OF_FIRE"))
                .ThenBy(a => saveRuin && a.Key == "RUIN_IV")
                .ThenByDescending(a => garudaFavor && a.Key == "SLIPSTREAM" && a.CastSeconds == 0)
                .ThenByDescending(CanvasPriority)
                .ThenByDescending(a => samurai90 && a.Key == "HIGANBANA")
                .ThenByDescending(a => viper90 && model.BossModWindow?.Phase == "P2" ? a.Key switch
                {
                    // A highlighted basic combo otherwise starves Vicewinder and cancels both coil follow-ups.
                    "HUNTERS_COIL" or "SWIFTSKINS_COIL" => 3,
                    "REAWAKEN" => 2,
                    "VICEWINDER" => 1,
                    _ => 0,
                } : 0)
                .ThenByDescending(a => monk90 ? MonkBlitzPriority(a.Key, monkForm) : 0)
                .ThenByDescending(a => samurai90 && meikyo && model.Resource("FUGETSU") > 0 && model.Resource("FUKA") == 0 && a.Key == "KASHA")
                .ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                .ThenBy(a => ranks[a.Key])
                .FirstOrDefault();
            if (gcd != null) return gcd;
        }

        // During a GCD, only spend an instant ability when its animation lock plus a small
        // scheduling margin fits before the next GCD.  Returning null once that budget is
        // exhausted lets the scheduler ask again at the GCD boundary instead of chaining a
        // last ability into the next weapon/spell action.
        // Empyreal Arrow starts its next 15-second recovery and supplies song resources.
        // Start its recovery in each selected phase before optional personal opener buffs.
        // Spend capped Pitch first so the guaranteed repertoire is not overwritten.
        int BardRecoveryPriority(CombatJobModelAction action) => job == "BRD" &&
            CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase) && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            (model.Resource("WANDERERS_MINUET") > 0 || model.Resource("MAGES_BALLAD") > 0 || model.Resource("ARMYS_PAEON") > 0)
            ? action.Key == "PITCH_PERFECT" && model.Resource("PITCH_PERFECT") >= 3 ? 2
                : action.Key == "EMYPREAL_ARROW" ? 1 : 0
            : 0;
        var weaveBudget = gcdRemaining - WeaveSafety;
        if (weaveBudget >= DefaultAbilityLock)
        {
            var ability = actions.Where(a => a.Kind == "ability" && AbilityLock(a) <= weaveBudget && Accepted(a))
                .OrderByDescending(SharedP7Buff)
                .ThenByDescending(BardRecoveryPriority)
                .ThenByDescending(a => garudaFavor && a.Key == "SWIFTCAST")
                .ThenByDescending(a => summoner90 && a.Key is ("ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX"))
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

    private static double GcdRemaining(CombatJobModelBridge model)
    {
        var row = model.Snapshot.GetProperty("cooldowns").EnumerateArray()
            .FirstOrDefault(c => c.GetProperty("key").GetString() == "cd_GCD");
        return row.ValueKind == System.Text.Json.JsonValueKind.Undefined || row.GetProperty("stacks").GetInt32() > 0
            ? 0 : Math.Max(0, row.GetProperty("nextStack").GetDouble());
    }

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
