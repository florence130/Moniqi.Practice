#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public static partial class CombatJobActionPolicy
{
    private readonly record struct RotationQuery(string Job, bool ShortCircuitAdmission, string? ActionQueryProfile,
        bool GcdAware, bool Moving, bool BardRecoveryWeave, double? TargetLifetime, double? SecondTargetIn,
        (float Left, float UntilNext)? PartyBurst, double? EnrageReleaseIn, double? StationaryCastWindow);

    // Resolve sync, job traits and movement once. Candidates within a decision see the same profile.
    private readonly struct RotationProfile
    {
        internal readonly int Level;
        internal readonly bool Summoner100;
        internal readonly bool Dragoon100;
        internal readonly bool Summoner90;
        internal readonly bool GarudaFavor;
        internal readonly bool RedMageShared;
        internal readonly bool BlackMage100;
        internal readonly bool Synced80;
        internal readonly bool BlackMage80;
        internal readonly bool CleaveFire;
        internal readonly bool CleaveFoul;
        internal readonly bool CleaveThunder;
        internal readonly bool LastFireGcd;
        internal readonly bool FinalBlackMageCast;
        internal readonly bool Machinist;
        internal readonly bool FinishQueen;
        internal readonly bool FinalWildfire;
        internal readonly bool Pct100;
        internal readonly bool PctCanvas;
        internal readonly bool PctTravel;
        internal readonly bool Inspire;
        internal readonly bool PctInBurst;
        internal readonly bool Monk90;
        internal readonly bool Monk100;
        internal readonly int MonkForm;
        internal readonly bool MaintainReaperMark;
        internal readonly bool Viper;
        internal readonly bool Viper100;
        internal readonly bool CoilsFull;
        internal readonly bool MissingViperHaste;
        internal readonly bool EstablishViperBuffs;
        internal readonly bool ViperReach;
        internal readonly bool ScholarMovement;
        internal readonly bool Samurai90;
        internal readonly bool Samurai100;
        internal readonly bool Samurai;
        internal readonly bool Meikyo;
        internal readonly bool RedMageDive;
        internal readonly bool CheckReach;

        internal RotationProfile(in RotationQuery query, CombatJobModelBridge model, Func<uint, bool>? hitsTwoOriginals)
        {
            Level = model.Snapshot.GetProperty("level").GetInt32();
            Summoner100 = query.GcdAware && model.JobRotationProfile == CombatJobActionPolicy.Summoner100;
            Dragoon100 = query.GcdAware && model.JobRotationProfile == CombatJobActionPolicy.Dragoon100;
            Summoner90 = query.GcdAware && query.Job == "SMN" && Level == 90;
            GarudaFavor = (Summoner90 || Summoner100) && model.Resource("GARUDAS_FAVOR") > 0;
            RedMageShared = query.GcdAware && query.Job == "RDM";
            BlackMage100 = query.GcdAware && model.JobRotationProfile == CombatJobActionPolicy.BlackMage100;
            Synced80 = query.GcdAware && Level == 80 && model.NumericProfileId == CombatHitSettlement.Level80;
            BlackMage80 = Synced80 && query.Job == "BLM";
            CleaveFire = BlackMage100 && hitsTwoOriginals?.Invoke(162) == true;
            CleaveFoul = BlackMage100 && hitsTwoOriginals?.Invoke(7422) == true;
            CleaveThunder = BlackMage100 && hitsTwoOriginals?.Invoke(36987) == true;
            // At level 100 Despair is an instant. Spend the last affordable fire GCD before the target disappears.
            LastFireGcd = BlackMage100 && query.TargetLifetime is > .56 and <= 3 && model.Resource("ASTRAL_FIRE") == 3;
            // While the final cast is visible, instant fire spells also open a weave for the last Amplifier.
            FinalBlackMageCast = BlackMage100 && query.EnrageReleaseIn > GcdRemaining(model) + DefaultAbilityLock;
            Machinist = query.GcdAware && model.JobRotationProfile == Machinist100;
            // Overdrive starts Pile Bunker on the next tick, including the gap after the third punch.
            FinishQueen = Machinist && query.EnrageReleaseIn is > 0 and <= 4 && model.Resource("QUEEN_FINISHERS") == 2;
            FinalWildfire = Machinist && query.TargetLifetime is > 0 and <= 1.5 && model.Resource("WILDFIRE_HITS") > 0;
            Pct100 = query.GcdAware && model.JobRotationProfile == Pictomancer100;
            PctCanvas = Pct100 || query.GcdAware && query.Job == "PCT" && (Level == 90 || Synced80);
            PctTravel = PctCanvas && model.BossModWindow?.Plan.LongTravel == true;
            Inspire = PctCanvas && model.Resource("HYPERPHANTASIA") > 0 && model.Snapshot.GetProperty("resources").EnumerateArray()
                .Any(r => r.GetProperty("key").ValueEquals("INSPIRATION") && r.GetProperty("enabled").GetBoolean() && r.GetProperty("value").GetInt32() > 0);
            PctInBurst = PctCanvas && (model.Resource("STARRY_MUSE") > 0 || query.PartyBurst is { Left: > 3 } || (model.BossModWindow?.RaidBuffsLeft ?? 0) > 3);
            Monk90 = query.GcdAware && query.Job == "MNK" && Level == 90;
            Monk100 = query.GcdAware && model.JobRotationProfile == CombatJobActionPolicy.Monk100;
            MonkForm = (Monk90 || Monk100) && model.Resource("PERFECT_BALANCE") > 0
                ? NextMonkBlitzForm(model.Resource("LUNAR_NADI") > 0, model.Resource("SOLAR_NADI") > 0,
                    (int)model.Resource("BEAST_CHAKRA_1"), (int)model.Resource("BEAST_CHAKRA_2")) : 0;
            var reaper100 = query.GcdAware && model.JobRotationProfile == CombatReaperActionPolicy.Level100;
            MaintainReaperMark = query.GcdAware && query.Job == "RPR" && (reaper100 || Level == 90 || Synced80);
            Viper = query.Job == "VPR";
            Viper100 = Viper && Level >= 100;
            CoilsFull = Viper && Level >= 82 && model.Resource("RATTLING_COIL") >= (Viper100 ? 3 : 2);
            MissingViperHaste = Viper && model.Resource("SWIFTSCALED") == 0;
            EstablishViperBuffs = Viper && (MissingViperHaste || model.Resource("HUNTERS_INSTINCT") == 0);
            ViperReach = Viper && (query.GcdAware || Viper100);
            ScholarMovement = query.GcdAware && query.Job == "SCH" && Level is 80 or 90 &&
                (model.BossModWindow?.HasMovementPlan == true || model.BossModWindow?.Plan.SustainedCombat == true);
            Samurai90 = query.GcdAware && query.Job == "SAM" && Level == 90;
            Samurai100 = query.GcdAware && model.JobRotationProfile == CombatJobActionPolicy.Samurai100;
            Samurai = Samurai90 || Samurai100 || Synced80 && query.Job == "SAM";
            Meikyo = Samurai && model.Resource("MEIKYO_SHISUI") > 0;
            RedMageDive = RedMageShared && model.BossModWindow?.Plan.RepeatedMovement == true && Level == 90;
            CheckReach = Samurai || ViperReach || MaintainReaperMark || RedMageShared;
        }
    }

    private sealed partial class ActionSelection
    {
        private string[] BuildPriority(IReadOnlyList<string>? priorityOverride)
        {
            var order = (priorityOverride ?? Priority(query.Job)).ToArray();
            if (profile.Summoner100) order = ["SEARING_LIGHT", "SEARING_FLASH", "ENERGY_DRAIN", "NECROTIZE",
                "ENKINDLE_SOLAR_BAHAMUT", "SUNFLARE", "ENKINDLE_BAHAMUT", "DEATHFLARE", "ENKINDLE_PHOENIX",
                "MOUNTAIN_BUSTER", "SUMMON_SOLAR_BAHAMUT", "SUMMON_BAHAMUT", "SUMMON_PHOENIX", "UMBRAL_IMPULSE",
                "ASTRAL_IMPULSE", "FOUNTAIN_OF_FIRE", "CRIMSON_STRIKE", "CRIMSON_CYCLONE", "SLIPSTREAM",
                "RUBY_RITE", "TOPAZ_RITE", "EMERALD_RITE", "SUMMON_TITAN_II", "SUMMON_IFRIT_II", "SUMMON_GARUDA_II", "RUIN_IV", "RUIN_III"];
            if (profile.Dragoon100) order = ["STARCROSS", "RISE_OF_THE_DRAGON", ..order, "LANCE_BARRAGE", "SPIRAL_BLOW"];
            if (profile.GarudaFavor && model.Resource("SWIFTCAST") == 0)
                order = [..order, "SWIFTCAST"];
            if (profile.RedMageShared)
                order = profile.Level >= 100
                    ? ["PREFULGENCE", "VICE_OF_THORNS", "EMBOLDEN", "MANAFICATION", "FLECHE", "CONTRE_SIXTE", "ACCELERATION", "SWIFTCAST",
                       "ENGAGEMENT", "CORPS_A_CORPS", "RESOLUTION", "SCORCH", "VERHOLY", "VERFLARE", "ENCHANTED_REDOUBLEMENT",
                       "ENCHANTED_ZWERCHHAU", "ENCHANTED_RIPOSTE", "VERAERO_III", "VERTHUNDER_III", "GRAND_IMPACT", "VERSTONE", "VERFIRE", "JOLT_III", "JOLT_II"]
                    : [..order, "ACCELERATION", "SWIFTCAST"];
            if (profile.BlackMage80)
                order = ["MANAFONT", "LEY_LINES", "TRIPLECAST", "SWIFTCAST", "THUNDER_III", "XENOGLOSSY",
                    "DESPAIR", "FIRE_IV", "BLIZZARD_IV", "FIRE_III", "BLIZZARD_III", "BLIZZARD"];
            if (profile.BlackMage100) order = ["TRANSPOSE", "LEY_LINES", "MANAFONT", "AMPLIFIER", "TRIPLECAST", "SWIFTCAST", "HIGH_THUNDER", "FLARE_STAR",
                "XENOGLOSSY", "PARADOX", "DESPAIR", "FIRE_IV", "BLIZZARD_IV", "FIRE_III", "BLIZZARD_III"];
            if (profile.CleaveFire || profile.CleaveFoul || profile.CleaveThunder) order = [..order, "FLARE", "FOUL", "HIGH_THUNDER_II"];
            if (profile.Machinist) order = ["EXCAVATOR", "FULL_METAL_FIELD", "QUEEN_OVERDRIVE", ..order];
            if (profile.FinalWildfire) order = ["DETONATOR", ..order];
            if (profile.PctCanvas) order = [..order, "HAMMER_MOTIF", "POM_MOTIF", "WING_MOTIF", "STARRY_SKY_MOTIF"];
            if (profile.Pct100) order = ["STAR_PRISM", "RAINBOW_DRIP", "RETRIBUTION_OF_THE_MADEEN", "MOG_OF_THE_AGES", "CLAWED_MUSE", "FANGED_MUSE", ..order, "CLAW_MOTIF", "MAW_MOTIF"];
            if (profile.PctTravel && query.Moving && model.Resource("SWIFTCAST") == 0) order = [..order, "SWIFTCAST"];
            if (profile.Monk100) order = ["FIRES_REPLY", "WINDS_REPLY", "ELIXIR_BURST", ..order, "RIDDLE_OF_WIND", "LEAPING_OPO", "RISING_RAPTOR", "POUNCING_COEURL"];
            if (model.JobRotationProfile == Warrior100) order = ["PRIMAL_WRATH", "PRIMAL_RUINATION", ..order];
            if (model.JobRotationProfile == Gunbreaker100) order = ["LION_HEART", "NOBLE_BLOOD", "REIGN_OF_BEASTS", ..order];
            if (model.JobRotationProfile == Sage100) order = ["EUKRASIAN_DOSIS_III", "EUKRASIA", "PSYCHE", ..order];
            if (profile.Synced80 && query.Job == "SGE") order = ["EUKRASIAN_DOSIS_II", "EUKRASIA", ..order];
            if (model.JobRotationProfile == Astrologian100) order = ["THE_BALANCE", "THE_SPEAR", ..order];
            if (profile.MaintainReaperMark)
                order = ["PERFECTIO", "SACRIFICIUM", "EXECUTIONERS_GIBBET", "EXECUTIONERS_GALLOWS", ..order,
                    "UNVEILED_GIBBET", "UNVEILED_GALLOWS", "HARVEST_MOON", "HARPE"];
            if (query.GcdAware && query.Job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN" or "RDM" or "PCT") &&
                (profile.Level >= 100 || model.BossModWindow?.Plan.SustainedCombat == true) &&
                model.Resource("MANA") < 6000)
                order = [..order, "LUCID_DREAMING"];
            if (profile.Viper && profile.Level >= 75) order = ["TWINFANG_BITE", "TWINBLOOD_BITE", ..order];
            if (profile.Viper && profile.Level >= 90) order = ["FIRST_GENERATION", "SECOND_GENERATION", "THIRD_GENERATION", "FOURTH_GENERATION", ..order];
            if (profile.Viper && profile.Level >= 92) order = ["UNCOILED_TWINFANG", "UNCOILED_TWINBLOOD", ..order];
            if (profile.Viper && profile.Level >= 96) order = ["OUROBOROS", ..order];
            if (profile.Viper && profile.Level >= 15) order = [..order, "WRITHING_SNAP"];
            if (profile.Viper100) order = ["FIRST_LEGACY", "SECOND_LEGACY", "THIRD_LEGACY", "FOURTH_LEGACY", ..order];
            if (profile.Monk90) order = [..order, "RIDDLE_OF_WIND"];
            if (profile.ScholarMovement)
                order = [..order, "RUIN_II"];
            if (profile.Samurai100) order = ["ZANSHIN", "TENDO_KAESHI_SETSUGEKKA", "TENDO_SETSUGEKKA", ..order, "GYOFU"];
            if (profile.Samurai100 && query.EnrageReleaseIn > 0)
                order = ["TENDO_KAESHI_GOKEN", "KAESHI_GOKEN", "TENDO_GOKEN", "TENKA_GOKEN", ..order];
            if (profile.Samurai) order = ["SHOHA", ..order];
            if (profile.Samurai) order = [..order, "ENPI"];
            // During a dive route, prepare a real instant cast when movement prevents the next hardcast.
            if (profile.RedMageDive && query.Moving && !CombatRedMageActionPolicy.HasInstantSpellGrant(model))
                order = ["ACCELERATION", ..order];
            return order.Distinct(StringComparer.Ordinal).ToArray();
        }

        private Dictionary<string, int> BuildRanks(string[] order)
        {
            var result = order.Select((key, index) => (key, index))
                .ToDictionary(entry => entry.key, entry => entry.index, StringComparer.Ordinal);
            if (profile.RedMageShared && CombatRedMageActionPolicy.ChooseWhiteLongSpell(
                model.Resource("WHITE_MANA"), model.Resource("BLACK_MANA"),
                model.Resource("VERSTONE_READY") > 0, model.Resource("VERFIRE_READY") > 0))
            {
                Swap("VERTHUNDER_III", "VERAERO_III");
                Swap("VERFLARE", "VERHOLY");
            }

            // Level sync is resolved before hotbar aliases. An explicit hotbar priority always wins.
            if (profile.Synced80)
                foreach (var row in all)
                    if (row.LevelResolvedKey is { } tier && tier != row.Key) Inherit(row.Key, tier);
            foreach (var row in all)
                if (row.HotbarEntry && row.ResolvedKey is { } resolved && !order.Contains(resolved))
                    Inherit(row.Key, resolved);
            return result;

            void Swap(string left, string right)
            {
                if (result.TryGetValue(left, out var a) && result.TryGetValue(right, out var b))
                    (result[left], result[right]) = (b, a);
            }

            void Inherit(string source, string resolved)
            {
                if (result.TryGetValue(source, out var rank))
                    result[resolved] = Math.Min(rank, result.GetValueOrDefault(resolved, int.MaxValue));
            }
        }
    }
}
