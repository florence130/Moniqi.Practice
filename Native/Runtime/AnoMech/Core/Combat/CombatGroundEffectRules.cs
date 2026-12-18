#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatGroundEffectRule(string Job,string Resource,string PlacementKey,uint PlacementAction,string PopKey,uint PopInputAction,
    string TriggerKey,uint HealingAction,int MinimumLevel,float PlacementRange,float HealingRadius,string Kind="bell",string? PeriodicResource=null,string? RecipientResource=null,
    ushort RecipientStatus=0,int StatusMinimumLevel=0,string? ReceivedHealingModifier=null);
public sealed record CombatGroundEffectDocument(string Profile,string GameVersion,string SourceCommit,string Source,CombatGroundEffectRule[] Rules);
public sealed class CombatGroundEffectRules
{
    public const string Profile="cn-2026.10.06-source-ground-effects-v1";
    private static readonly Lazy<CombatGroundEffectRules> embedded=new(ReadEmbedded);
    public static CombatGroundEffectRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatGroundEffectRule> Rules{get;private set;}
    public CombatGroundEffectRules(string json)
    {
        var document=JsonSerializer.Deserialize<CombatGroundEffectDocument>(json)??throw new InvalidDataException("Ground effect data is missing.");
        if(document.Profile!=Profile||document.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            document.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(document.Source)||document.Rules is not{Length:>0})
            throw new InvalidDataException("Unreviewed source ground effect profile.");
        var unique=new HashSet<(string,uint)>();
        foreach(var rule in document.Rules)
            if(!CombatJobCatalog.Jobs.Any(job=>job.Key==rule.Job)||string.IsNullOrWhiteSpace(rule.Resource)||string.IsNullOrWhiteSpace(rule.PlacementKey)||
                string.IsNullOrWhiteSpace(rule.PopKey)||string.IsNullOrWhiteSpace(rule.TriggerKey)||rule.PlacementAction==0||rule.PopInputAction==0||rule.HealingAction==0||
                rule.MinimumLevel is <1 or >100||!float.IsFinite(rule.PlacementRange)||rule.PlacementRange is <=0 or >100||
                !float.IsFinite(rule.HealingRadius)||rule.HealingRadius is <=0 or >100||!unique.Add((rule.Job,rule.PlacementAction)))
                throw new InvalidDataException("Invalid source ground effect identity or geometry.");
        Rules=Array.AsReadOnly(document.Rules);
    }
    // Both timers and potency events already belong to the job engine.
    // Only Star uses a ground cursor. Neither uses the Bell confirmation protocol.
    private bool includeNativeStar;
    internal static readonly CombatGroundEffectRule Star = new("AST", "EARTHLY_DOMINANCE", "EARTHLY_STAR", 7439,
        "STELLAR_DETONATION", 8324, "STELLAR_DETONATION", 7441, 62, 30, 20, "star");
    internal static readonly CombatGroundEffectRule Salt = new("DRK", "SALTED_EARTH", "SALTED_EARTH", 3639,
        "SALT_AND_DARKNESS", 25755, "", 0, 52, 0, 5, "salt");
    public CombatGroundEffectRule? Placement(string job,uint action,int level)=>
        includeNativeStar&&job==Star.Job&&action==Star.PlacementAction&&level>=Star.MinimumLevel ? Star :
        Rules.FirstOrDefault(rule=>rule.Job==job&&rule.PlacementAction==action&&level>=rule.MinimumLevel);
    public CombatGroundEffectRule? Pop(string job,uint action,int level)=>Rules.FirstOrDefault(rule=>rule.Job==job&&rule.PopInputAction==action&&level>=rule.MinimumLevel);
    private static CombatGroundEffectRules ReadEmbedded()
    {
        using var stream=typeof(CombatGroundEffectRules).Assembly.GetManifestResourceStream("Moniqi.Combat.GroundEffects.json")
            ??throw new InvalidDataException("Versioned ground effect metadata is missing.");
        using var reader=new StreamReader(stream);var result=new CombatGroundEffectRules(reader.ReadToEnd());
        using var fields=typeof(CombatGroundEffectRules).Assembly.GetManifestResourceStream("Moniqi.Combat.GroundFields.json")??throw new InvalidDataException("Reviewed ground fields are missing.");
        using var fieldReader=new StreamReader(fields);var document=JsonSerializer.Deserialize<CombatGroundEffectDocument>(fieldReader.ReadToEnd())??throw new InvalidDataException("Ground fields are empty.");
        if(document.Profile!="cn-2026.10.06-source-ground-fields-v1"||document.GameVersion!=CombatPeriodicDefinitions.GameVersion||document.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||document.Rules.Length==0||
            document.Rules.Any(r=>r.Kind!="periodic"||!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.PlacementAction==0||r.HealingAction!=r.PlacementAction||string.IsNullOrWhiteSpace(r.Resource)||string.IsNullOrWhiteSpace(r.PlacementKey)||string.IsNullOrWhiteSpace(r.PeriodicResource)||r.MinimumLevel is <1 or >100||r.StatusMinimumLevel is <1 or >100||r.RecipientStatus==0||r.PlacementRange is <=0 or >100||r.HealingRadius is <=0 or >100||!float.IsFinite(r.PlacementRange)||!float.IsFinite(r.HealingRadius))||
            document.Rules.Select(r=>(r.Job,r.PlacementAction)).Distinct().Count()!=document.Rules.Length)throw new InvalidDataException("Unreviewed ground field profile.");
        result.includeNativeStar = true;
        result.Rules=Array.AsReadOnly(result.Rules.Concat(document.Rules).ToArray());return result;
    }
}
