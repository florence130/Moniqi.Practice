#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Implementations;

// One model snapshot per write. All jobs share the same resource bounds and timer semantics.
internal readonly unsafe struct SourceGaugeProjection
{
    private readonly JsonElement snapshot;
    private readonly Dictionary<string, JsonElement> resources;

    internal SourceGaugeProjection(JsonElement snapshot)
    {
        this.snapshot = snapshot;
        resources = snapshot.GetProperty("resources").EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!, r => r);
    }

    private static bool Enabled(JsonElement resource) => !resource.TryGetProperty("enabled", out var enabled) || enabled.GetBoolean();

    private int Value(string key, int maximum = 255, bool optional = false)
    {
        if (!resources.TryGetValue(key, out var resource))
            return optional ? 0 : throw new InvalidOperationException("Source gauge resource is missing: " + key);
        if (!Enabled(resource)) return 0;
        var value = resource.GetProperty("value").GetDouble();
        if (!double.IsFinite(value) || value < 0 || value > maximum) throw new InvalidOperationException("Invalid source gauge value: " + key);
        return (int)Math.Floor(value);
    }

    private int Optional(string key, int maximum = 255) => Value(key, maximum, optional: true);

    private int Milliseconds(string key, string field = "remaining")
    {
        if (!resources.TryGetValue(key, out var resource) || !resource.TryGetProperty(field, out var time) || time.ValueKind == JsonValueKind.Null) return 0;
        var seconds = time.GetDouble();
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > 65.535) throw new InvalidOperationException("Invalid source gauge timer: " + key);
        return (int)Math.Floor(seconds * 1000);
    }

    // A pending event alone is not an active status. Refill clocks and DRG life
    // have separate contracts and may tick even when the displayed amount is zero.
    private int ActiveMilliseconds(string key, int maximum = 1) => Value(key, maximum) > 0 ? Milliseconds(key) : 0;

    private short SummonMilliseconds(int duration)
    {
        if (!snapshot.TryGetProperty("summonTimeRemaining", out var remaining)) return 0;
        var seconds = remaining.GetDouble();
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > duration + 1e-6)
            throw new InvalidOperationException("Invalid source summon timer.");
        return checked((short)Math.Floor(seconds * 1000));
    }

    private int ElapsedMilliseconds(string timer, string amount, int maximum)
    {
        if (Value(amount, maximum) == maximum || !resources.TryGetValue(timer, out var resource) ||
            !resource.TryGetProperty("remaining", out var remaining) || remaining.ValueKind == JsonValueKind.Null ||
            !resource.TryGetProperty("timerDuration", out var duration) || duration.ValueKind == JsonValueKind.Null) return 0;
        var total = duration.GetDouble();
        var left = remaining.GetDouble();
        if (!double.IsFinite(total) || !double.IsFinite(left) || total < 0 || total > 32.767 || left < 0 || left > total)
            throw new InvalidOperationException("Invalid source gauge fill timer: " + timer);
        return (int)Math.Floor((total - left) * 1000);
    }

    internal void Write(JobGaugeManager* gauge, uint jobId, int level, bool enhancedDragoonState,
        string? localGaugeProfile, bool samuraiFollowUps, byte? returnPet)
    {
        switch (jobId)
        {
            case 19: WritePaladin(gauge); break;
            case 21: WriteWarrior(gauge); break;
            case 32: WriteDarkKnight(gauge, level); break;
            case 37: WriteGunbreaker(gauge, localGaugeProfile != null); break;
            case 24: WriteWhiteMage(gauge); break;
            case 28: WriteScholar(gauge); break;
            case 33: WriteAstrologian(gauge); break;
            case 40: WriteSage(gauge); break;
            case 20: WriteMonk(gauge); break;
            case 22: WriteDragoon(gauge, enhancedDragoonState); break;
            case 30: WriteNinja(gauge); break;
            case 34: WriteSamurai(gauge, localGaugeProfile == CombatJobActionPolicy.Samurai100, samuraiFollowUps); break;
            case 39: WriteReaper(gauge); break;
            case 41: WriteViper(gauge); break;
            case 23: WriteBard(gauge, level); break;
            case 31: WriteMachinist(gauge); break;
            case 38: WriteDancer(gauge); break;
            case 25: WriteBlackMage(gauge); break;
            case 27: WriteSummoner(gauge, localGaugeProfile != null, returnPet); break;
            case 35: WriteRedMage(gauge); break;
            case 42: WritePictomancer(gauge); break;
        }
    }

    private void WritePaladin(JobGaugeManager* gauge)
    {
        gauge->Paladin.OathGauge = (byte)Value("OATH_GAUGE", 100);
        gauge->Paladin.ConfiteorComboStep = (byte)Value("PLD_CONFITEOR_COMBO_TRACKER", 3);
        gauge->Paladin.ConfiteorComboTimer = gauge->Paladin.ConfiteorComboStep > 0
            ? (ushort)Milliseconds("PLD_CONFITEOR_COMBO_TRACKER") : (ushort)0;
    }

    private void WriteWarrior(JobGaugeManager* gauge)
    {
        gauge->Warrior.BeastGauge = (byte)Value("BEAST_GAUGE", 100);
    }

    private void WriteDarkKnight(JobGaugeManager* gauge, int level)
    {
        gauge->DarkKnight.Blood = (byte)Value("BLOOD_GAUGE", 100);
        gauge->DarkKnight.DarkArtsState = (byte)Value("DARK_ARTS", 1);
        gauge->DarkKnight.DarksideTimer = (ushort)ActiveMilliseconds("DARKSIDE");
        gauge->DarkKnight.ShadowTimer = (ushort)SummonMilliseconds(22);
        // The combo tracker outlives the shorter permission to use its next step.
        gauge->DarkKnight.DeliriumStep = level == 100 && Value("DELIRIUM", 3) > 0
            ? (ushort)Value("DRK_DELIRIUM_COMBO_TRACKER", 2) : (ushort)0;
    }

    private void WriteGunbreaker(JobGaugeManager* gauge, bool hasReign)
    {
        gauge->Gunbreaker.Ammo = (byte)Value("POWDER_GAUGE", 3);
        var reign = hasReign ? Value("GNB_REIGN_COMBO_TRACKER", 2) : 0;
        var route = reign > 0 ? "GNB_REIGN_COMBO_TRACKER" : "GNB_GNASHING_COMBO_TRACKER";
        gauge->Gunbreaker.AmmoComboStep = (byte)(reign > 0 ? 2 + reign : Value(route, 2));
        gauge->Gunbreaker.MaxTimerDuration = gauge->Gunbreaker.AmmoComboStep > 0
            ? checked((short)Milliseconds(route, "timerDuration")) : (short)0;
    }

    private void WriteWhiteMage(JobGaugeManager* gauge)
    {
        gauge->WhiteMage.Lily = (byte)Value("LILLIES", 3);
        gauge->WhiteMage.BloodLily = (byte)Value("BLOOD_LILY", 3);
        gauge->WhiteMage.LilyTimer = (short)ElapsedMilliseconds("LILY_TIMER","LILLIES", 3);
    }

    private void WriteScholar(JobGaugeManager* gauge)
    {
        gauge->Scholar.Aetherflow = (byte)Value("AETHERFLOW", 3);
        gauge->Scholar.FairyGauge = (byte)Value("FAERIE_GAUGE", 100);
        gauge->Scholar.SeraphTimer = (short)Math.Min(short.MaxValue, ActiveMilliseconds("SERAPH_SUMMON_TIMER"));
    }

    private void WriteAstrologian(JobGaugeManager* gauge)
    {
        bool astral = Value("NEXT_DRAW", 1) == 0;
        var first = Card("ARCANA_1", astral, AstrologianCard.Balance, AstrologianCard.Spear);
        var second = Card("ARCANA_2", astral, AstrologianCard.Arrow, AstrologianCard.Bole);
        var third = Card("ARCANA_3", astral, AstrologianCard.Spire, AstrologianCard.Ewer);
        var minor = Card("MINOR_ARCANA", astral, AstrologianCard.Lord, AstrologianCard.Lady);
        gauge->Astrologian.Cards = unchecked((short)((int)first | (int)second << 4 | (int)third << 8 | (int)minor << 12));
        gauge->Astrologian.CurrentDraw = astral ? AstrologianDraw.Umbral : AstrologianDraw.Astral;
    }

    private AstrologianCard Card(string key, bool astral, AstrologianCard day, AstrologianCard night)
    {
        if (Value(key, 1) == 0) return AstrologianCard.None;
        return astral ? day : night;
    }

    private void WriteSage(JobGaugeManager* gauge)
    {
        gauge->Sage.Addersgall = (byte)Value("ADDERSGALL", 3);
        gauge->Sage.Addersting = (byte)Value("ADDERSTING", 3);
        gauge->Sage.AddersgallTimer = (short)ElapsedMilliseconds("ADDERSGALL","ADDERSGALL", 3);
        gauge->Sage.Eukrasia = (byte)Value("EUKRASIA", 1);
    }

    private void WriteMonk(JobGaugeManager* gauge)
    {
        gauge->Monk.Chakra = (byte)Value("CHAKRA", 10);
        gauge->Monk.BeastChakra1 = (BeastChakraType)Value("BEAST_CHAKRA_1", 3);
        gauge->Monk.BeastChakra2 = (BeastChakraType)Value("BEAST_CHAKRA_2", 3);
        gauge->Monk.BeastChakra3 = (BeastChakraType)Value("BEAST_CHAKRA_3", 3);
        gauge->Monk.Nadi = (Value("LUNAR_NADI", 1) != 0 ? NadiFlags.Lunar : 0) | (Value("SOLAR_NADI", 1) != 0 ? NadiFlags.Solar : 0);
        // The three packed pairs hold Fury, independent of the ordered Blitz slots.
        gauge->Monk.OpoOpoStacks = Value("OPO_OPOS_FURY", 1);
        gauge->Monk.RaptorStacks = Value("RAPTORS_FURY", 1);
        gauge->Monk.CoeurlStacks = Value("COEURLS_FURY", 2);
        gauge->Monk.BlitzTimeRemaining = gauge->Monk.BeastChakra3 != BeastChakraType.None
            ? (ushort)Milliseconds("BEAST_CHAKRA_3") : (ushort)0;
    }

    private void WriteDragoon(JobGaugeManager* gauge, bool enhancedDragoonState)
    {
        gauge->Dragoon.FirstmindsFocusCount = (byte)Value("FIRSTMINDS_FOCUS", 2);
        gauge->Dragoon.LotdTimer = (short)Math.Min(short.MaxValue,Milliseconds("LIFE_OF_THE_DRAGON"));
        gauge->Dragoon.LotdState = (byte)(Value("LIFE_OF_THE_DRAGON", 1) * (enhancedDragoonState ? 2 : 1));
    }

    private void WriteNinja(JobGaugeManager* gauge)
    {
        gauge->Ninja.Ninki = (byte)Value("NINKI", 100);
        gauge->Ninja.Kazematoi = (byte)Value("KAZEMATOI", 5);
    }

    private void WriteSamurai(JobGaugeManager* gauge, bool fullProfile, bool samuraiFollowUps)
    {
        gauge->Samurai.Kenki = (byte)Value("KENKI", 100);
        gauge->Samurai.MeditationStacks = (byte)Value("MEDITATION", 3);
        if (fullProfile || samuraiFollowUps)
            gauge->Samurai.Kaeshi = SamuraiReturn(fullProfile);
        gauge->Samurai.SenFlags = (Value("SETSU", 1)>0 ? SenFlags.Setsu : 0) | (Value("GETSU", 1)>0 ? SenFlags.Getsu : 0) | (Value("KA_SEN", 1)>0 ? SenFlags.Ka : 0);
    }

    private KaeshiAction SamuraiReturn(bool fullProfile)
    {
        if (Value("KAESHI_OGI_READY", 1) > 0) return KaeshiAction.Namikiri;
        // Older synchronized snapshots can omit the two Tsubame resources.
        var ready = Value("TSUBAME_GAESHI_READY", 1, optional: !fullProfile);
        var tracker = Value("KAESHI_TRACKER", 4, optional: !fullProfile);
        return (ready, tracker) switch
        {
            (1, 1 or 2) => KaeshiAction.Goken,
            (1, 3 or 4) => KaeshiAction.Setsugekka,
            _ => default
        };
    }

    private void WriteReaper(JobGaugeManager* gauge)
    {
        gauge->Reaper.Soul = (byte)Value("SOUL", 100);
        gauge->Reaper.Shroud = (byte)Value("SHROUD", 100);
        // Communio and timeout can leave unspent stacks in the source after Enshroud ends.
        var enshroud = ActiveMilliseconds("ENSHROUDED");
        var lemure = Value("LEMURE_SHROUD", 5);
        var voidShroud = Value("VOID_SHROUD", 5);
        gauge->Reaper.EnshroudedTimeRemaining = (ushort)enshroud;
        gauge->Reaper.LemureShroud = (byte)(enshroud > 0 ? lemure : 0);
        gauge->Reaper.VoidShroud = (byte)(enshroud > 0 ? voidShroud : 0);
    }

    private void WriteViper(JobGaugeManager* gauge)
    {
        gauge->Viper.RattlingCoilStacks = (byte)Value("RATTLING_COIL", 3);
        gauge->Viper.SerpentOffering = (byte)Value("SERPENT_OFFERINGS", 100);
        var reawakened = ActiveMilliseconds("REAWAKENED");
        var tribute = Value("ANGUINE_TRIBUTE", 5);
        gauge->Viper.AnguineTribute = (byte)(reawakened > 0 ? tribute : 0);
        gauge->Viper.ReawakenedTimer = (ushort)reawakened;
        var tail = ViperTail();
        gauge->Viper.SerpentComboState = (byte)((gauge->Viper.SerpentComboState & 3) | ((int)tail << 2));
        var hunterCoil = Value("HUNTERS_COIL_READY", 1) > 0;
        var swiftCoil = Value("SWIFTSKINS_COIL_READY", 1) > 0;
        var hunterDen = Value("HUNTERS_DEN_READY", 1) > 0;
        var swiftDen = Value("SWIFTSKINS_DEN_READY", 1) > 0;
        gauge->Viper.DreadCombo = (hunterCoil, swiftCoil, hunterDen, swiftDen) switch
        {
            (true, true, _, _) => DreadCombo.Dreadwinder,
            (true, false, _, _) => DreadCombo.SwiftskinsCoil,
            (false, true, _, _) => DreadCombo.HuntersCoil,
            (_, _, true, true) => DreadCombo.PitOfDread,
            (_, _, true, false) => DreadCombo.SwiftskinsDen,
            (_, _, false, true) => DreadCombo.HuntersDen,
            _ when Value("COIL_OGCD_READY", 2) is var coil and > 0 =>
                (Value("HUNTERS_VENOM", 1) > 0) == (coil == 2) ? DreadCombo.HuntersCoil : DreadCombo.SwiftskinsCoil,
            _ when Value("DEN_OGCD_READY", 2) is var den and > 0 =>
                (Value("FELLHUNTERS_VENOM", 1) > 0) == (den == 2) ? DreadCombo.HuntersDen : DreadCombo.SwiftskinsDen,
            _ => 0
        };
    }

    private SerpentCombo ViperTail()
    {
        int legacy = Value("LEGACY_READY", 4);
        if (legacy > 0) return (SerpentCombo)((int)SerpentCombo.FirstLegacy + legacy - 1);
        if (Value("DEATH_RATTLE_READY", 1) > 0) return SerpentCombo.DeathRattle;
        if (Value("LAST_LASH_READY", 1) > 0) return SerpentCombo.LastLash;
        if (Optional("COIL_OGCD_READY", 2) > 0) return (SerpentCombo)7;
        if (Optional("DEN_OGCD_READY", 2) > 0) return (SerpentCombo)8;
        return Optional("UNCOILED_OGCD_READY", 2) > 0 ? (SerpentCombo)9 : 0;
    }

    private void WriteBard(JobGaugeManager* gauge, int level)
    {
        gauge->Bard.SoulVoice = (byte)Value("SOUL_VOICE", 100);
        var minuet = ActiveMilliseconds("WANDERERS_MINUET");
        var ballad = ActiveMilliseconds("MAGES_BALLAD");
        var paeon = ActiveMilliseconds("ARMYS_PAEON");
        var (song, songTime, repertoire) = minuet > 0 ? (SongFlags.WanderersMinuet, minuet, Value("PITCH_PERFECT", 3)) :
            ballad > 0 ? (SongFlags.MagesBallad, ballad, 0) :
            paeon > 0 ? (SongFlags.ArmysPaeon, paeon, Value("REPERTOIRE", 4)) : (SongFlags.None, 0, 0);
        gauge->Bard.SongFlags = song | (Value("WANDERERS_CODA", 1) > 0 ? SongFlags.WanderersMinuetCoda : 0) |
            (Value("MAGES_CODA", 1) > 0 ? SongFlags.MagesBalladCoda : 0) | (Value("ARMYS_CODA", 1) > 0 ? SongFlags.ArmysPaeonCoda : 0);
        gauge->Bard.Repertoire = (byte)repertoire;
        gauge->Bard.SongTimer = (ushort)songTime;
        // RADIANT_CODA caches the spent count even after Finale and Encore have expired.
        var finale = Optional("RADIANT_FINALE", 1) > 0 && Milliseconds("RADIANT_FINALE") > 0;
        var encore = level == 100 && Optional("RADIANT_ENCORE_READY", 1) > 0 && Milliseconds("RADIANT_ENCORE_READY") > 0;
        gauge->Bard.RadiantFinaleCoda = (byte)(finale || encore ? Value("RADIANT_CODA", 3) : 0);
    }

    private void WriteMachinist(JobGaugeManager* gauge)
    {
        gauge->Machinist.Heat = (byte)Value("HEAT_GAUGE", 100);
        gauge->Machinist.Battery = (byte)Value("BATTERY_GAUGE", 100);
        var overheat = ActiveMilliseconds("OVERHEATED", 5);
        var summon = Value("QUEEN", 7) > 0 ? SummonMilliseconds(12) : (short)0;
        var queen = summon > 0;
        gauge->Machinist.OverheatTimeRemaining = checked((short)overheat);
        gauge->Machinist.SummonTimeRemaining = summon;
        gauge->Machinist.LastSummonBatteryPower = (byte)(queen && Value("QUEEN_FINISHERS", 2) > 0
            ? 50 + Value("BATTERY_BONUS", 50) : 0);
        gauge->Machinist.TimerActive = (byte)((gauge->Machinist.TimerActive & ~3) | (overheat > 0 ? 1 : 0) | (queen ? 2 : 0));
    }

    private void WriteDancer(JobGaugeManager* gauge)
    {
        gauge->Dancer.Feathers = (byte)Value("FEATHER_GAUGE", 4);
        gauge->Dancer.Esprit = (byte)Value("ESPRIT_GAUGE", 100);
        var steps = Value("TECHNICAL_STEP", 1)>0 ? 4 : Value("STANDARD_STEP", 1)>0 ? 2 : 0;
        gauge->Dancer.StepIndex = (byte)(steps==4 ? Value("TECHNICAL_DANCE", 4) : steps==2 ? Value("STANDARD_DANCE", 2) : 0);
        for(var i=0;i<4;i++) gauge->Dancer.DanceSteps[i] = i<steps ? (byte)((int)DanceStep.Emboite+i) : (byte)DanceStep.Finish;
    }

    private void WriteBlackMage(JobGaugeManager* gauge)
    {
        gauge->BlackMage.ElementStance = (sbyte)(Value("ASTRAL_FIRE", 3)-Value("UMBRAL_ICE", 3));
        gauge->BlackMage.UmbralHearts = (byte)Value("UMBRAL_HEART", 3);
        gauge->BlackMage.PolyglotStacks = (byte)Value("POLYGLOT", 3);
        gauge->BlackMage.EnochianActive = Value("ENOCHIAN", 1)>0;
        gauge->BlackMage.ParadoxActive = Value("PARADOX", 1)>0;
        gauge->BlackMage.AstralSoulStacks = Value("ASTRAL_SOUL", 6);
        // POLYGLOT schedules a recurring tick even before Enochian starts.
        gauge->BlackMage.EnochianTimer = gauge->BlackMage.EnochianActive && Enabled(resources["POLYGLOT"])
            ? (short)Math.Min(short.MaxValue, Milliseconds("POLYGLOT")) : (short)0;
    }

    private void WriteSummoner(JobGaugeManager* gauge, bool solarCycle, byte? returnPet)
    {
        if (returnPet.HasValue) gauge->Summoner.ReturnSummon = returnPet.Value;
        var flow = Value("AETHERFLOW", 2);
        var cycle = Optional("NEXT_DEMI_CYCLE", 3);
        var primed = !solarCycle ? (cycle % 2 == 1 ? AetherFlags.PhoenixPrimed : 0) : cycle switch
        {
            0 => AetherFlags.SolarBahamutFirstPrimed,
            1 => AetherFlags.None,
            2 => AetherFlags.SolarBahamutSecondPrimed,
            _ => AetherFlags.PhoenixPrimed,
        };
        gauge->Summoner.AetherFlags = (flow>=1 ? AetherFlags.Aetherflow1 : 0) | (flow>=2 ? AetherFlags.Aetherflow2 : 0) |
            (Value("RUBY_ARCANUM", 1)>0 ? AetherFlags.IfritReady : 0) | (Value("TOPAZ_ARCANUM", 1)>0 ? AetherFlags.TitanReady : 0) |
            (Value("EMERALD_ARCANUM", 1)>0 ? AetherFlags.GarudaReady : 0) | primed;
        gauge->Summoner.SummonTimer = (ushort)ActiveMilliseconds("ACTIVE_DEMI", 3);
        var (element, count, remaining) = Attunement();
        gauge->Summoner.AttunementType = element;
        gauge->Summoner.AttunementCount = count;
        gauge->Summoner.AttunementTimer = remaining;
    }

    private (byte Element, byte Count, ushort Remaining) Attunement()
    {
        if (Value("FIRE_ATTUNEMENT", 2) is var fire and > 0) return (1, (byte)fire, (ushort)Milliseconds("FIRE_ATTUNEMENT"));
        if (Value("EARTH_ATTUNEMENT", 4) is var earth and > 0) return (2, (byte)earth, (ushort)Milliseconds("EARTH_ATTUNEMENT"));
        if (Value("WIND_ATTUNEMENT", 4) is var wind and > 0) return (3, (byte)wind, (ushort)Milliseconds("WIND_ATTUNEMENT"));
        return default;
    }

    private void WriteRedMage(JobGaugeManager* gauge)
    {
        gauge->RedMage.WhiteMana = (byte)Value("WHITE_MANA", 100);
        gauge->RedMage.BlackMana = (byte)Value("BLACK_MANA", 100);
        gauge->RedMage.ManaStacks = (byte)Value("MANA_STACKS", 3);
    }

    private void WritePictomancer(JobGaugeManager* gauge)
    {
        gauge->Pictomancer.PalleteGauge = (byte)Value("PALETTE_GAUGE", 100);
        gauge->Pictomancer.Paint = (byte)Value("PAINT", 5);
        var depiction=Value("DEPICTIONS", 3);
        var portrait=Value("PORTRAIT", 2);
        var creatureCanvas=depiction switch {0=>CanvasFlags.Pom, 1=>CanvasFlags.Wing, 2=>CanvasFlags.Claw,_=>CanvasFlags.Maw};
        gauge->Pictomancer.CanvasFlags = (Value("CREATURE_CANVAS", 1)>0 ? creatureCanvas : 0) | (Value("WEAPON_CANVAS", 1)>0 ? CanvasFlags.Weapon : 0) | (Value("LANDSCAPE_CANVAS", 1)>0 ? CanvasFlags.Landscape : 0);
        gauge->Pictomancer.CreatureFlags = (depiction>=1 ? CreatureFlags.Pom : 0) | (depiction>=2 ? CreatureFlags.Wings : 0) | (depiction>=3 ? CreatureFlags.Claw : 0) |
            (portrait==1 ? CreatureFlags.MooglePortait : portrait==2 ? CreatureFlags.MadeenPortrait : 0);
    }
}
