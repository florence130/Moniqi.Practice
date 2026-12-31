#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed class CombatJobNativeData
{
    internal const uint SaltHelperActionId = 25756;
    private static readonly CombatJobActionMetadata SaltHelper = new(SaltHelperActionId, 100, 5, CanTargetSelf: true, CanTargetHostile: false, CastType: 2, EffectRange: 5, HasTargetPermissions: true);
    private readonly Dictionary<uint,CombatJobActionMetadata> actions=[];
    private readonly Dictionary<(string Job,string Resource),ushort> statuses=[];
    // The action rules depend on job level. Equipment belongs to the encounter.
    internal const string Level100Inputs = "cn-2026.10.06-100-inputs-v2";
    internal string? JobInputProfile { get; private set; }
    internal bool ProjectSummonerFavors { get; private set; }
    internal ushort? MedicineParameter { get; private set; }
    internal bool Samurai100 { get; private set; }
    public int MappedStatuses=>statuses.Count;
    public string? DsrDragoonStatusProfile { get; private set; }
    public string? BossModBlmStatusProfile { get; private set; }
    public CombatJobNativeData(string json)
    {
        using var parsed=JsonDocument.Parse(json);var root=parsed.RootElement;
        if(root.GetProperty("gameVersion").GetString()!="2026.10.06.0000.0000"||root.GetProperty("sourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")
            throw new InvalidDataException("Native job metadata belongs to another source or client version.");
        foreach(var row in root.GetProperty("actions").EnumerateArray())
        {
            var id=row.GetProperty("Id").GetUInt32();
            var attackType=row.GetProperty("AttackType").GetUInt32();
            actions.Add(id,new(id,row.GetProperty("Range").GetSingle(),attackType is >=1 and <=6?(byte)attackType:(byte)0,row.GetProperty("CanTargetSelf").GetBoolean(),
                row.GetProperty("CanTargetParty").GetBoolean(),row.GetProperty("CanTargetHostile").GetBoolean(),row.GetProperty("CastType").GetByte(),row.GetProperty("EffectRange").GetByte(),row.GetProperty("CanTargetAlly").GetBoolean(),true,row.TryGetProperty("DeadTargetBehaviour",out var dead)?dead.GetByte():(byte)0));
        }
        foreach(var job in root.GetProperty("jobs").EnumerateArray())
            foreach(var row in job.GetProperty("statuses").EnumerateArray())
                if(row.GetProperty("id").ValueKind==JsonValueKind.Number)
                    statuses.Add((job.GetProperty("job").GetString()!,row.GetProperty("key").GetString()!),row.GetProperty("id").GetUInt16());
        // Hostile DoTs the generator left null as "ambiguous": each name has a PvE and a PvP Status row
        // (Caustic Bite 1200/1321, Stormbite 1201/1322, Combust III 1881/2041). Without an id the source model's
        // DoT ticked but never reached the boss (no target-bar icon; game run 2026-11-14 14:14).
        foreach(var (job,key,id) in PveHostileStatuses)statuses.TryAdd((job,key),id);
    }
    internal static readonly (string Job,string Key,ushort Id)[] PveHostileStatuses=
        [("BRD","CAUSTIC_BITE",1200),("BRD","STORMBITE",1201),("AST","COMBUST_III",1881)];
    internal static uint? GrantActionId(JsonElement grant) =>
        grant.ValueKind == JsonValueKind.Object && grant.TryGetProperty("actionId", out var id) &&
        id.ValueKind == JsonValueKind.Number && id.TryGetUInt32(out var action) ? action : null;

    internal static string GrantedStatusKey(string job, string key, JsonElement grant)
    {
        if (job != "SAM" || key != "TSUBAME_GAESHI_READY" || grant.ValueKind != JsonValueKind.Object) return key;
        return GrantActionId(grant) switch
        {
            7487 => "KAESHI_SETSUGEKKA",
            7488 => "KAESHI_GOKEN",
            36965 => "TENDO_KAESHI_GOKEN",
            36966 => "TENDO_KAESHI_SETSUGEKKA",
            _ => key,
        };
    }
    internal static uint MudraButton(uint action) => action switch
    {
        18805 => 2259, 18806 => 2261, 18807 => 2263, _ => action
    };
    internal static uint? ContinuationMudraId(uint action) => action switch
    {
        2259 => 18805,
        2261 => 18806,
        2263 => 18807,
        _ => null
    };
    // CN 2026.11.25 Action 17206 is a pet helper absent from the original shell export.
    private static readonly CombatJobActionMetadata RollerDash = new(17206, 30, 3, CanTargetSelf: false,
        CanTargetHostile: true, CastType: 1, HasTargetPermissions: true);
    public CombatJobActionMetadata? Action(uint id)=>actions.GetValueOrDefault(id) ?? (id == 17206 ? RollerDash : null);
    private CombatJobNativeData(CombatJobNativeData original,bool earth,bool melee)
    {
        ProjectSummonerFavors = original.ProjectSummonerFavors;
        MedicineParameter = original.MedicineParameter;
        Samurai100 = original.Samurai100;
        JobInputProfile = original.JobInputProfile;
        DsrDragoonStatusProfile=original.DsrDragoonStatusProfile;
        BossModBlmStatusProfile=original.BossModBlmStatusProfile;
        foreach(var pair in original.actions)actions.Add(pair.Key,pair.Value);
        foreach(var pair in original.statuses)statuses.Add(pair.Key,pair.Value);
        if(earth){statuses[("MNK","RIDDLE_OF_EARTH")]=CombatMnkEarthRules.Rule.RiddleStatus;
        statuses[("MNK","EARTHS_RESOLVE")]=CombatMnkEarthRules.Rule.ResolveStatus;
        statuses[("MNK","MEDITATIVE_BROTHERHOOD")]=1182;
        statuses[("MNK","FEINT")]=CombatMnkFeintRules.Rule.StatusId;}
        if(melee)foreach(var job in CombatMeleeArmsLengthRules.Rule.Jobs)statuses[(job,"ARMS_LENGTH")]=CombatMeleeArmsLengthRules.Rule.StatusId;
    }
    public CombatJobNativeData WithMnkEarth()=>new(this,true,false);
    public CombatJobNativeData WithMeleeUtilities()=>new(this,false,true);
    public CombatJobNativeData WithRoleResistance90() => WithRoleResistance(90);
    internal CombatJobNativeData WithRoleResistance(int level)
    {
        var copy=new CombatJobNativeData(this,false,false);
        foreach(var job in CombatJobCatalog.Jobs)
            if(CombatRoleResistance.For(job.Key,level) is{} rule)copy.statuses[(job.Key,rule.Resource)]=rule.StatusId;
        return copy;
    }
    internal CombatJobNativeData WithJobStatus(string job, string resource, ushort status)
    {
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[(job, resource)] = status;
        return copy;
    }
    internal CombatJobNativeData WithMedicine(string job, CombatMedicineProfile medicine)
    {
        var copy = WithJobStatus(job, "TINCTURE", CombatMedicineProfile.StatusId);
        copy.MedicineParameter = medicine.StatusParameter;
        return copy;
    }
    internal CombatJobNativeData WithSelectedCastStatuses100(string job)
    {
        var copy = new CombatJobNativeData(this, false, false);
        if (job is "WHM" or "SCH" or "AST" or "SGE" or "SMN") copy.statuses[(job, "SWIFTCAST")] = 167;
        switch (job)
        {
            case "WHM": copy.statuses[(job, "SACRED_SIGHT")] = 3879; break;
            case "AST":
                copy.statuses[(job, "LIGHTSPEED")] = 841;
                copy.statuses[(job, "DIVINING")] = 3893;
                break;
            case "PCT": copy.statuses[(job, "STARSTRUCK")] = 3681; break;
        }
        return copy;
    }
    internal CombatJobNativeData WithMachinistStatuses(bool includeFollowUps)
    {
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[("MCH", "OVERHEATED")] = 2688;
        copy.statuses[("MCH", "DISMANTLE")] = 860;
        copy.statuses[("MCH", "WILDFIRE_TARGET")] = 861;
        copy.statuses[("MCH", "FLAMETHROWER")] = 1205;
        if (includeFollowUps)
        {
            copy.statuses[("MCH", "REASSEMBLED")] = 851;
            copy.statuses[("MCH", "WILDFIRE_SELF")] = 1946;
        }
        return copy;
    }
    internal CombatJobNativeData WithDancerFans()
    {
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[("DNC", "THREEFOLD_FAN_DANCE")] = 1820;
        copy.statuses[("DNC", "FOURFOLD_FAN_DANCE")] = 2699;
        return copy;
    }
    internal CombatJobNativeData WithNinjaMudra(bool includeBunshin = false)
    {
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[("NIN", "MUDRA")] = 496;
        if (includeBunshin) copy.statuses[("NIN", "BUNSHIN")] = 1954;
        return copy;
    }
    internal CombatJobNativeData WithJobFollowUps(string job)
    {
        var copy = new CombatJobNativeData(this, false, false);
        (string Key, ushort Id)[] statuses = job switch
        {
            "SAM" => [("MEIKYO_SHISUI", 1233), ("FUGETSU", 1298), ("FUKA", 1299), ("HIGANBANA_DOT", 1228), ("KAESHI_GOKEN", 3852), ("KAESHI_SETSUGEKKA", 4216)],
            "SMN" => [("FURTHER_RUIN", 2701), ("IFRITS_FAVOR", 2724), ("GARUDAS_FAVOR", 2725),
                      ("TITANS_FAVOR", 2853), ("CRIMSON_STRIKE_READY", 4403)],
            "RPR" => [("SOUL_REAVER", 2587), ("ENHANCED_GIBBET", 2588), ("ENHANCED_VOID_REAPING", 2590), ("ENSHROUDED", 2593), ("IMMORTAL_SACRIFICE", 2592), ("SOULSOW", 2594), ("THRESHOLD", 2595), ("ENHANCED_HARPE", 2845), ("CIRCLE_OF_SACRIFICE", 2600)],
            "VPR" => [("HUNTERS_VENOM", 3657), ("HUNTERS_INSTINCT", 3668), ("SWIFTSCALED", 3669), ("REAWAKENED", 3670)],
            _ => throw new ArgumentOutOfRangeException(nameof(job))
        };
        if (job == "SMN") copy.ProjectSummonerFavors = true;
        foreach (var (key, id) in statuses) copy.statuses[(job, key)] = id;
        return copy;
    }
    internal CombatJobNativeData WithSamurai100()
    {
        var copy = new CombatJobNativeData(this, false, false) { Samurai100 = true };
        (string Key, ushort Id)[] statuses = [("MEIKYO_SHISUI", 1233), ("FUGETSU", 1298), ("FUKA", 1299),
            ("HIGANBANA_DOT", 1228), ("ZANSHIN_READY", 3855), ("KAESHI_GOKEN", 3852), ("KAESHI_SETSUGEKKA", 4216),
            ("TENDO_KAESHI_GOKEN", 4217), ("TENDO_KAESHI_SETSUGEKKA", 4218)];
        foreach (var (key, id) in statuses) copy.statuses[("SAM", key)] = id;
        return copy;
    }
    internal CombatJobNativeData WithPictomancerColors()
    {
        var copy = new CombatJobNativeData(this,false,false);
        copy.statuses[("PCT", "SWIFTCAST")] = 167;
        copy.statuses[("PCT", "AETHERHUES")] = 3675;
        copy.statuses[("PCT", "AETHERHUES_II")] = 3676;
        copy.statuses[("PCT", "SUBTRACTIVE_PALETTE")] = 3674;
        copy.statuses[("PCT", "MONOCHROME_TONES")] = 3691;
        return copy;
    }
    public CombatJobNativeData WithBarrage90() => WithBardStatuses(90);

    internal CombatJobNativeData WithBardStatuses(int level)
    {
        if (level is not (80 or 90 or 100)) throw new ArgumentOutOfRangeException(nameof(level));
        var copy=new CombatJobNativeData(this,false,false);
        copy.statuses[("BRD","BARRAGE")]=128;
        copy.statuses[("BRD","HAWKS_EYE")]=3861;
        copy.statuses[("BRD","BLAST_ARROW_READY")]=2692;
        if (level == 100) copy.statuses[("BRD", "RADIANT_ENCORE_READY")] = 3863;
        return copy;
    }
    public CombatJobNativeData WithBossModBlm90(string job,int level,string profile)
    {
        if(job!="BLM"||level!=90||profile!=CombatBossModBlm90.NativeStateProfile90)
            throw new InvalidOperationException("BossMod BLM native state requires its independent selected90 contract.");
        var copy = WithBlackMageCastStatuses();
        copy.BossModBlmStatusProfile = profile;
        return copy;
    }
    internal CombatJobNativeData WithBlackMageCastStatuses()
    {
        const string job = "BLM";
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[(job,"THUNDERHEAD")]=3870;
        copy.statuses[(job,"FIRESTARTER")]=165;
        copy.statuses[(job,"TRIPLECAST")]=1211;
        copy.statuses[(job,"SWIFTCAST")]=167;
        copy.statuses.Remove((job,"POLYGLOT"));
        return copy;
    }
    public CombatJobNativeData WithMnk100()
    {
        var copy=new CombatJobNativeData(this,false,false);
        copy.statuses[("MNK","RIDDLE_OF_FIRE")]=1181;
        copy.statuses[("MNK","RIDDLE_OF_WIND")]=2687;
        copy.statuses[("MNK","FIRES_RUMINATION")]=3843;
        return copy;
    }
    // Independent selected DSR90 projection; the shared native catalog remains unchanged.
    public CombatJobNativeData WithDsrTankStatus90(string job,int level,string profile)
    {
        CombatDsrTankStatusRules.Validate(profile,job,level);
        var copy=new CombatJobNativeData(this,false,false);
        foreach(var rule in CombatDsrTankStatusRules.For(job,level))copy.statuses[(job,rule.Resource)]=rule.StatusId;
        return copy;
    }
    public CombatJobNativeData WithDsrHealerSupport90(string job,int level,string profile)
    {
        CombatDsrHealerSupportRules.Validate(profile,job,level);
        var copy=new CombatJobNativeData(this,false,false);
        copy.statuses[(job,"AQUAVEIL")]=CombatDsrHealerSupportRules.AquaveilStatus;
        return copy;
    }
    public CombatJobNativeData WithDsrDragoonStatus90(string job,int level,string profile)
    {
        CombatDsrDragoonNativeRules.Validate(profile,job,level);
        var copy=new CombatJobNativeData(this,false,false) { DsrDragoonStatusProfile=profile };
        copy.statuses[(job,CombatDsrDragoonNativeRules.NastrondReady)]=CombatDsrDragoonNativeRules.NastrondReadyStatus;
        return copy;
    }
    private CombatJobNativeData WithLevel100Barriers()
    {
        var copy = new CombatJobNativeData(this, false, false);
        foreach (var key in new[] { ("PLD", "GUARDIANS_WILL"), ("PLD", "DIVINE_VEIL"), ("WHM", "DIVINE_BENISON") })
            copy.statuses.Remove(key);
        // The exact shield owns its recipient-specific break or expiry and resulting HoT.
        copy.statuses.Remove(("WHM", "DIVINE_CARESS"));
        copy.statuses.Remove(("WHM", "DIVINE_AURA"));
        // The two sheet rows share the CN name. The level-100 fixed party's Medica III
        // applies 3880 (6MaK/6, including the P2 to P3 transition).
        copy.statuses[("WHM", "MEDICA_III")] = 3880;
        copy.statuses[("PLD", "HOLY_SHELTRON")] = 2674;
        foreach (var job in new[] { "PLD", "DRK" }) copy.statuses.Remove((job, "REPRISAL"));
        foreach (var job in new[] { "NIN", "RPR" }) copy.statuses.Remove((job, "FEINT"));
        copy.statuses.Remove(("RDM", "ADDLE"));
        return copy;
    }
    // Multiple CN sheet rows can share a name. Only project the PvE resource of the
    // active job. The model decides which grants exist at the synchronized level.
    internal CombatJobNativeData WithPveFollowUps(string job, int level)
    {
        if (level is not (80 or 90 or 100)) throw new ArgumentOutOfRangeException(nameof(level));
        if (job is not ("PLD" or "WAR" or "DRK" or "GNB" or "DRG" or "NIN" or "DNC" or "SCH" or "AST")) return this;
        var copy = new CombatJobNativeData(this, false, false);
        void Map(string key, ushort status) => copy.statuses[(job, key)] = status;
        switch (job)
        {
            case "AST":
                if (level >= 90) Map("MACROCOSMOS", 2718);
                break;
            case "PLD":
                Map("IRON_WILL", 79);
                Map("CIRCLE_OF_SCORN_DOT", 248);
                Map("ATONEMENT_READY", 1902);
                Map("SUPPLICATION_READY", 3827);
                Map("SEPULCHRE_READY", 3828);
                Map("REQUIESCAT", 1368);
                Map("CONFITEOR_READY", 3019);
                // The source grants the flag after Valor even below Honor's unlock level.
                if (level < 100) copy.statuses.Remove((job, "BLADE_OF_HONOR_READY"));
                break;
            case "WAR":
                Map("DEFIANCE", 91);
                Map("SURGING_TEMPEST", 2677);
                Map("NASCENT_CHAOS", 1897);
                Map("INNER_RELEASE", 1177);
                Map("INNER_STRENGTH", 2663);
                if (level == 100)
                {
                    Map("BURGEONING_FURY", 3833);
                    Map("WRATHFUL", 3901);
                    Map("PRIMAL_RUINATION_READY", 3834);
                }
                break;
            case "DRK":
                Map("GRIT", 743);
                copy.actions[SaltHelperActionId] = SaltHelper;
                Map("DELIRIUM", level >= 96 ? (ushort)3836 : (ushort)1972);
                if (level == 100) Map("SCORN", 3837);
                break;
            case "GNB":
                Map("ROYAL_GUARD", 1833);
                Map("NO_MERCY", 1831);
                Map("READY_TO_RIP", 1842);
                Map("READY_TO_TEAR", 1843);
                Map("READY_TO_GOUGE", 1844);
                if (level == 100) Map("READY_TO_RAZE", 3839);
                break;
            case "SCH":
                Map("SWIFTCAST", 167);
                // The CN sheet contains two Chain Stratagem rows. The shared
                // PvE buff catalog identifies the enemy debuff as 1221.
                Map("CHAIN_STRATAGEM", 1221);
                Map("RECITATION", 1896);
                Map("DISSIPATION", 791);
                break;
            case "NIN":
                Map("MEISUI", 2689);
                break;
            case "DNC":
                Map("STANDARD_STEP", 1818);
                Map("TECHNICAL_STEP", 1819);
                break;
            case "DRG":
                if (level == 80) Map("CHAOS_THRUST_DOT", 118);
                Map("POWER_SURGE", 2720);
                Map("LIFE_SURGE", 116);
                Map("LANCE_CHARGE", 1864);
                Map("ENHANCED_PIERCING_TALON", 1870);
                Map(CombatDsrDragoonNativeRules.NastrondReady, CombatDsrDragoonNativeRules.NastrondReadyStatus);
                if (level == 100) Map("STARCROSS_READY", 3846);
                break;
        }
        return copy;
    }

    internal CombatJobNativeData WithLevel100Rules()
    {
        var copy = WithLevel100Barriers();
        // The generated bridge leaves 3860 and 4309 ambiguous. PvE Communio grants 3860 for Perfectio.
        copy.statuses[("RPR", "PERFECTIO_PARATA")] = 3860;
        copy.JobInputProfile = Level100Inputs;
        copy.actions[SaltHelperActionId] = SaltHelper;
        copy.AddRedMageSwords();
        return copy;
    }
    internal CombatJobNativeData WithRedMageStatuses(int level)
    {
        if (level is not (80 or 90 or 100)) throw new ArgumentOutOfRangeException(nameof(level));
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[("RDM", "DUALCAST")] = 1249;
        copy.statuses[("RDM", "SWIFTCAST")] = 167;
        if (level == 100)
        {
            // PvE follow-up actions 37005 and 37007 require these status IDs in the action sheet.
            copy.statuses[("RDM", "THORNED_FLOURISH")] = 3876;
            copy.statuses[("RDM", "PREFULGENCE_READY")] = 3878;
        }
        if (copy.Action(45960) == null) copy.AddRedMageSwords();
        return copy;
    }
    private void AddRedMageSwords()
    {
        // Installed CN Action 45960-62 match 7527-29 except range, action timeline
        // and the 1971 status cost. Keep the legacy catalog untouched.
        for (uint source = 7527; source <= 7529; source++)
        {
            uint extended = source - 7527 + 45960;
            actions[extended] = actions[source] with { ActionId = extended, Range = 25 };
        }
    }
    public ushort? Status(string job,string resource)=>statuses.TryGetValue((job,resource),out var id)?id:null;
    public static CombatJobNativeData LoadEmbedded()
    {
        using var stream=typeof(CombatJobNativeData).Assembly.GetManifestResourceStream("Moniqi.Combat.JobNativeBridge.json")??throw new InvalidDataException("Native job bridge metadata is missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}

public interface ICombatJobStateTransport
{
    void SynchronizeJobState(CombatActorToken source,string job,JsonElement state,CombatJobNativeData data,
        IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friendlyEffects);
    void ClearJobState(CombatActorToken source);
}
