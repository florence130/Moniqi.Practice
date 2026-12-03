#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;

namespace AnoMech.Core.Native.Implementations;

internal static unsafe class SourceJobGaugeMirror
{
    internal static bool TryApply(uint sourceEntityId, uint jobId, JsonElement snapshot, out string reason, string? dragoon90Profile = null, bool samuraiFollowUps = false, byte? returnPet = null)
    {
        reason = "A live owned local-player source session is required for global job gauge presentation.";
        var player = Plugin.ObjectTable.LocalPlayer;
        var live = JobGaugeManager.Instance();
        if (!Plugin.Framework.IsInFrameworkUpdateThread || ZoneControl.Current?.IsContained != true ||
            Plugin.Game.ActiveScenario == null || Plugin.Game.LastRun is not { Ended: false } ||
            player == null || player.EntityId != sourceEntityId || player.ClassJob.RowId != jobId ||
            Plugin.Game.Player?.Proxy?.EntityId != sourceEntityId || live == null ||
            live->CurrentGauge == null || live->ClassJobId != jobId) return false;
        try
        {
            byte[] expected;
            using (var edit = JobGaugeEdit.Begin())
            {
                if (edit.Gauge == null) return false;
                Project(edit.Gauge, jobId, snapshot,PracticeJobOverride.Current?.ConfirmedMnk100,dragoon90Profile,samuraiFollowUps,returnPet);
                expected = new ReadOnlySpan<byte>((byte*)edit.Gauge + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength).ToArray();
            }
            if (!expected.AsSpan().SequenceEqual(new ReadOnlySpan<byte>((byte*)live + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength)))
            { reason = "The source job gauge did not read back after its native packet."; return false; }
            reason = "Source resource values mirrored to the owned local player's gauge; packed visual mappings require per-job client acceptance.";
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException or KeyNotFoundException or OverflowException)
        { reason = error.Message; return false; }
    }

