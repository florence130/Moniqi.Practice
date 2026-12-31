#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public static partial class CombatJobActionPolicy
{
    private sealed partial class ActionSelection
    {
        private int CanvasPriority(CombatJobModelAction action)
        {
            if (!profile.PctCanvas) return 0;
            if (profile.Pct100 && action.Key is "STAR_PRISM" or "RAINBOW_DRIP") return 6;
            // At the final release a banked instant can land before a new colour cast.
            if (profile.Pct100 && query.TargetLifetime is > 0 and <= 2.5 && action.CastSeconds == 0 && action.DamagePotency > 0) return 5;
            if (action.Key == "HOLY_IN_WHITE" && !query.Moving && model.Resource("PAINT") < 5) return -1;
            if (profile.Inspire && action.Key is "BLIZZARD_IN_CYAN" or "STONE_IN_YELLOW" or "THUNDER_IN_MAGENTA" or
                "FIRE_IN_RED" or "AERO_IN_GREEN" or "WATER_IN_BLUE" or "COMET_IN_BLACK" or "HOLY_IN_WHITE") return 5;
            // A Swiftcast finisher supplies the next moving GCD when the palette is empty.
            if (profile.PctTravel && query.Moving && model.Resource("PAINT") == 0 && model.Resource("SWIFTCAST") > 0 &&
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
            if (profile.PctInBurst) return -1;
            var charge = model.Snapshot.GetProperty("cooldowns").EnumerateArray().FirstOrDefault(c => c.GetProperty("key").GetString() == muse);
            return charge.ValueKind == JsonValueKind.Object && (charge.GetProperty("stacks").GetInt32() > 0 ||
                charge.GetProperty("nextStack").GetDouble() <= action.RecastSeconds) ? 2 : -1;
        }

        private int ViperPriority(CombatJobModelAction action) => !profile.Viper || action.Kind == "ability" ? 0 : action.Key switch
        {
            "FIRST_GENERATION" or "SECOND_GENERATION" or "THIRD_GENERATION" or "FOURTH_GENERATION" when action.Availability.GetProperty("highlight").GetBoolean() => 7,
            "OUROBOROS" => 6,
            "HUNTERS_COIL" or "SWIFTSKINS_COIL" => 5,
            "UNCOILED_FURY" when profile.Viper100 && query.TargetLifetime is > 0 and <= 9 => 4,
            "UNCOILED_FURY" when profile.CoilsFull => 3,
            "VICEWINDER" when profile.EstablishViperBuffs => 2,
            "REAWAKEN" when profile.EstablishViperBuffs => -1,
            "REAWAKEN" => 2,
            "VICEWINDER" => 1,
            _ => 0,
        };
        private bool ViperHaste(CombatJobModelAction action) => profile.MissingViperHaste && action.Key == "SWIFTSKINS_COIL";

        private bool RaidBuffPriority(CombatJobModelAction action) => profile.Level == 90 &&
            (model.BossModWindow?.Plan.FinalUptime == true || model.BossModWindow is { HasMovementPlan: true } &&
                (query.Job != "BRD" || model.Resource("WANDERERS_MINUET") > 0 ||
                    model.Resource("MAGES_BALLAD") > 0 || model.Resource("ARMYS_PAEON") > 0)) &&
            (action.Key is "BATTLE_VOICE" or "RADIANT_FINALE" or "CHAIN_STRATAGEM" or "BATTLE_LITANY" ||
                query.Job == "BRD" && action.Key == "WANDERERS_MINUET" &&
                model.BossModWindow is { HasMovementPlan: true, DowntimeIn: > 4 } &&
                model.Resource("ARMYS_PAEON") > 0 && model.Resource("WANDERERS_CODA") == 0 &&
                model.Resource("MAGES_CODA") > 0 && model.Resource("ARMYS_CODA") > 0);

        // Empyreal Arrow starts its next 15-second recovery and supplies song resources.
        // Start its recovery in each selected phase before optional personal opener buffs.
        // Spend capped Pitch first so the guaranteed repertoire is not overwritten.
        private int BardRecoveryPriority(CombatJobModelAction action) => query.Job == "BRD" &&
            (query.BardRecoveryWeave ||
             model.BossModWindow?.Plan.RecastAware == true && profile.Level == 90) &&
            (model.Resource("WANDERERS_MINUET") > 0 || model.Resource("MAGES_BALLAD") > 0 || model.Resource("ARMYS_PAEON") > 0)
            ? query.BardRecoveryWeave && action.Key == "WANDERERS_MINUET" && action.ResolvedKey is null or "WANDERERS_MINUET" &&
                model.Resource("ARMYS_PAEON") > 0 ? 3
                : action.Key == "PITCH_PERFECT" && model.Resource("PITCH_PERFECT") >= 3 ? 2
                : action.Key == "EMYPREAL_ARROW" ? 1 : 0
            : 0;

        private bool SaveRuinForPhoenix()
        {
            // Spend a different legal GCD just before Phoenix when Further Ruin will last into the trance.
            // Ruin IV stays available during movement, and remains selectable if it is the only legal GCD.
            if (profile.Summoner90 && model.BossModWindow?.Plan.RepeatedMovement == true && model.Resource("ACTIVE_DEMI") == 0 &&
                model.Resource("NEXT_DEMI_CYCLE") % 2 == 1 && model.Resource("FURTHER_RUIN") > 0)
            {
                var demi = model.Snapshot.GetProperty("cooldowns").EnumerateArray().First(c => c.GetProperty("key").GetString() == "cd_DEMI_SUMMON");
                var buff = model.Snapshot.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").GetString() == "FURTHER_RUIN");
                var next = demi.GetProperty("stacks").GetInt32() > 0 ? 0 : demi.GetProperty("nextStack").GetDouble();
                return next <= 5 && buff.GetProperty("remaining").ValueKind == JsonValueKind.Number &&
                    buff.GetProperty("remaining").GetDouble() > next + 5 && (model.BossModWindow.DowntimeIn > next + 5);
            }
            return false;
        }

        private CombatJobModelAction? ChooseReadyGcd()
        {
            var saveRuin = SaveRuinForPhoenix();
            var readyGcds = actions.Where(a => a.Kind != "ability" && Accepted(a));
            // A ready offensive GCD is the hard cadence boundary.  The old ability-first order
            // consumed every available oGCD before returning the ready GCD, which is legal in a
            // dummy but produces the large opener and burst drift seen in the DSR party traces.
            // Highlighted generators and their follow-ups can otherwise delay the first
            // mark until the entire opener has landed. Never break an earned sequence.
            if (profile.MaintainReaperMark && profile.Level == 90 && model.Resource("SOUL_REAVER") == 0 &&
                model.Resource("ENSHROUDED") == 0 && query.TargetLifetime is not (< 9) &&
                model.BossModWindow is not { DowntimeIn: < 9 } &&
                actions.FirstOrDefault(a => a.Key == "SHADOW_OF_DEATH" && Accepted(a)) is { } mark)
                return mark;
            // A primal filtered by the end-of-phase or movement rules cannot fill a
            // burst hold. Decide only after every candidate passed the same admission.
            if (profile.Summoner100 && activeDemiLeft <= 0 &&
                query.PartyBurst is { Left: <= 0, UntilNext: > 0 and <= 7.5f } demiBurst &&
                (query.TargetLifetime == null || query.TargetLifetime > demiBurst.UntilNext + 20) &&
                (model.BossModWindow?.DowntimeIn ?? float.MaxValue) > demiBurst.UntilNext + 20)
            {
                var accepted = readyGcds.ToArray();
                readyGcds = HoldSummonerDemi(accepted);
            }
            var ranked = readyGcds.OrderByDescending(a => (profile.Summoner90 || profile.Summoner100) &&
                a.Key is "SUMMON_SOLAR_BAHAMUT" or "SUMMON_BAHAMUT" or "SUMMON_PHOENIX");
            if (profile.Summoner90 || profile.Summoner100)
                ranked = ranked.ThenByDescending(a => urgentRuinIv && a.Key == "RUIN_IV").ThenBy(a => ranks[a.Key]);
            if (profile.RedMageShared)
                ranked = ranked.ThenByDescending(a => CombatRedMageActionPolicy.SharedGcdPriority(model, a.ResolvedKey ?? a.Key));
            if (profile.BlackMage100) ranked = RankBlackMage(ranked, readyGcds);
            if (saveRuin) ranked = ranked.ThenBy(a => a.Key == "RUIN_IV");
            if (profile.GarudaFavor) ranked = ranked.ThenByDescending(a => a.Key == "SLIPSTREAM" && a.CastSeconds == 0);
            if (profile.Machinist) ranked = ranked.ThenByDescending(MachinistPriority);
            if (profile.PctCanvas) ranked = ranked.ThenByDescending(CanvasPriority);
            if (profile.Samurai)
                ranked = ranked.ThenByDescending(a => profile.Samurai100 && query.EnrageReleaseIn > 0 &&
                        a.Key is "TENKA_GOKEN" or "TENDO_GOKEN" or "KAESHI_GOKEN" or "TENDO_KAESHI_GOKEN")
                    .ThenByDescending(a => a.Key is "KAESHI_NAMIKIRI" or "TENDO_KAESHI_SETSUGEKKA" or "KAESHI_SETSUGEKKA")
                    .ThenByDescending(a => (closingSamuraiWindow || expiringOgi) && a.Key == "OGI_NAMIKIRI")
                    .ThenByDescending(a => a.Key == "HIGANBANA");
            if (profile.Viper) ranked = ranked.ThenByDescending(ViperPriority).ThenByDescending(ViperHaste);
            if (profile.Monk90 || profile.Monk100)
                ranked = ranked.ThenByDescending(a => MonkBlitzPriority(a.Key, profile.MonkForm));
            if (profile.Meikyo)
                ranked = ranked.ThenByDescending(a => profile.Samurai100 && model.Resource("FUGETSU") == 0 && a.Key == "GEKKO")
                    .ThenByDescending(a => model.Resource("FUGETSU") > 0 && model.Resource("FUKA") == 0 && a.Key == "KASHA");
            var gcd = FirstRanked(ranked);
            // With a carried Firestarter, use the hardcast first. The instant ice Paradox then
            // leaves a legal weave for Transpose before Fire III, after the hearts and MP arrive.
            if (profile.BlackMage100 && gcd?.Key == "PARADOX" && model.Resource("UMBRAL_ICE") == 3 &&
                model.Resource("FIRESTARTER") > 0 && readyGcds.FirstOrDefault(a => a.Key == "BLIZZARD_IV") is { } ice)
                return ice;
            return gcd;
        }

        private CombatJobModelAction? FirstRanked(IOrderedEnumerable<CombatJobModelAction> ranked) =>
            ranked.ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                .ThenBy(a => ranks[a.Key]).FirstOrDefault();

        private IOrderedEnumerable<CombatJobModelAction> RankBlackMage(IOrderedEnumerable<CombatJobModelAction> ranked,
            IEnumerable<CombatJobModelAction> readyGcds)
        {
            var bankXeno = false;
            if (!extendFire && !profile.CleaveFoul && actions.FirstOrDefault(a => a.Key == "XENOGLOSSY") is { } xeno)
            {
                var burstIn = CombatRaidBurstPlanner.TimeUntilBurstEffect(query.PartyBurst, model.HasActiveBurstEffect(target), xeno.RecastSeconds);
                var windowIn = Math.Min(burstIn, query.SecondTargetIn ?? double.PositiveInfinity);
                var targetClosesIn = Math.Min(query.TargetLifetime ?? double.PositiveInfinity, query.EnrageReleaseIn ?? double.PositiveInfinity);
                if (windowIn > 0 && double.IsFinite(windowIn))
                    bankXeno = BankPolyglot(model, windowIn, targetClosesIn, xeno.RecastSeconds);
            }
            // High Thunder lands after .757s. With less than two tick intervals left it can add at most two ticks.
            // Keep it as an instant fallback if a fully powered Fire IV cannot actually land.
            bool shortThunder = query.EnrageReleaseIn is > 0 and < 6.757 && model.Resource("ASTRAL_FIRE") == 3 &&
                readyGcds.Any(a => a.Key == "FIRE_IV" && a.CastSeconds + 1.159 <= query.EnrageReleaseIn);
            // Preserve Firestarter for the next ice exit when another legal GCD fits this move.
            return ranked
                .ThenBy(a => a.Key == "FIRE_III" && model.Resource("ASTRAL_FIRE") == 3)
                .ThenByDescending(a => (profile.CleaveFire || profile.CleaveFoul || profile.CleaveThunder) ? a.Key switch
                {
                    "FLARE_STAR" => 5, "HIGH_THUNDER_II" => 4, "FOUL" => 3, "FLARE" => 2, _ => 0
                } : 0)
                .ThenByDescending(a => a.Key == "BLIZZARD_III" && a.CastSeconds == 0 && model.Resource("UMBRAL_ICE") is 1 or 2)
                .ThenByDescending(a => a.Key == "FIRE_III" && model.Resource("ASTRAL_FIRE") is > 0 and < 3 && model.Resource("FIRESTARTER") > 0)
                .ThenBy(a => bankXeno && a.Key == "XENOGLOSSY")
                .ThenByDescending(a => profile.FinalBlackMageCast && profile.LastFireGcd && a.Key == "XENOGLOSSY")
                .ThenByDescending(a => profile.LastFireGcd && a.Key == "DESPAIR")
                .ThenBy(a => shortThunder && a.Key == "HIGH_THUNDER");
        }

        private int MachinistPriority(CombatJobModelAction a) => a.Key switch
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
        };

        private bool TryChooseSamuraiFiller(out CombatJobModelAction? filler)
        {
            // A handled null deliberately waits for arrival instead of spending a weave.
            filler = null;
            // Only fill a lost GCD when movement blocks an otherwise legal Midare. Keep all normal GCDs first.
            if (profile.Samurai90 && inMelee && query.ActionQueryProfile == CombatJobModelBridge.PriorityQuery90 &&
                model.BossModWindow is { } samWindow && (samWindow.HasMovementPlan || samWindow.Plan.RecastAware) &&
                SenCount == 3 &&
                actions.Any(a => a.Key == "MIDARE_SETSUGEKKA" && !samWindow.CastFits(a.CastSeconds) &&
                    Admitted(a) && OutputFits(a, model)))
            {
                // Enpi preserves Meikyo stacks and an earned finisher. Never overwrite a Sen.
                var preserveCombo = profile.Meikyo || model.Resource("GEKKO_READY") > 0 || model.Resource("KASHA_READY") > 0;
                var secondStep = model.Resource("SAM_TWO_READY") > 0;
                // Wait out the last fraction of a step if Midare can actually
                // finish at the stop. Enpi would delay it by a whole recast.
                if (preserveCombo && query.Moving && samWindow.HasMovementPlan && samWindow.CastWindowAfterArrival > 0 &&
                    model.Resource("ENHANCED_ENPI") == 0 &&
                    actions.Any(a => a.Key == "MIDARE_SETSUGEKKA" && Admitted(a) &&
                        a.CastSeconds <= samWindow.CastWindowAfterArrival))
                    return true;
                filler = actions.Where(a => a.CastSeconds == 0 && (a.Key == "ENPI" ||
                        !preserveCombo && (secondStep ? a.Key is "JINPU" or "SHIFU" : a.Key == "HAKAZE")))
                    .Where(a => Admitted(a) && OutputFits(a, model))
                    .OrderBy(a => a.Key == "ENPI" && model.Resource("ENHANCED_ENPI") == 0)
                    .ThenBy(a => ranks[a.Key]).FirstOrDefault();
                if (filler != null) return true;
            }
            if (profile.Samurai100 && SenCount == 3)
            {
                // A full gauge can survive an instant combo until the next safe Iaijutsu.
                filler = actions.Where(a => a.Key is "GYOFU" or "JINPU" or "SHIFU" or "GEKKO" or "KASHA" or "YUKIKAZE" or "ENPI")
                    .Where(a => Admitted(a) && OutputFits(a, model))
                    .OrderBy(a => a.Key == "ENPI" && model.Resource("ENHANCED_ENPI") == 0)
                    .ThenBy(a => a.Key == "GYOFU")
                    .ThenBy(a => ranks[a.Key]).FirstOrDefault();
                if (filler != null) return true;
            }
            return false;
        }

        private CombatJobModelAction? ChooseWeave()
        {
            // During a GCD, only spend an instant ability when its animation lock plus a small
            // scheduling margin fits before the next GCD.  Returning null once that budget is
            // exhausted lets the scheduler ask again at the GCD boundary instead of chaining a
            // last ability into the next weapon/spell action.
            // Two confirmed Enpi during a long rotation can leave the next combo finisher
            // blocked by a full Sen gauge. Keep Sen when an actual cast window is near.
            if (profile.Samurai90 && inMelee && !profile.Meikyo && query.ActionQueryProfile == CombatJobModelBridge.PriorityQuery90 &&
                model.BossModWindow is { HasMovementPlan: true, DowntimeIn: > 8 } travel &&
                SenCount == 3 &&
                model.Resource("KENKI") <= 70 && model.Resource("ENHANCED_ENPI") == 0 &&
                model.RepeatedRecently("ENPI", 4.8) &&
                all.Any(a => a.Key == "MIDARE_SETSUGEKKA" && !travel.CastFits(a.CastSeconds) &&
                    travel.CastWindowAfterArrival < a.CastSeconds) &&
                model.Actions(7495).FirstOrDefault(a => a.Key == "HAGAKURE" && a.Ready && a.ComboReady &&
                    a.Kind == "ability" && WeaveFits(gcdRemaining, AbilityLock(a)) && Admitted(a)) is { } hagakure)
                return hagakure;
            var ranked = actions.Where(a => a.Kind == "ability" && WeaveFits(gcdRemaining, AbilityLock(a)) && Accepted(a))
                .OrderByDescending(RaidBuffPriority);
            if (profile.BlackMage100)
                ranked = ranked.ThenByDescending(a => blackMageTravel && a.Key is "TRIPLECAST" or "SWIFTCAST")
                    .ThenByDescending(a => a.Key == "TRANSPOSE");
            if (closingSamuraiWindow)
                ranked = ranked.ThenByDescending(a => a.Key switch
                {
                    "IKISHOTEN" when model.Resource("KENKI") <= 50 && targetWindow > gcdRemaining + 2 => 3,
                    "HISSATSU_SENEI" => 2,
                    "IKISHOTEN" when model.Resource("KENKI") < 25 => 1,
                    _ => 0
                });
            if (profile.Samurai100)
                ranked = ranked.ThenByDescending(a => a.Key switch { "HISSATSU_SENEI" => 2, "ZANSHIN" => 1, _ => 0 });
            if (profile.Machinist)
                ranked = ranked.ThenByDescending(a => profile.FinalWildfire && (a.ResolvedKey ?? a.Key) == "DETONATOR")
                    .ThenByDescending(a => a.Key == "WILDFIRE" && a.ResolvedKey is null or "WILDFIRE" &&
                        (query.TargetLifetime is > 0 and < 15 || model.Resource("HYPERCHARGED") > 0 || model.Resource("HEAT_GAUGE") >= 50))
                    .ThenByDescending(a => profile.FinishQueen && (a.ResolvedKey ?? a.Key) == "QUEEN_OVERDRIVE")
                    .ThenByDescending(a => a.Key == "BARREL_STABILIZER" && model.Resource("HYPERCHARGED") == 0);
            if (query.Job == "BRD") ranked = ranked.ThenByDescending(BardRecoveryPriority);
            if (profile.GarudaFavor) ranked = ranked.ThenByDescending(a => a.Key == "SWIFTCAST");
            if (profile.Summoner90 || profile.Summoner100)
                ranked = ranked.ThenByDescending(a => a.Key is "ENKINDLE_SOLAR_BAHAMUT" or "ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX");
            return FirstRanked(ranked);
        }
    }
}
