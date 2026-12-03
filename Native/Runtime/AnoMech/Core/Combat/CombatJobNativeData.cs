#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed class CombatJobNativeData
{
    private readonly Dictionary<uint,CombatJobActionMetadata> actions=[];
    private readonly Dictionary<(string Job,string Resource),ushort> statuses=[];
    internal const string EdenPartyInputs100 = "fru-100-il735-party-inputs-v2";
    internal string? EdenInputProfile { get; private set; }
    internal bool DsrSummoner90 { get; private set; }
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
    internal static string GrantedStatusKey(string job, string key, JsonElement grant)
    {
        if (job != "SAM" || key != "TSUBAME_GAESHI_READY" || grant.ValueKind != JsonValueKind.Object) return key;
        return grant.GetProperty("actionId").GetUInt32() switch
        {
            7487 => "KAESHI_SETSUGEKKA",
            7488 => "KAESHI_GOKEN",
            _ => key,
        };
    }
    internal static uint? ContinuationMudraId(uint action) => action switch
    {
        2259 => 18805,
        2261 => 18806,
        2263 => 18807,
        _ => null
    };
    public CombatJobActionMetadata? Action(uint id)=>actions.GetValueOrDefault(id);
    private CombatJobNativeData(CombatJobNativeData original,bool earth,bool melee)
    {
        DsrSummoner90 = original.DsrSummoner90;
        EdenInputProfile = original.EdenInputProfile;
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
    public CombatJobNativeData WithRoleResistance90()
    {
        var copy=new CombatJobNativeData(this,false,false);
        foreach(var job in CombatJobCatalog.Jobs)
            if(CombatRoleResistance.For(job.Key,90) is{} rule)copy.statuses[(job.Key,rule.Resource)]=rule.StatusId;
        return copy;
    }
    internal CombatJobNativeData WithDsrRoleDebuff90(string job, string resource, ushort status)
    {
        var copy = new CombatJobNativeData(this, false, false);
        copy.statuses[(job, resource)] = status;
        return copy;
    }
    internal CombatJobNativeData WithDsrFollowUps90(string job)
    {
        var copy = new CombatJobNativeData(this, false, false);
        (string Key, ushort Id)[] statuses = job switch
        {
            "SAM" => [("HIGANBANA_DOT", 1228), ("KAESHI_GOKEN", 3852), ("KAESHI_SETSUGEKKA", 4216)],
            "NIN" => [("MUDRA", 496)],
            "RDM" => [("DUALCAST", 1249), ("SWIFTCAST", 167)],
            "MCH" => [("OVERHEATED", 2688)],
            "SMN" => [("FURTHER_RUIN", 2701), ("IFRITS_FAVOR", 2724), ("GARUDAS_FAVOR", 2725),
                      ("TITANS_FAVOR", 2853), ("CRIMSON_STRIKE_READY", 4403)],
            "RPR" => [("SOUL_REAVER", 2587), ("ENHANCED_GIBBET", 2588), ("ENHANCED_VOID_REAPING", 2590), ("ENSHROUDED", 2593), ("IMMORTAL_SACRIFICE", 2592)],
            "DNC" => [("THREEFOLD_FAN_DANCE", 1820), ("FOURFOLD_FAN_DANCE", 2699)],
            "VPR" => [("HUNTERS_VENOM", 3657)],
            _ => throw new ArgumentOutOfRangeException(nameof(job))
        };
        if (job == "SMN") copy.DsrSummoner90 = true;
        foreach (var (key, id) in statuses) copy.statuses[(job, key)] = id;
        return copy;
    }
    internal CombatJobNativeData WithPictomancerColors90()
    {
        var copy = new CombatJobNativeData(this,false,false);
        copy.statuses[("PCT", "SWIFTCAST")] = 167;
        copy.statuses[("PCT", "AETHERHUES")] = 3675;
        copy.statuses[("PCT", "AETHERHUES_II")] = 3676;
        copy.statuses[("PCT", "SUBTRACTIVE_PALETTE")] = 3674;
        copy.statuses[("PCT", "MONOCHROME_TONES")] = 3691;
        return copy;
    }
    public CombatJobNativeData WithBarrage90()
    {
        var copy=new CombatJobNativeData(this,false,false);
        copy.statuses[("BRD","BARRAGE")]=128;
        copy.statuses[("BRD","HAWKS_EYE")]=3861;
        copy.statuses[("BRD","BLAST_ARROW_READY")]=2692;
        return copy;
    }
    public CombatJobNativeData WithBossModBlm90(string job,int level,string profile)
    {
        if(job!="BLM"||level!=90||profile!=CombatBossModBlm90.NativeStateProfile90)
            throw new InvalidOperationException("BossMod BLM native state requires its independent selected90 contract.");
        var copy=new CombatJobNativeData(this,false,false){BossModBlmStatusProfile=profile};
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
    internal CombatJobNativeData WithEdenPartyBarriers()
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
    internal CombatJobNativeData WithEdenRecordedParty100()
    {
        var copy = WithEdenPartyBarriers();
        copy.EdenInputProfile = EdenPartyInputs100;
        copy.actions[25756] = new(25756, 100, 5, CanTargetSelf: true, CanTargetHostile: false, CastType: 2, EffectRange: 5, HasTargetPermissions: true);
        // Installed CN Action 45960-62 match 7527-29 except range, action timeline
        // and the 1971 status cost. Keep the legacy catalog untouched.
        for (uint source = 7527; source <= 7529; source++)
        {
            uint extended = source - 7527 + 45960;
            copy.actions[extended] = copy.actions[source] with { ActionId = extended, Range = 25 };
        }
        return copy;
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
