#nullable enable
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public static partial class CombatJobActionPolicy
{
    private sealed partial class ActionSelection
    {
        private bool Viable(CombatJobModelAction action)
        {
            // A forced combo refresh or a synced replacement can decide before effect suppression.
            if (BeforeEffectCheck(action) is { } decision) return decision;
            if (model.EffectActive(action, target)) return false;
            if (!AllowsMovingCanvas(action)) return false;
            if (profile.Machinist && !AllowsMachinist(action)) return false;
            if (!AllowsPartyWindow(action) || !AllowsDemiWindow(action)) return false;
            if (!AllowsCastAndReach(action) || !AllowsViper(action)) return false;
            if (profile.Samurai && SamuraiDecision(action) is { } samuraiChoice) return samuraiChoice;
            if (query.Job == "WAR" && WarriorDecision(action) is { } warriorChoice) return warriorChoice;
            if (profile.BlackMage100 || profile.BlackMage80) return AllowsBlackMage(action);
            if (profile.RedMageShared)
                return CombatRedMageActionPolicy.ViableSharedAction(model, action, targetWindow, query.Moving,
                    caster, enemy, metadata, actions.Any(a => a.Key == "ACCELERATION"));
            if (query.Job == "RDM" && action.Key is "VERAERO_III" or "VERTHUNDER_III")
                return model.Resource("DUALCAST") > 0 || model.Resource("SWIFTCAST") > 0 || model.Resource("ACCELERATION") > 0;
            if (query.Job == "PLD" && action.Key == "HOLY_SPIRIT")
                return model.Resource("DIVINE_MIGHT") > 0 || model.Resource("REQUIESCAT") > 0;
            return true;
        }

        private bool? BeforeEffectCheck(CombatJobModelAction action)
        {
            if (query.Job == "PLD" && profile.Level == 90 && action.Kind == "ability" &&
                CombatPaladinActionPolicy.WaitForCleave90(action.Key, action.RecastSeconds, model.BossModWindow))
                return false;
            if (profile.ScholarMovement && query.Moving && action.Key == "RUIN_II" &&
                model.BossModWindow is { HasMovementPlan: true, CastWindowAfterArrival: > 0 } stop &&
                all.Any(a => a.Key == "BROIL_IV" && a.Ready && a.CastSeconds > 0 &&
                    a.CastSeconds <= stop.CastWindowAfterArrival &&
                    a.CastSeconds + .55f < stop.DowntimeIn && metadata(a.ActionId) != null))
                return false;
            // A full blood lily can hit both targets once their filters expire.
            // A short delay must leave time to land the spell before either leaves.
            if (query.Job == "WHM" && profile.Level == 90 && action.Key == "AFFLATUS_MISERY" &&
                model.BossModWindow is { SecondTargetIn: > 0 and <= 21 and var opens, DowntimeIn: var until } &&
                until > opens + action.RecastSeconds && model.Resource("LILLIES") < 3) return false;
            // Chain is bound to its victim. Save it for the next enemy only
            // when confirmed damage predicts a kill before the time limit.
            if (query.Job == "SCH" && profile.Level == 90 && action.Key == "CHAIN_STRATAGEM" &&
                model.BossModWindow is { TargetWillChange: true, DowntimeIn: < 10 }) return false;
            if (query.Job == "WHM" && profile.Level == 90 && action.Key == "ASSIZE" &&
                model.BossModWindow is { HasMovementPlan: true, TargetWillChange: true, DowntimeIn: <= 1.5f })
                return false;
            if (query.GcdAware && query.Job == "DRG" && (action.ResolvedKey ?? action.Key) is "SPIRAL_BLOW" or "LANCE_BARRAGE" or "DISEMBOWEL" or "VORPAL_THRUST")
            {
                bool refresh = CombatDragoonCombo.ShouldRefresh(model, target, action.RecastSeconds);
                return (action.ResolvedKey ?? action.Key) is "SPIRAL_BLOW" or "DISEMBOWEL" ? refresh : !refresh;
            }
            if ((profile.Summoner90 || profile.Summoner100) && (action.Key is "SUMMON_SOLAR_BAHAMUT" or "SUMMON_BAHAMUT" or "SUMMON_PHOENIX" || action.ActionId is 7427 or 25831) && !model.HasReadyCarbuncle()) return false;
            if (profile.Summoner100 && action.ActionId is 25838 or 25839 or 25840 &&
                (query.EnrageReleaseIn is > 0 and <= 4.2 || query.TargetLifetime is > 0 and <= 3.5) &&
                actions.Any(other => other.Kind != "ability" && other.DamagePotency > 0 && Admitted(other) &&
                    OutputFits(other, model) && !(other.Key == "CRIMSON_CYCLONE" && query.Moving))) return false;
            if (finishIfrit && action.ActionId is 25839 or 25840) return false;
            if ((profile.Summoner90 || profile.Summoner100) && action.Key == "CRIMSON_CYCLONE" &&
                (query.Moving || !finishIfrit && model.BossModActor(model.SourceActor) != null && model.BossModActor(target) != null)) return false;
            if ((model.JobRotationProfile == Sage100 || profile.Synced80 && query.Job == "SGE") && action.Key == "EUKRASIA")
                return model.HostileEffectRemaining(profile.Synced80 ? "EUKRASIAN_DOSIS_II" : "EUKRASIAN_DOSIS_III", target) <= 3 && query.TargetLifetime is not (<= 12);
            if (profile.Monk100 && action.Key switch
                {
                    "DRAGON_KICK" => model.Resource("OPO_OPOS_FURY") > 0,
                    "TWIN_SNAKES" => model.Resource("RAPTORS_FURY") > 0,
                    "DEMOLISH" => model.Resource("COEURLS_FURY") > 0,
                    _ => false
                }) return false;
            if (profile.Synced80 && action.Key == "CHAOS_THRUST" && action.ComboReady) return true;
            return null;
        }

        private bool AllowsMovingCanvas(CombatJobModelAction action)
        {
            // Swiftcast is a fallback for movement after legal instant damage and Muse buttons.
            if (profile.PctTravel && action.Key == "SWIFTCAST" &&
                (model.Resource("HAMMER_TIME") > 0 || model.Resource("PAINT") > 0 ||
                 actions.Any(other => other.Kind != "ability" && other.CastSeconds == 0 &&
                     other.DamagePotency > 0 && Admitted(other)))) return false;
            return true;
        }

        private bool AllowsMachinist(CombatJobModelAction action)
        {
            if ((action.ResolvedKey ?? action.Key) == "QUEEN_OVERDRIVE" && !profile.FinishQueen) return false;
            if ((action.ResolvedKey ?? action.Key) == "DETONATOR" && !profile.FinalWildfire) return false;
            bool toolReadySoon = model.Resource("EXCAVATOR_READY") > 0 ||
                model.SecondsToNextCharge("cd_AIR_ANCHOR") <= gcdRemaining + .1 ||
                model.SecondsToNextCharge("cd_CHAINSAW") <= gcdRemaining + .1;
            if (action.Key == "WILDFIRE" && action.ResolvedKey is null or "WILDFIRE" &&
                query.TargetLifetime is not (> 0 and <= 15) && model.Resource("OVERHEATED") == 0 &&
                ((model.Resource("HYPERCHARGED") == 0 && model.Resource("HEAT_GAUGE") < 50) ||
                 toolReadySoon || query.PartyBurst is { Left: <= 0, UntilNext: > 0 and <= 8 })) return false;
            if (action.Key == "HYPERCHARGE")
            {
                if (query.TargetLifetime is not (> 0 and <= 10) && toolReadySoon) return false;
                var freeCharge = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").ValueEquals("HYPERCHARGED"));
                double? expires = freeCharge.GetProperty("value").GetInt32() > 0 && freeCharge.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } left ? left.GetDouble() : null;
                if (ReserveHypercharge(model.SecondsToNextCharge("cd_WILDFIRE"), model.Resource("HEAT_GAUGE"), expires, query.TargetLifetime)) return false;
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
            if (action.Key == "AUTOMATON_QUEEN" && query.EnrageReleaseIn == null && query.TargetLifetime is > 0 and < 9) return false;
            // Leave room for the next 20 battery tool. A larger Queen finishes inside the party window.
            if (action.Key == "AUTOMATON_QUEEN" && model.Resource("BATTERY_GAUGE") < 80 &&
                query.TargetLifetime is not (>= 0 and <= 20) && query.PartyBurst is not { Left: > 0 } &&
                query.PartyBurst is not { UntilNext: > 0 and < 6 }) return false;
            return true;
        }

        private bool AllowsPartyWindow(CombatJobModelAction action)
        {
            if (profile.Pct100 && action.Key == "RAINBOW_DRIP" && model.Resource("RAINBOW_BRIGHT") == 0) return false;
            if (profile.PctCanvas && action.Key == "SUBTRACTIVE_PALETTE" && model.Resource("MONOCHROME_TONES") > 0) return false;
            if (profile.PctCanvas && action.Key is ("POM_MUSE" or "WINGED_MUSE" or "CLAWED_MUSE" or "FANGED_MUSE") &&
                (model.Resource("PORTRAIT") > 0 || actions.Any(a => a.Key is ("MOG_OF_THE_AGES" or "RETRIBUTION_OF_THE_MADEEN") && Admitted(a)))) return false;
            bool level100TeamBuff = profile.Pct100 && action.Key == "STARRY_MUSE" ||
                profile.Summoner100 && action.Key == "SEARING_LIGHT" ||
                profile.Monk100 && action.Key == "BROTHERHOOD" ||
                model.JobRotationProfile == Astrologian100 && action.Key == "DIVINATION" ||
                profile.Dragoon100 && action.Key == "BATTLE_LITANY";
            if (level100TeamBuff && query.PartyBurst is { } raid &&
                CombatRaidBurstPlanner.ReserveForWindow(raid, action.RecastSeconds, query.TargetLifetime)) return false;
            // Activate fresh raid and hammer windows when both originals can take their area hits.
            // Already-earned procs keep their normal expiry and spending priority.
            if ((level100TeamBuff || profile.Pct100 && action.Key == "STRIKING_MUSE") && query.SecondTargetIn is > 0 and <= 30) return false;
            return true;
        }

        private bool AllowsDemiWindow(CombatJobModelAction action)
        {
            if (profile.Summoner100 && query.PartyBurst is { Left: <= 0, UntilNext: > 0 and <= 6.5f } nukeBurst &&
                (query.TargetLifetime == null || query.TargetLifetime > nukeBurst.UntilNext + 4) &&
                (model.BossModWindow?.DowntimeIn ?? float.MaxValue) > nukeBurst.UntilNext + 4)
            {
                if (action.Key is ("ENKINDLE_SOLAR_BAHAMUT" or "ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX" or "SUNFLARE" or "DEATHFLARE") &&
                    activeDemiLeft > nukeBurst.UntilNext + 3.5) return false;
                if (action.Key == "SEARING_FLASH" && ResourceRemaining(model, "RUBYS_GLIMMER") > nukeBurst.UntilNext + 3.5) return false;
                if (action.Key == "NECROTIZE" && model.SecondsToNextCharge("cd_ENERGY_DRAIN") > nukeBurst.UntilNext + 3.5) return false;
            }
            if ((profile.Summoner90 || profile.Summoner100) && action.Kind == "ability" && activeDemiLeft > 0)
            {
                double demiWeaveMargin = activeDemiLeft <= 2.7 &&
                    action.Key is not ("ENKINDLE_SOLAR_BAHAMUT" or "ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX" or "SUNFLARE" or "DEATHFLARE" or "REKINDLE")
                    ? .45 : .15;
                if (!WeaveFits(gcdRemaining, AbilityLock(action) + demiWeaveMargin)) return false;
            }
            return true;
        }

        private bool AllowsCastAndReach(CombatJobModelAction action)
        {
            if (profile.PctCanvas && (!profile.Pct100 && query.Moving && action.CastSeconds > 0 || action.Key is "HAMMER_MOTIF" or "POM_MOTIF" or "WING_MOTIF" or "STARRY_SKY_MOTIF" or "CLAW_MOTIF" or "MAW_MOTIF" &&
                (CanvasPriority(action) < 0 || (model.BossModWindow?.DowntimeIn ?? double.MaxValue) < action.RecastSeconds + 2.5))) return false;
            if (query.Job == "DNC" && action.Key is "EMBOITE" or "ENTRECHAT" or "JETE" or "PIROUETTE" && query.GcdAware &&
                (profile.Synced80 || profile.Level == 90 && model.BossModWindow?.Plan.RecastAware == true) &&
                model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0) return false;
            if (action.Key == "DETONATOR" && query.Job == "MCH" && query.GcdAware && model.BossModWindow?.Plan.RecastAware == true &&
                profile.Level == 90) return false;
            if (profile.MaintainReaperMark && action.Key == "SHADOW_OF_DEATH" && model.HostileEffectRemaining("DEATHS_DESIGN", target) > action.RecastSeconds + .1) return false;
            if (profile.MaintainReaperMark)
            {
                if (action.Key == "HARPE" && inMelee) return false;
                if (action.Key == "HARVEST_MOON" && inMelee && !query.Moving && query.PartyBurst is not { Left: > 0 } &&
                    (model.BossModWindow?.RaidBuffsLeft ?? 0) <= 0 && query.TargetLifetime is not (> 0 and <= 5)) return false;
                if (action.Key == "COMMUNIO" && model.Resource("LEMURE_SHROUD") > 1 && query.TargetLifetime is not (> 1.3 and <= 2.8)) return false;
                if (action.Key is ("VOID_REAPING" or "CROSS_REAPING") && model.Resource("LEMURE_SHROUD") == 1 &&
                    actions.Any(a => a.Key == "COMMUNIO" && Admitted(a))) return false;
                if ((model.Resource("SOUL_REAVER") > 0 || model.Resource("EXECUTIONER") > 0) &&
                    action.Key is ("BLOOD_STALK" or "UNVEILED_GIBBET" or "UNVEILED_GALLOWS" or "GRIM_SWATHE" or
                        "GLUTTONY" or "ENSHROUD" or "PLENTIFUL_HARVEST" or "SOUL_SLICE")) return false;
                if (action.Key == "SOUL_SLICE" && (model.Resource("ENSHROUDED") > 0 || model.Resource("SOUL") > 50)) return false;
                if (action.Key == "ENSHROUD" && model.Resource("PERFECTIO_PARATA") > 0) return false;
            }
            if (profile.Viper && action.Key == "DEATH_RATTLE" && model.Resource("DEATH_RATTLE_READY") == 0) return false;
            if (profile.Viper && action.Key == "LAST_LASH" && model.Resource("LAST_LASH_READY") == 0) return false;
            if (query.GcdAware && model.BossModWindow is { } castWindow && (profile.ScholarMovement || castWindow.Plan.FinalUptime) &&
                profile.Level == 90 &&
                !castWindow.CastFits(action.CastSeconds)) return false;
            return true;
        }

        private bool AllowsViper(CombatJobModelAction action)
        {
            // Bank one earned chain for raid buffs when there is time to finish it and gauge space to keep attacking.
            if (profile.Viper100 && action.Key == "REAWAKEN" && query.PartyBurst is { Left: <= 0, UntilNext: > 0 and <= 22 } burst &&
                query.TargetLifetime > burst.UntilNext + 15 && model.Resource("READY_TO_REAWAKEN") == 0 && model.Resource("SERPENT_OFFERINGS") <= 70)
                return false;
            if (profile.Viper100 && action.Key == "REAWAKEN" && query.SecondTargetIn is > 0 and <= 15 && model.Resource("SERPENT_OFFERINGS") <= 80)
            {
                var proc = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").ValueEquals("READY_TO_REAWAKEN"));
                if (proc.GetProperty("value").GetInt32() == 0 || proc.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } left &&
                    left.GetDouble() > query.SecondTargetIn + 3) return false;
            }
            if (profile.Viper100 && !profile.CoilsFull && action.Key == "UNCOILED_FURY" && inMelee &&
                (query.SecondTargetIn is > 0 and <= 16 || query.TargetLifetime is > 15 && query.PartyBurst is { Left: <= 0, UntilNext: > 0 and < 120 }))
                return false;
            if (profile.Viper && !profile.Viper100 && query.GcdAware && !profile.CoilsFull && action.Key == "UNCOILED_FURY" && inMelee &&
                query.TargetLifetime is not (> 0 and <= 9)) return false;
            if (profile.CoilsFull && action.Key == "SERPENTS_IRE") return false;
            if (profile.ViperReach && action.Key == "WRITHING_SNAP" && inMelee) return false;
            return true;
        }

        private bool? SamuraiDecision(CombatJobModelAction action)
        {
            if (action.Key == "ENPI" && inMelee) return false;
            if (profile.Samurai90 && action.Key == "SHOHA" &&
                model.BossModWindow is { HasMovementPlan: true, SecondTargetIn: > 0 and <= 10 and var secondIn } &&
                targetWindow > secondIn + 1 && model.Resource("OGI_READY") == 0 &&
                (SenCount < 3 ||
                    gcdRemaining > secondIn + DefaultAbilityLock + WeaveSafety))
                return false;
            if (profile.Samurai100 && action.Key is ("TENKA_GOKEN" or "TENDO_GOKEN"))
            {
                if (query.EnrageReleaseIn is not { } deadline || model.Resource("MEDITATION") != 2 ||
                    model.SecondsToNextCharge("cd_SHOHA") > action.CastSeconds || !inMelee) return false;
                bool nextFinisher = profile.Meikyo || model.SecondsToNextCharge("cd_MEIKYO_SHISUI") <= action.RecastSeconds ||
                    model.Resource("GETSU") == 0 && model.Resource("GEKKO_READY") > 0 ||
                    model.Resource("KA_SEN") == 0 && model.Resource("KASHA_READY") > 0 ||
                    model.Resource("SETSU") == 0 && model.Resource("SAM_TWO_READY") > 0;
                // The third Sen and a Midare need at least one more GCD than spending two Sen now.
                if (deadline >= action.CastSeconds + (nextFinisher ? 1 : 2) * action.RecastSeconds ||
                    deadline <= action.CastSeconds + DefaultAbilityLock + .58) return false;
            }
            if (model.BossModWindow?.CastFits(action.CastSeconds) == false) return false;
            if (profile.Meikyo && action.Key is "GYOFU" or "HAKAZE" or "JINPU" or "SHIFU") return false;
            if (action.Key is ("HAKAZE" or "GYOFU") && SenCount == 3) return false;
            if (action.Key == "MEIKYO_SHISUI")
            {
                if (profile.Meikyo || profile.Samurai100 && model.Resource("TENDO") > 0) return false;
                // Do not spend Meikyo with all three Sen in the last
                // short window before an extended targetless interval.
                if (profile.Samurai90 && model.BossModWindow is
                    { HasMovementPlan: true, UntargetableDuration: > 15, DowntimeIn: > 0 and <= 15 } &&
                    SenCount == 3)
                    return false;
                // Finish the earned normal combo before spending a bypass stack on its finisher.
                if (profile.Samurai && model.Resource("FUGETSU") > 0 && model.Resource("FUKA") > 0 && inMelee &&
                    (model.Resource("GEKKO_READY") > 0 && model.Resource("GETSU") == 0 ||
                     model.Resource("KASHA_READY") > 0 && model.Resource("KA_SEN") == 0 ||
                     model.Resource("SAM_TWO_READY") > 0 && (model.Resource("SETSU") == 0 || model.Resource("GETSU") == 0 || model.Resource("KA_SEN") == 0))) return false;
                return true;
            }
            if (preserveHiganbanaSen && action.Key is "GEKKO" or "KASHA" or "YUKIKAZE") return false;
            if (profile.Samurai100 && profile.Meikyo && action.Key == "GEKKO" && model.Resource("FUGETSU") == 0) return true;
            if (action.Key is "GEKKO" or "JINPU") return model.Resource("GETSU") == 0;
            if (action.Key is "KASHA" or "SHIFU") return model.Resource("KA_SEN") == 0;
            if (action.Key == "YUKIKAZE") return model.Resource("SETSU") == 0;
            // Both attacks cost 25 Kenki. Keep the last 25 if Senei returns within one normal GCD.
            if ((profile.Samurai100 || closingSamuraiWindow) && (action.Key == "HISSATSU_SHINTEN" && model.Resource("KENKI") < 50 ||
                action.Key == "ZANSHIN" && model.Resource("KENKI") < 75 && ResourceRemaining(model, "ZANSHIN_READY") > 5))
            {
                var seneiIn = model.SecondsToNextCharge("cd_SENEI_GUREN");
                if (seneiIn <= 2.5 && seneiIn < (closingSamuraiWindow ? targetWindow - .67 : query.TargetLifetime ?? double.PositiveInfinity) &&
                    !(closingSamuraiWindow && model.BossModWindow?.ProjectedKillMargin < 1 &&
                        model.ActionByKey("HISSATSU_SENEI") is { } senei && held?.Invoke(senei) == true)) return false;
            }
            if (action.Key == "HIGANBANA") return maintainHiganbana;
            if (action.Key == "OGI_NAMIKIRI") return (model.Resource("FUGETSU") > 0 || expiringOgi) &&
                !(profile.Samurai100 && model.Resource("TENDO") > 0 && (profile.Meikyo || SenCount == 3));
            return null;
        }

        private bool? WarriorDecision(CombatJobModelAction action)
        {
            var tempestRow = model.Snapshot.GetProperty("resources").EnumerateArray().FirstOrDefault(r => r.GetProperty("key").ValueEquals("SURGING_TEMPEST"));
            var tempestLeft = tempestRow.ValueKind == JsonValueKind.Object && tempestRow.GetProperty("value").GetDecimal() > 0 &&
                tempestRow.TryGetProperty("remaining", out var left) && left.ValueKind == JsonValueKind.Number ? left.GetDouble() : 0;
            if (action.Key == "STORMS_EYE") return tempestLeft <= (query.GcdAware ? 6 * action.RecastSeconds : 0);
            if (query.GcdAware && action.Key == "INNER_RELEASE") return tempestLeft > 0 && model.Resource("NASCENT_CHAOS") == 0;
            if (query.GcdAware && action.Key == "INFURIATE") return tempestLeft > 0 && model.Resource("BEAST_GAUGE") <= 50 &&
                model.Resource("NASCENT_CHAOS") == 0 && model.Resource("INNER_RELEASE") == 0;
            if (query.GcdAware && action.Key == "UPHEAVAL") return tempestLeft > 0;
            return null;
        }

        private bool AllowsBlackMage(CombatJobModelAction action)
        {
            var fire = model.Resource("ASTRAL_FIRE");
            var ice = model.Resource("UMBRAL_ICE");
            var mana = model.Resource("MANA");
            var key = action.ResolvedKey ?? action.Key;
            if (key == "LEY_LINES" && query.PartyBurst is { Left: <= 0, UntilNext: > 1 and <= 31 })
            {
                var cd = model.Snapshot.GetProperty("cooldowns").EnumerateArray().First(c => c.GetProperty("key").ValueEquals("cd_LEY_LINES"));
                if (ReserveLeyLines(query.PartyBurst, cd.GetProperty("stacks").GetInt32(), cd.GetProperty("maxStacks").GetInt32(),
                    cd.GetProperty("nextStack").GetDouble(), query.TargetLifetime)) return false;
            }
            return key switch
            {
                "TRANSPOSE" => CanTransposeForFirestarter(model) || instantIceEntry && WeaveFits(gcdRemaining, DefaultAbilityLock) &&
                    (model.Resource("SWIFTCAST") > 0 || model.Resource("TRIPLECAST") > 0),
                "AMPLIFIER" => model.Resource("POLYGLOT") < 3,
                "RETRACE" => !query.Moving && model.AwayFromOwnLeyLines,
                "MANAFONT" => fire > 0 && mana < 800 && model.Resource("ASTRAL_SOUL") < 6,
                "THUNDER_III" => model.HostileEffectRemaining("THUNDER_III", target) < 3,
                "BLIZZARD" => ice == 0 && fire == 0 && mana < 800,
                "HIGH_THUNDER" or "HIGH_THUNDER_II" => (key == "HIGH_THUNDER_II") == profile.CleaveThunder &&
                    Math.Max(model.HostileEffectRemaining("HIGH_THUNDER", target), model.HostileEffectRemaining("HIGH_THUNDER_II", target)) < 3,
                "FOUL" => profile.CleaveFoul,
                "XENOGLOSSY" => !profile.CleaveFoul,
                "FLARE" => profile.CleaveFire && fire == 3 && model.Resource("ASTRAL_SOUL") <= 3 &&
                    (model.Resource("UMBRAL_HEART") > 0 || model.Resource("ASTRAL_SOUL") == 3),
                "TRIPLECAST" or "SWIFTCAST" => SpendBlackMageInstant(key),
                "DESPAIR" => fire > 0 && (mana <= 1600 || profile.LastFireGcd) && model.Resource("ASTRAL_SOUL") < 6 &&
                    (profile.LastFireGcd || !actions.Any(a => a.Key == "FIRE_IV" && a.Ready && Admitted(a) &&
                        (mana >= a.ManaCost + 800 || model.Resource("ASTRAL_SOUL") == 5))),
                "BLIZZARD_IV" => ice > 0 && model.Resource("UMBRAL_HEART") < 3,
                "FIRE_III" => ice == 0 && (fire < 3 || query.Moving || blackMageTravel) && model.Resource("FIRESTARTER") > 0 ||
                    ice > 0 && model.Resource("UMBRAL_HEART") == 3 && mana >= 9000,
                "BLIZZARD_III" => fire == 0 && ice < 3 || fire > 0 && mana < 800 && model.Resource("ASTRAL_SOUL") < 6 && !extendFire,
                _ => true
            };
        }

        private bool SpendBlackMageInstant(string key)
        {
            if (model.Resource("TRIPLECAST") > 0 || model.Resource("SWIFTCAST") > 0) return false;
            if (blackMageTravel || profile.FinalBlackMageCast && model.Resource("ASTRAL_FIRE") == 3) return true;
            if (key == "SWIFTCAST" && instantIceEntry && WeaveFits(gcdRemaining, 2 * DefaultAbilityLock) &&
                actions.Any(a => a.Key == "TRANSPOSE" && Admitted(a))) return true;
            // Use a free weave before an ordinary fire cast. Keep one Triplecast charge for movement.
            if (model.Resource("ASTRAL_FIRE") != 3 || spentFire || !WeaveFits(gcdRemaining, DefaultAbilityLock) ||
                query.TargetLifetime <= gcdRemaining + DefaultAbilityLock || !all.Any(a => a.Key == "FIRE_IV" && a.CastSeconds > 0 && a.ManaCost <= model.Resource("MANA"))) return false;
            var triple = model.Snapshot.GetProperty("cooldowns").EnumerateArray().First(cd => cd.GetProperty("key").ValueEquals("cd_TRIPLECAST"));
            var charges = triple.GetProperty("stacks").GetInt32();
            bool atCap = charges == triple.GetProperty("maxStacks").GetInt32() || charges > 0 && triple.GetProperty("nextStack").GetDouble() <= gcdRemaining;
            return key == "TRIPLECAST" ? atCap : charges > 0 && !atCap;
        }
    }
}