    internal static void Project(JobGaugeManager* destination, uint jobId, JsonElement snapshot,CombatMnk100Context? mnk100=null,string? dragoon90Profile=null, bool samuraiFollowUps=false, byte? returnPet=null)
    {
        var identity = CombatJobCatalog.Find(jobId) ?? throw new InvalidOperationException("Unsupported source job gauge.");
        if (destination == null || snapshot.GetProperty("job").GetString() != identity.Key ||
            (mnk100!=null?!CombatMnk100Profile.AllowsOwnedSnapshot(jobId,snapshot,mnk100):snapshot.GetProperty("level").GetInt32()!=90) ||
            !snapshot.TryGetProperty("ruleProfile",out var ruleProfile) || ruleProfile.GetString() != "cn-2026.10.06-shell7.5-additions-v1")
            throw new InvalidOperationException("The source gauge job/level does not match its native owner.");
        if(dragoon90Profile!=null)CombatDsrDragoonNativeRules.Validate(dragoon90Profile,identity.Key,snapshot.GetProperty("level").GetInt32());
        var resources = snapshot.GetProperty("resources").EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!, r => r);
        int Value(string key, int maximum = 255)
        {
            if (!resources.TryGetValue(key, out var resource)) throw new InvalidOperationException("Source gauge resource is missing: " + key);
            if (resource.TryGetProperty("enabled", out var enabled) && !enabled.GetBoolean()) return 0;
            var value = resource.GetProperty("value").GetDouble();
            if (!double.IsFinite(value) || value < 0 || value > maximum) throw new InvalidOperationException("Invalid source gauge value: " + key);
            return (int)Math.Floor(value);
        }
        int Optional(string key, int maximum = 255) => resources.ContainsKey(key) ? Value(key, maximum) : 0;
        int Milliseconds(string key)
        {
            if (!resources.TryGetValue(key, out var resource) || !resource.TryGetProperty("remaining", out var remaining) || remaining.ValueKind == JsonValueKind.Null) return 0;
            var seconds = remaining.GetDouble();
            if (!double.IsFinite(seconds) || seconds < 0 || seconds > 65.535) throw new InvalidOperationException("Invalid source gauge timer: " + key);
            return (int)Math.Floor(seconds * 1000);
        }
        int ElapsedMilliseconds(string timer, string amount, int maximum)
        {
            if (Value(amount, maximum) == maximum || !resources.TryGetValue(timer, out var resource) ||
                !resource.TryGetProperty("remaining", out var remaining) || remaining.ValueKind == JsonValueKind.Null ||
                !resource.TryGetProperty("timerDuration", out var duration) || duration.ValueKind == JsonValueKind.Null) return 0;
            var total = duration.GetDouble();var left = remaining.GetDouble();
            if (!double.IsFinite(total) || !double.IsFinite(left) || total < 0 || total > 32.767 || left < 0 || left > total)
                throw new InvalidOperationException("Invalid source gauge fill timer: " + timer);
            return (int)Math.Floor((total - left) * 1000);
        }
        var copy = *destination;
        var gauge = &copy;
        switch (jobId)
        {
            case 19:
                gauge->Paladin.OathGauge = (byte)Value("OATH_GAUGE",100);
                gauge->Paladin.ConfiteorComboStep = (byte)Value("PLD_CONFITEOR_COMBO_TRACKER",3);
                gauge->Paladin.ConfiteorComboTimer = (ushort)Milliseconds("PLD_CONFITEOR_COMBO_TRACKER");
                break;
            case 21: gauge->Warrior.BeastGauge = (byte)Value("BEAST_GAUGE",100); break;
            case 32:
                gauge->DarkKnight.Blood = (byte)Value("BLOOD_GAUGE",100);
                gauge->DarkKnight.DarkArtsState = (byte)Value("DARK_ARTS",1);
                gauge->DarkKnight.DarksideTimer = (ushort)Milliseconds("DARKSIDE");
                gauge->DarkKnight.DeliriumStep = (ushort)Value("DRK_DELIRIUM_COMBO_TRACKER",2);
                break;
            case 37:
                gauge->Gunbreaker.Ammo = (byte)Value("POWDER_GAUGE",3);
                gauge->Gunbreaker.AmmoComboStep = (byte)Value("GNB_GNASHING_COMBO_TRACKER",2);
                break;
            case 24:
                gauge->WhiteMage.Lily = (byte)Value("LILLIES",3);
                gauge->WhiteMage.BloodLily = (byte)Value("BLOOD_LILY",3);
                gauge->WhiteMage.LilyTimer = (short)ElapsedMilliseconds("LILY_TIMER","LILLIES",3);
                break;
            case 28:
                gauge->Scholar.Aetherflow = (byte)Value("AETHERFLOW",3);
                gauge->Scholar.FairyGauge = (byte)Value("FAERIE_GAUGE",100);
                gauge->Scholar.SeraphTimer = (short)Math.Min(short.MaxValue,Milliseconds("SERAPH_SUMMON_TIMER"));
                break;
            case 33:
                var astral = Value("NEXT_DRAW",1) == 0;
                var first = Value("ARCANA_1",1) != 0 ? astral ? AstrologianCard.Balance : AstrologianCard.Spear : AstrologianCard.None;
                var second = Value("ARCANA_2",1) != 0 ? astral ? AstrologianCard.Arrow : AstrologianCard.Bole : AstrologianCard.None;
                var third = Value("ARCANA_3",1) != 0 ? astral ? AstrologianCard.Spire : AstrologianCard.Ewer : AstrologianCard.None;
                var minor = Value("MINOR_ARCANA",1) != 0 ? astral ? AstrologianCard.Lord : AstrologianCard.Lady : AstrologianCard.None;
                gauge->Astrologian.Cards = unchecked((short)((int)first | (int)second << 4 | (int)third << 8 | (int)minor << 12));
                gauge->Astrologian.CurrentDraw = astral ? AstrologianDraw.Umbral : AstrologianDraw.Astral;
                break;
            case 40:
                gauge->Sage.Addersgall = (byte)Value("ADDERSGALL",3);
                gauge->Sage.Addersting = (byte)Value("ADDERSTING",3);
                gauge->Sage.AddersgallTimer = (short)ElapsedMilliseconds("ADDERSGALL","ADDERSGALL",3);
                gauge->Sage.Eukrasia = (byte)Value("EUKRASIA",1);
                break;
            case 20:
                gauge->Monk.Chakra = (byte)Value("CHAKRA",10);
                gauge->Monk.BeastChakra1 = (BeastChakraType)Value("BEAST_CHAKRA_1",3);
                gauge->Monk.BeastChakra2 = (BeastChakraType)Value("BEAST_CHAKRA_2",3);
                gauge->Monk.BeastChakra3 = (BeastChakraType)Value("BEAST_CHAKRA_3",3);
                gauge->Monk.Nadi = (Value("LUNAR_NADI",1) != 0 ? NadiFlags.Lunar : 0) | (Value("SOLAR_NADI",1) != 0 ? NadiFlags.Solar : 0);
                var beasts = new[] {gauge->Monk.BeastChakra1,gauge->Monk.BeastChakra2,gauge->Monk.BeastChakra3};
                gauge->Monk.BeastChakraStacks = (byte)(beasts.Count(v=>v==BeastChakraType.OpoOpo) | beasts.Count(v=>v==BeastChakraType.Raptor)<<2 | beasts.Count(v=>v==BeastChakraType.Coeurl)<<4);
                if(mnk100!=null)
                {
                    gauge->Monk.OpoOpoStacks=Value("OPO_OPOS_FURY",1);
                    gauge->Monk.RaptorStacks=Value("RAPTORS_FURY",1);
                    gauge->Monk.CoeurlStacks=Value("COEURLS_FURY",2);
                }
                gauge->Monk.BlitzTimeRemaining = (ushort)Milliseconds("BEAST_CHAKRA_3");
                break;
            case 22:
                gauge->Dragoon.FirstmindsFocusCount = (byte)Value("FIRSTMINDS_FOCUS",2);
                gauge->Dragoon.LotdTimer = (short)Math.Min(short.MaxValue,Milliseconds("LIFE_OF_THE_DRAGON"));
                gauge->Dragoon.LotdState = (byte)(Value("LIFE_OF_THE_DRAGON",1) * (dragoon90Profile == null ? 1 : 2));
                break;
            case 30:
                gauge->Ninja.Ninki = (byte)Value("NINKI",100); gauge->Ninja.Kazematoi = (byte)Value("KAZEMATOI",5); break;
            case 34:
                gauge->Samurai.Kenki = (byte)Value("KENKI",100); gauge->Samurai.MeditationStacks = (byte)Value("MEDITATION",3);
                if (samuraiFollowUps) gauge->Samurai.Kaeshi = Value("KAESHI_OGI_READY", 1) != 0 ? KaeshiAction.Namikiri : default;
                gauge->Samurai.SenFlags = (Value("SETSU",1)>0 ? SenFlags.Setsu : 0) | (Value("GETSU",1)>0 ? SenFlags.Getsu : 0) | (Value("KA_SEN",1)>0 ? SenFlags.Ka : 0);
                break;
            case 39:
                gauge->Reaper.Soul = (byte)Value("SOUL",100); gauge->Reaper.Shroud = (byte)Value("SHROUD",100);
                gauge->Reaper.LemureShroud = (byte)Value("LEMURE_SHROUD",5); gauge->Reaper.VoidShroud = (byte)Value("VOID_SHROUD",8);
                gauge->Reaper.EnshroudedTimeRemaining = (ushort)Milliseconds("ENSHROUDED");
                break;
            case 41:
                gauge->Viper.RattlingCoilStacks = (byte)Value("RATTLING_COIL",3); gauge->Viper.SerpentOffering = (byte)Value("SERPENT_OFFERINGS",100);
                gauge->Viper.AnguineTribute = (byte)Value("ANGUINE_TRIBUTE",5); gauge->Viper.ReawakenedTimer = (ushort)Milliseconds("REAWAKENED");
                var legacy = Value("LEGACY_READY",4);
                var tail = legacy > 0 ? (SerpentCombo)((int)SerpentCombo.FirstLegacy + legacy - 1) :
                    Value("DEATH_RATTLE_READY", 1) > 0 ? SerpentCombo.DeathRattle :
                    Value("LAST_LASH_READY", 1) > 0 ? SerpentCombo.LastLash : 0;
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
                break;
            case 23:
                gauge->Bard.SoulVoice = (byte)Value("SOUL_VOICE",100);
                var song = Value("WANDERERS_MINUET",1)>0 ? SongFlags.WanderersMinuet : Value("MAGES_BALLAD",1)>0 ? SongFlags.MagesBallad : Value("ARMYS_PAEON",1)>0 ? SongFlags.ArmysPaeon : SongFlags.None;
                gauge->Bard.SongFlags = song | (Value("WANDERERS_CODA",1)>0 ? SongFlags.WanderersMinuetCoda : 0) | (Value("MAGES_CODA",1)>0 ? SongFlags.MagesBalladCoda : 0) | (Value("ARMYS_CODA",1)>0 ? SongFlags.ArmysPaeonCoda : 0);
                gauge->Bard.Repertoire = (byte)(song==SongFlags.WanderersMinuet ? Value("PITCH_PERFECT",3) : Value("REPERTOIRE",4));
                gauge->Bard.SongTimer = (ushort)Math.Max(Milliseconds("WANDERERS_MINUET"),Math.Max(Milliseconds("MAGES_BALLAD"),Milliseconds("ARMYS_PAEON")));
                break;
            case 31: gauge->Machinist.Heat = (byte)Value("HEAT_GAUGE",100); gauge->Machinist.Battery = (byte)Value("BATTERY_GAUGE",100); break;
            case 38:
                gauge->Dancer.Feathers = (byte)Value("FEATHER_GAUGE",4); gauge->Dancer.Esprit = (byte)Value("ESPRIT_GAUGE",100);
                var steps = Value("TECHNICAL_STEP",1)>0 ? 4 : Value("STANDARD_STEP",1)>0 ? 2 : 0;
                gauge->Dancer.StepIndex = (byte)(steps==4 ? Value("TECHNICAL_DANCE",4) : steps==2 ? Value("STANDARD_DANCE",2) : 0);
                for(var i=0;i<4;i++) gauge->Dancer.DanceSteps[i] = i<steps ? (byte)((int)DanceStep.Emboite+i) : (byte)DanceStep.Finish;
                break;
            case 25:
                gauge->BlackMage.ElementStance = (sbyte)(Value("ASTRAL_FIRE",3)-Value("UMBRAL_ICE",3));
                gauge->BlackMage.UmbralHearts = (byte)Value("UMBRAL_HEART",3); gauge->BlackMage.PolyglotStacks = (byte)Value("POLYGLOT",3);
                gauge->BlackMage.EnochianActive = Value("ENOCHIAN",1)>0; gauge->BlackMage.ParadoxActive = Value("PARADOX",1)>0;
                gauge->BlackMage.AstralSoulStacks = Value("ASTRAL_SOUL",6);
                gauge->BlackMage.EnochianTimer = (short)Math.Min(short.MaxValue,Milliseconds("POLYGLOT"));
                break;
            case 27:
                if (returnPet.HasValue) gauge->Summoner.ReturnSummon = returnPet.Value;
                var flow = Value("AETHERFLOW",2);
                var cycle = Optional("NEXT_DEMI_CYCLE",3);
                gauge->Summoner.AetherFlags = (flow>=1 ? AetherFlags.Aetherflow1 : 0) | (flow>=2 ? AetherFlags.Aetherflow2 : 0) |
                    (Value("RUBY_ARCANUM",1)>0 ? AetherFlags.IfritReady : 0) | (Value("TOPAZ_ARCANUM",1)>0 ? AetherFlags.TitanReady : 0) |
                    (Value("EMERALD_ARCANUM",1)>0 ? AetherFlags.GarudaReady : 0) | (cycle%2==1 ? AetherFlags.PhoenixPrimed : 0);
                gauge->Summoner.SummonTimer = (ushort)Milliseconds("ACTIVE_DEMI");
                var attunement = Value("FIRE_ATTUNEMENT",2)>0 ? "FIRE_ATTUNEMENT" : Value("EARTH_ATTUNEMENT",4)>0 ? "EARTH_ATTUNEMENT" : Value("WIND_ATTUNEMENT",4)>0 ? "WIND_ATTUNEMENT" : null;
                gauge->Summoner.AttunementType = attunement=="FIRE_ATTUNEMENT" ? (byte)1 : attunement=="EARTH_ATTUNEMENT" ? (byte)2 : attunement=="WIND_ATTUNEMENT" ? (byte)3 : (byte)0;
                gauge->Summoner.AttunementCount = attunement==null ? (byte)0 : (byte)Value(attunement,4);
                gauge->Summoner.AttunementTimer = attunement==null ? (ushort)0 : (ushort)Milliseconds(attunement);
                break;
            case 35:
                gauge->RedMage.WhiteMana = (byte)Value("WHITE_MANA",100); gauge->RedMage.BlackMana = (byte)Value("BLACK_MANA",100);
                gauge->RedMage.ManaStacks = (byte)Value("MANA_STACKS",3); break;
            case 42:
                gauge->Pictomancer.PalleteGauge = (byte)Value("PALETTE_GAUGE",100); gauge->Pictomancer.Paint = (byte)Value("PAINT",5);
                var depiction=Value("DEPICTIONS",3); var portrait=Value("PORTRAIT",2);
                var creatureCanvas=depiction switch {0=>CanvasFlags.Pom,1=>CanvasFlags.Wing,2=>CanvasFlags.Claw,_=>CanvasFlags.Maw};
                gauge->Pictomancer.CanvasFlags = (Value("CREATURE_CANVAS",1)>0 ? creatureCanvas : 0) | (Value("WEAPON_CANVAS",1)>0 ? CanvasFlags.Weapon : 0) | (Value("LANDSCAPE_CANVAS",1)>0 ? CanvasFlags.Landscape : 0);
                gauge->Pictomancer.CreatureFlags = (depiction>=1 ? CreatureFlags.Pom : 0) | (depiction>=2 ? CreatureFlags.Wings : 0) | (depiction>=3 ? CreatureFlags.Claw : 0) |
                    (portrait==1 ? CreatureFlags.MooglePortait : portrait==2 ? CreatureFlags.MadeenPortrait : 0);
                break;
        }
        *destination = copy;
    }
}
