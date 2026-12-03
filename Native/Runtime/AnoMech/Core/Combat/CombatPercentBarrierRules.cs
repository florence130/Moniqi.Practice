#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatBarrierBreakHealing(string Trait,uint TraitId,int MinimumLevel,string Resource,ushort Status,string Skill,
    int Potency,double Duration,float Radius,string SpeedStat);
public sealed record CombatBarrierConversion(ushort ConsumedStatus,float Radius);
public sealed record CombatPercentBarrierRule(uint Job,uint Action,string Resource,ushort Status,int MinimumLevel,
    int Percent,double MaximumDuration,bool PartyTarget,CombatBarrierBreakHealing? BreakHealing=null,CombatBarrierConversion? Conversion=null,string? BreakCallback=null,bool SelfBreakOnly=false,string? JobKey=null,
    int[]? StackPercentages=null,float PartyRadius=0,string? StackResource=null);
public sealed record CombatPercentBarrierDocument(string Profile,string GameVersion,string Source,CombatPercentBarrierRule[] Rules);

public sealed class CombatPercentBarrierRules
{
    public const string CurrentProfile="cn-2026.10.06-percent-barriers-v2";
    private readonly Dictionary<(uint Job,uint Action),CombatPercentBarrierRule> rules=[];
    private static readonly Lazy<CombatPercentBarrierRules> embedded=new(ReadEmbedded);
    public static CombatPercentBarrierRules Embedded=>embedded.Value;
    public IReadOnlyCollection<CombatPercentBarrierRule> Rules=>rules.Values;
    public CombatPercentBarrierRules(string json)
    {
        var document=JsonSerializer.Deserialize<CombatPercentBarrierDocument>(json)??throw new ArgumentException("Missing percent barrier profile.");
        if(document.Profile!=CurrentProfile||document.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            string.IsNullOrWhiteSpace(document.Source)||document.Rules is not{Length:>0})throw new ArgumentException("Unreviewed percent barrier profile.");
        var statuses=new HashSet<ushort>();
        foreach(var rule in document.Rules)
            if(!CombatJobCatalog.Jobs.Any(j=>j.JobId==rule.Job)||rule.JobKey!=null&&CombatJobCatalog.Find(rule.Job)?.Key!=rule.JobKey||rule.Action==0||string.IsNullOrWhiteSpace(rule.Resource)||
                rule.Status==0||rule.MinimumLevel is <1 or >100||rule.Percent is <=0 or >100||
                !double.IsFinite(rule.MaximumDuration)||rule.MaximumDuration is <=0 or >86400||
                rule.StackPercentages is{} tiers&&(tiers.Length!=5||tiers.Any(p=>p is <=0 or >100)||string.IsNullOrWhiteSpace(rule.StackResource))||
                rule.StackPercentages==null&&rule.StackResource!=null||
                rule.PartyRadius is <0 or >100||rule.PartyRadius>0&&!rule.PartyTarget||
                !statuses.Add(rule.Status)||!rules.TryAdd((rule.Job,rule.Action),rule)||rule.Conversion is{} conversion&&
                (conversion.ConsumedStatus==0||conversion.ConsumedStatus==rule.Status||!rule.PartyTarget||!float.IsFinite(conversion.Radius)||conversion.Radius is <=0 or >100)||rule.BreakHealing is{} heal&&
                (string.IsNullOrWhiteSpace(heal.Trait)||heal.TraitId==0||heal.MinimumLevel is <1 or >100||string.IsNullOrWhiteSpace(heal.Resource)||heal.Status==0||
                string.IsNullOrWhiteSpace(heal.Skill)||heal.Potency is <1 or >100000||!double.IsFinite(heal.Duration)||heal.Duration is <=0 or >86400||
                !float.IsFinite(heal.Radius)||heal.Radius is <=0 or >100||heal.SpeedStat is not ("sks" or "sps")))throw new ArgumentException("Invalid percent barrier rule.");
    }
    public CombatPercentBarrierRule? Find(uint job,uint action,int level)=>level is 70 or 80 or 90 or 100&&
        rules.TryGetValue((job,action),out var rule)&&level>=rule.MinimumLevel?rule:null;
    public bool ContainsStatus(ushort status)=>rules.Values.Any(r=>r.Status==status);
    public int PercentForStacks(CombatPercentBarrierRule rule,int stacks)=>rule.StackPercentages is{} tiers
        ?tiers[Math.Clamp(stacks,0,tiers.Length-1)]:rule.Percent;
    public bool OwnsResource(string job,string resource)=>CombatJobCatalog.Jobs.FirstOrDefault(j=>j.Key==job) is{} identity&&
        rules.Values.Any(r=>r.Job==identity.JobId&&r.Resource==resource);
    private static CombatPercentBarrierRules ReadEmbedded()
    {
        using var stream=typeof(CombatPercentBarrierRules).Assembly.GetManifestResourceStream("Moniqi.Combat.PercentBarriers.json")
            ??throw new InvalidDataException("Percent barrier payload is missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
